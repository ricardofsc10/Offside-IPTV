// Filmes e séries, com as teclas do comando.
import assert from 'node:assert/strict';
import { after, before, test } from 'node:test';
import { start } from './support.mjs';

let app;
before(async () => {
    app = await start();
    await app.signIn();
});
after(() => app && app.close());

const openTab = async (times) => {
    await app.press('up', 3);
    await app.press('right', times);
    await app.press('ok');
};
const dialogs = () => app.page.evaluate(`document.querySelectorAll('.dialog').length`);
const grid = () => app.page.waitFor(`document.querySelector('.screen:not(.hidden) .card.focus')`);

test('movies: the grid moves in rows and columns and loads the covers', async () => {
    await openTab(1);
    await app.see('Filmes 1');
    await app.press('ok');
    await grid();
    const first = await app.focused();
    await app.press('right', 2);
    await app.press('down');
    assert.notEqual(await app.focused(), first);
    await app.press('left', 2);
    await app.press('up');
    assert.equal(await app.focused(), first);
    assert.equal(await app.page.evaluate(`document.querySelectorAll('.screen:not(.hidden) .card').length`), 14);
    await app.page.waitFor(`document.querySelectorAll('.poster.loaded').length === 14`);
    await app.shot('movies');
});

test('a movie plays, skips, pauses and resumes where it was', async () => {
    await app.press('ok');
    await app.see('Resumo fictício do filme');
    assert.equal(await app.focused(), 'Play');
    await app.page.waitFor(`document.querySelector('.cover .poster.loaded')`);
    await app.shot('movie');
    await app.press('ok');
    await app.video();
    await app.press('right', 12);
    await app.page.waitFor(`/^2:0\\d \\/ 1:30:00$/.test(document.querySelector('.times').textContent)`);
    await app.page.waitFor(`window.webapis.avplay.getCurrentTime() >= 120000`);
    await app.press('ok');
    await app.see('Paused');
    await app.shot('movie-player');
    await app.press('back');
    assert.match(await app.focused(), /^Resume \(2:0\d\)$/);
    await app.press('ok');
    await app.video();
    assert.ok(await app.page.evaluate(`window.webapis.avplay.getCurrentTime() >= 120000`));
    await app.press('back', 3);
    await app.see('Continue watching');
});

test('the playback buttons appear and take the focus as Samsung asks', async () => {
    const hidden = () => app.page.evaluate(`document.querySelector('.banner').classList.add('hidden')`);
    const onBar = () => app.page.evaluate(`document.querySelector('.banner .progress').classList.contains('focus')`);
    const state = () => app.page.evaluate('window.webapis.avplay.getState()');
    await app.press('up');
    assert.match(await app.focused(), /^Continue watching/);
    await app.press('ok');
    await grid();
    await app.press('ok');
    await app.page.waitFor(`/^Resume/.test((document.querySelector('.screen:not(.hidden) .focus') || {}).textContent)`);
    await app.press('ok');
    await app.video();
    // Escondem-se sozinhos; daí para a frente esconde-os o teste, para não esperar de cada vez.
    await app.page.waitFor(`document.querySelector('.banner').classList.contains('hidden')`, 8000);
    // Com os botões escondidos, OK, ↑ e ↓ só os mostram; ← e → saltam logo.
    for (const key of ['ok', 'up', 'down']) {
        await hidden();
        await app.press(key);
        assert.equal(await app.focused(), 'Pause');
        assert.equal(await state(), 'PLAYING');
    }
    await app.shot('movie-controls');
    await app.press('ok');
    assert.equal(await app.focused(), 'Resume');
    assert.equal(await state(), 'PAUSED');
    await app.press('playPause');
    assert.equal(await app.focused(), 'Pause');
    assert.equal(await state(), 'PLAYING');
    await app.press('right');
    assert.equal(await app.focused(), '+10 s');
    await app.press('left', 2);
    assert.equal(await app.focused(), '−10 s');
    await app.press('up');
    assert.equal(await onBar(), true);
    await app.press('forward');
    assert.equal(await app.focused(), '+10 s');
    await hidden();
    await app.press('right');
    assert.equal(await onBar(), true);
    assert.equal(await app.page.evaluate(`document.querySelectorAll('.focus').length - document.querySelectorAll('.hidden .focus').length`), 1);
    await app.press('stop');
    assert.match(await app.focused(), /^Resume/);
    await app.press('back', 2);
});

test('with slow seeks, skipping and pausing still land in the right place', async () => {
    await app.page.evaluate('window.mockSeekDelay = 1500');
    assert.match(await app.focused(), /^Continue watching/);
    await app.press('ok');
    await grid();
    await app.press('ok');
    await app.page.waitFor(`/^Resume/.test((document.querySelector('.screen:not(.hidden) .focus') || {}).textContent)`);
    await app.press('ok');
    await app.video();
    const time = () => app.page.evaluate('window.webapis.avplay.getCurrentTime()');
    await app.press('left', 20);
    await app.page.waitFor(`document.querySelector('.times').textContent.startsWith('0:00')`);
    await new Promise((resolve) => setTimeout(resolve, 700));
    await app.press('right', 3);
    await app.press('ok');
    await app.see('Paused');
    await app.page.waitFor(`window.webapis.avplay.getCurrentTime() >= 30000`);
    assert.ok(await time() < 35000);
    assert.equal(await app.page.evaluate('window.webapis.avplay.getState()'), 'PAUSED');
    assert.equal(await app.page.evaluate('window.mockScreenSaver'), true);
    assert.equal(await app.page.evaluate('window.mockAudio'), 1);
    await app.press('back', 3);
    await app.page.evaluate('window.mockSeekDelay = 150');
});

test('audio and subtitles are chosen in the player, and the next video keeps them', async () => {
    const selected = () => app.page.evaluate('window.mockSelected.splice(0).join()');
    const subtitle = () => app.page.evaluate(`document.querySelector('.subtitles').classList.contains('hidden') ? '' : document.querySelector('.subtitles').innerText`);
    const watch = async () => {
        await selected();
        await app.press('ok');
        await grid();
        await app.press('ok');
        await app.page.waitFor(`/^Resume/.test((document.querySelector('.screen:not(.hidden) .focus') || {}).textContent)`);
        await app.press('ok');
        await app.video();
        await app.page.waitFor('window.mockSelected.length');
    };
    const menu = async () => {
        await app.press('down');
        await app.press('right', 5);
        assert.equal(await app.focused(), 'Audio and subtitles');
        await app.press('ok');
    };
    await watch();
    // Sem ninguém as pedir, as legendas que a TV manda não aparecem.
    assert.equal(await selected(), 'AUDIO 1');
    await app.page.evaluate(`mockSubtitle('Escondida', 3000)`);
    assert.equal(await subtitle(), '');
    await menu();
    assert.equal(await app.focused(), 'Audio · PortugueseSelected');
    await app.shot('tracks');
    await app.press('down');
    await app.press('ok');
    assert.equal(await dialogs(), 0);
    assert.equal(await selected(), 'AUDIO 2');
    await menu();
    assert.equal(await app.focused(), 'Audio · EnglishSelected');
    await app.press('down', 3);
    assert.equal(await app.focused(), 'Subtitles · English');
    await app.press('down');
    assert.equal(await app.focused(), 'Subtitles · Track 3');
    await app.press('up');
    await app.press('ok');
    assert.equal(await selected(), 'TEXT 4');
    await app.page.evaluate(`mockSubtitle('<i>First line</i><br>Second & <b>last</b>', 60000)`);
    assert.equal(await subtitle(), 'First line\nSecond & last');
    await app.shot('subtitles');
    await app.page.evaluate(`mockSubtitle('Short', 200)`);
    assert.equal(await subtitle(), 'Short');
    await app.page.waitFor(`document.querySelector('.subtitles').classList.contains('hidden')`);
    // Em pausa a TV só aceita a escolha quando o vídeo voltar a andar.
    await app.press('playPause');
    await app.press('right', 5);
    await app.press('ok');
    await app.press('up', 9);
    await app.press('ok');
    assert.equal(await selected(), '');
    await app.press('playPause');
    assert.equal(await selected(), 'AUDIO 1');
    await menu();
    await app.press('down');
    await app.press('ok');
    await app.press('back', 3);
    await watch();
    assert.equal(await selected(), 'AUDIO 2,TEXT 4');
    await menu();
    await app.press('down');
    assert.equal(await app.focused(), 'Subtitles · Off');
    await app.press('ok');
    await app.page.evaluate(`mockSubtitle('Escondida', 3000)`);
    assert.equal(await subtitle(), '');
    // O vídeo acaba com o menu aberto: o menu sai com ele.
    await menu();
    assert.equal(await dialogs(), 1);
    await app.page.evaluate('mockFinish()');
    await app.page.waitFor(`!document.querySelector('.player')`);
    assert.equal(await dialogs(), 0);
    await app.press('back', 2);
});

test('series: seasons change with the arrows and a finished episode is marked', async () => {
    await openTab(1);
    await app.see('Séries 1');
    await app.press('ok');
    await grid();
    await app.press('ok');
    await app.see('Season 1 (1 of 3)');
    await app.see('Resumo fictício da série');
    await app.page.waitFor(`document.querySelector('.side .poster.loaded')`);
    await app.press('right');
    await app.see('Season 2 (2 of 3)');
    await app.press('down');
    await app.press('ok');
    await app.video();
    await app.page.waitFor(`/1:30:00$/.test(document.querySelector('.times').textContent)`);
    await app.page.evaluate('mockFinish()');
    await app.see('Watched');
    assert.match(await app.focused(), /^2Episódio 2Watched$/);
    await app.shot('series');
    await app.press('back', 2);
    await app.see('Continue watching');
});

test('the next episode opens from the player, and the list follows it', async () => {
    await app.press('up');
    assert.match(await app.focused(), /^Continue watching/);
    await app.press('ok');
    await grid();
    await app.press('ok');
    await app.page.waitFor(`/^2Episódio 2/.test((document.querySelector('.screen:not(.hidden) .row.focus') || {}).textContent)`);
    await app.press('ok');
    await app.video();
    await app.press('down');
    await app.press('right', 2);
    assert.equal(await app.focused(), 'Next episode');
    await app.shot('episode-controls');
    await app.press('ok');
    await app.see('Episódio 3');
    await app.video();
    await app.press('next');
    await app.see('Episódio 4');
    await app.video();
    await app.press('back');
    assert.match(await app.focused(), /^4Episódio 4/);
    await app.press('back', 2);
});

test('a long summary gets the focus and scrolls to its end', async () => {
    const plot = 'Um resumo inventado, muito comprido. '.repeat(60) + 'Fim.';
    app.answer((url) => (/get_vod_info/.test(url) ? JSON.stringify({ info: { plot } })
        : /get_series_info/.test(url) ? JSON.stringify({ info: { plot }, episodes: { 1: [{ id: '1', episode_num: 1, title: 'Um' }] } }) : null));
    const visible = '.screen:not(.hidden) .plot';
    const long = () => app.page.waitFor(`document.querySelector('${visible}[data-focus]')`);
    const focused = () => app.page.evaluate(`document.querySelector('${visible}').classList.contains('focus')`);
    const atEnd = () => app.page.evaluate(`(() => {
        const box = document.querySelector('${visible}').getBoundingClientRect();
        return Math.abs(box.bottom - document.querySelector('${visible} .text').getBoundingClientRect().bottom) < 2;
    })()`);
    await app.press('down');
    await app.press('ok');
    await grid();
    await app.press('ok');
    await long();
    await app.press('left');
    assert.equal(await focused(), true);
    assert.equal(await atEnd(), false);
    await app.shot('series-long');
    await app.press('down', 60);
    assert.match(await app.focused(), /Um/);
    await app.press('up');
    assert.equal(await focused(), true);
    assert.equal(await atEnd(), true);
    await app.press('back', 2);
    await app.press('up', 4);
    await app.press('left');
    await app.press('ok');
    await app.see('Filmes 1');
    await app.press('ok');
    await grid();
    await app.press('ok');
    await long();
    assert.match(await app.focused(), /^Play/);
    await app.press('up');
    assert.equal(await focused(), true);
    await app.shot('movie-long');
    await app.press('down', 60);
    assert.match(await app.focused(), /^Play/);
    app.answer(null);
    await app.press('back', 2);
    await app.press('up', 4);
    await app.press('right');
    await app.press('ok');
    await app.see('Séries 1');
});

test('search in series shows covers', async () => {
    await app.press('up', 2);
    await app.press('ok');
    await app.fill('lisboa');
    await app.page.waitFor(`document.querySelector('.screen:not(.hidden) .card:not(.hidden)')`);
    await app.press('down');
    assert.match(await app.focused(), /Lisboa/);
    await app.press('back');
});

test('nothing failed in the page and AVPlay got no call out of turn', async () => {
    assert.deepEqual(app.page.problems, []);
    assert.deepEqual(await app.page.evaluate('window.mockMistakes'), []);
});
