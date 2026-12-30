// Conta, canais e definições, com as teclas do comando.
import assert from 'node:assert/strict';
import { after, before, test } from 'node:test';
import { start } from './support.mjs';

let app;
before(async () => { app = await start({ channels: 20000 }); });
after(() => app && app.close());

const dialogs = () => app.page.evaluate(`document.querySelectorAll('.dialog').length`);
const rowNumber = () => app.text('.screen:not(.hidden) .row.focus .number');

test('sign in: empty form, wrong password, then the right one', async () => {
    await app.see('Sign in');
    await app.shot('sign-in');
    await app.press('down', 3);
    await app.press('ok');
    await app.see('Fill in the server');
    await app.press('up', 3);
    await app.fill(app.server);
    await app.fill('test');
    await app.fill('example');
    assert.equal(await app.focused(), 'Sign in');
    await app.press('ok');
    await app.see('Wrong username or password');
    await app.press('up');
    await app.page.evaluate(`document.querySelectorAll('input')[2].value = ''`);
    await app.fill('test');
    await app.press('ok');
    await app.see('PT | Desporto');
    assert.match(await app.focused(), /PT \| Desporto2000 channels/);
});

test('a mouse connected to the TV does nothing', async () => {
    const click = async (x, y) => {
        for (const type of ['mousePressed', 'mouseReleased']) {
            await app.page.send('Input.dispatchMouseEvent', { type, x, y, button: 'left', clickCount: 1 });
        }
    };
    const page = () => app.page.evaluate(`[document.activeElement.tagName, document.querySelectorAll('.screen').length, document.querySelector('.screen:not(.hidden) .focus').textContent].join()`);
    await app.press('up', 2);
    await app.press('ok');
    await app.see('Press OK to type');
    const before = await page();
    const box = await app.page.evaluate(`(({ left, top }) => [left + 50, top + 40])(document.querySelector('.field.search').getBoundingClientRect())`);
    await click(...box);
    assert.equal(await page(), before);
    assert.equal(await app.page.evaluate(`getComputedStyle(document.querySelector('.field.search input')).cursor`), 'none');
    await app.press('back');
    await app.press('down', 2);
});

test('Back on the first screen asks before leaving, and starts on No', async () => {
    await app.shot('categories');
    await app.press('back');
    await app.see('Do you want to exit');
    assert.equal(await app.focused(), 'No');
    await app.press('back');
    assert.equal(await dialogs(), 0);
});

test('a category of 2000 channels keeps only the visible rows in the page', async () => {
    await app.press('ok');
    await app.page.waitFor(`document.querySelectorAll('.screen:not(.hidden) .row:not(.hidden)').length === 10`);
    assert.equal(await app.page.evaluate(`document.querySelectorAll('.screen:not(.hidden) .row').length`), 10);
    await app.press('channelDown');
    assert.equal(await rowNumber(), '101');
    await app.press('channelUp');
    assert.equal(await rowNumber(), '1');
});

test('a favorite is added with the right arrow and listed on its own', async () => {
    await app.press('down', 2);
    await app.press('right');
    assert.match(await app.focused(), /Add to favorites/);
    await app.press('ok');
    assert.match(await app.focused(), /Remove from favorites/);
    await app.shot('channels');
    await app.press('down');
    assert.equal(await rowNumber(), '31');
    await app.press('back');
    await app.press('up');
    assert.match(await app.focused(), /^Favorites$/);
    await app.press('ok');
    await app.page.waitFor(`document.querySelectorAll('.screen:not(.hidden) .row:not(.hidden)').length === 1`);
    assert.equal(await rowNumber(), '21');
    await app.press('back');
});

test('search finds channels without accents and opens one', async () => {
    await app.press('up');
    await app.press('ok');
    await app.see('Press OK to type');
    await app.fill('noticias 24 hd');
    await app.page.waitFor(`document.querySelector('.screen:not(.hidden) .row:not(.hidden)')`);
    await app.press('down');
    assert.match(await app.focused(), /Notícias 24/);
    await app.press('ok');
    await app.video();
    await app.press('back');
    assert.match(await app.focused(), /Notícias 24/);
    await app.press('back');
    await app.press('down', 2);
});

test('a channel shows now and next, changes with the arrows and hides its banner', async () => {
    await app.press('ok');
    await app.page.waitFor(`document.querySelector('.screen:not(.hidden) .row.focus .number')`);
    await app.press('ok');
    await app.video();
    await app.page.waitFor(`document.querySelectorAll('.guide div').length === 2`);
    assert.match(await app.text('.guide'), /Now\d\d:\d\d – \d\d:\d\d.+Up next/);
    await app.press('down');
    await app.page.waitFor(`document.querySelector('.banner .channel').textContent.startsWith('11 ')`);
    await app.video();
    await app.page.waitFor(`document.querySelector('.banner').classList.contains('hidden')`);
    assert.equal(await app.page.evaluate(`getComputedStyle(document.body).backgroundColor`), 'rgba(0, 0, 0, 0)');
    await app.press('ok');
    assert.equal(await app.page.evaluate(`document.querySelector('.banner').classList.contains('hidden')`), false);
});

test('a dropped channel reconnects, and Back returns to its row', async () => {
    await app.page.evaluate('mockEndStream()');
    await app.see('Reconnecting');
    await app.video();
    await app.press('back');
    assert.equal(await app.page.evaluate(`Boolean(document.getElementById('mock-video'))`), false);
    assert.equal(await rowNumber(), '11');
});

test('a channel with several tracks offers them with the right arrow', async () => {
    await app.press('ok');
    await app.video();
    await app.see('→ audio and subtitles');
    await app.press('right');
    assert.equal(await app.focused(), 'Audio · PortugueseSelected');
    await app.press('down');
    await app.press('ok');
    assert.equal(await app.page.evaluate('window.mockAudio'), 2);
    await app.press('right');
    await app.press('back');
    assert.equal(await dialogs(), 0);
    // O canal seguinte abre no mesmo idioma.
    await app.page.evaluate('window.mockAudio = null');
    await app.press('down');
    await app.page.waitFor('window.mockAudio === 2');
    await app.press('up');
    await app.video();
    await app.press('back');
    assert.equal(await rowNumber(), '11');
});

test('empty favorites and search always leave something to press', async () => {
    await app.press('back');
    await app.press('up', 10);
    await app.press('down', 2);
    assert.match(await app.focused(), /^Favorites/);
    await app.press('ok');
    await app.page.waitFor(`document.querySelector('.screen:not(.hidden) .row.focus .number')`);
    await app.press('right');
    await app.press('ok');
    await app.press('back');
    assert.equal(await app.focused(), 'Favorites');
    await app.press('ok');
    await app.see('No favorites yet');
    assert.equal(await app.focused(), 'Back');
    await app.press('ok');
    await app.press('up');
    await app.press('ok');
    await app.see('Press OK to type');
    const bottom = await app.page.evaluate(`document.querySelector('.screen:not(.hidden) .state').getBoundingClientRect().bottom`);
    assert.ok(bottom < 1026);
    // OK premido abre o teclado e as repetições não o fecham.
    await app.press('ok');
    await app.page.evaluate(`document.activeElement.dispatchEvent(Object.assign(new Event('keydown', { bubbles: true }), { keyCode: 13, repeat: true }))`);
    assert.equal(await app.page.evaluate('document.activeElement.tagName'), 'INPUT');
    await app.press('cancel');
    await app.press('back');
    await app.see('Press OK to type');
    await new Promise((resolve) => setTimeout(resolve, 600));
    await app.press('back');
    await app.see('PT | Desporto');
    await app.press('down', 2);
    await app.press('ok');
    await app.page.waitFor(`document.querySelector('.screen:not(.hidden) .row.focus .number')`);
});

test('losing the network stops the channel and shows a popup', async () => {
    await app.press('ok');
    await app.video();
    await app.page.evaluate(`window.dispatchEvent(new Event('offline'))`);
    await app.see('No internet connection');
    assert.equal(await app.page.evaluate('window.webapis.avplay.getState()'), 'NONE');
    // Fechado o aviso, volta a aparecer quando se tenta abrir alguma coisa ainda sem rede.
    await app.press('ok');
    assert.equal(await dialogs(), 0);
    app.answer((url, response) => (/player_api/.test(url) ? response.destroy() && '' : null));
    // Um canal que ainda não se abriu: o guia dos outros está guardado.
    await app.press('down', 4);
    await app.press('ok');
    await app.see('No internet connection');
    app.answer(null);
    await app.page.evaluate(`window.dispatchEvent(new Event('online'))`);
    assert.equal(await dialogs(), 0);
    await app.press('back', 2);
});

test('categories can be moved, hidden and shown again', async () => {
    const names = () => app.page.evaluate(`[].map.call(document.querySelectorAll('.screen:not(.hidden) .row:not(.hidden) .name'), (node) => node.textContent)`);
    const hasFocus = async (name) => assert.ok((await app.focused()).startsWith(name), await app.focused());
    const original = await names();
    const [first, second, third] = original.slice(2);
    await hasFocus(first);
    await app.press('right');
    assert.equal(await app.focused(), 'Move');
    await app.shot('category-menu');
    await app.press('ok');
    await app.see('OK saves');
    await app.press('up');
    await app.press('down', 2);
    await app.shot('category-moving');
    assert.deepEqual((await names()).slice(0, 5), ['Search', 'Favorites', second, third, first]);
    await app.press('back');
    assert.deepEqual(await names(), original);
    await hasFocus(first);
    await app.press('right');
    await app.press('ok');
    await app.press('down');
    await app.press('ok');
    assert.deepEqual((await names()).slice(2, 5), [second, first, third]);
    await hasFocus(first);
    // Esconder deixa o foco na categoria seguinte.
    await app.press('right');
    await app.press('down');
    assert.equal(await app.focused(), 'Hide');
    await app.press('ok');
    await hasFocus(third);
    assert.deepEqual((await names()).slice(2, 4), [second, third]);
    // As escolhas ficam guardadas, e os canais escondidos não aparecem na pesquisa.
    await app.page.evaluate('window.old = true, location.reload()');
    await app.page.waitFor(`!window.old && document.querySelector('.screen:not(.hidden) .row.focus')`);
    assert.deepEqual((await names()).slice(2, 4), [second, third]);
    await app.press('right');
    await app.press('down', 2);
    await app.press('ok');
    await app.see('of ');
    await hasFocus(second);
    await app.press('down');
    await hasFocus(first);
    assert.match(await app.focused(), /Hidden$/);
    await app.shot('categories-manage');
    await app.press('up', 3);
    assert.equal(await app.focused(), 'Hide all');
    await app.press('ok');
    await app.press('back');
    await app.see('All categories are hidden');
    await hasFocus('Manage categories');
    await app.shot('categories-hidden');
    await app.press('up', 2);
    await app.press('ok');
    await app.fill('hd');
    await app.see('No results');
    await app.press('back');
    await app.press('down', 2);
    await app.press('ok');
    await app.press('up', 9);
    assert.equal(await app.focused(), 'Show all');
    await app.press('ok');
    await app.press('down', 2);
    assert.equal(await app.focused(), 'Provider order');
    await app.press('ok');
    await app.press('back');
    assert.deepEqual(await names(), original);
    await app.press('up', 9);
    await app.press('down', 3);
    await hasFocus(first);
});

test('settings: update, connection test, language, changing and removing the account', async () => {
    await app.press('up', 3);
    assert.equal(await app.focused(), 'CHANNELS');
    await app.press('right', 3);
    await app.press('ok');
    await app.see('Connection test');
    await app.press('down', 2);
    assert.equal(await app.focused(), 'Update now');
    await app.press('ok');
    await app.see('Updated.');
    await app.press('down');
    assert.equal(await app.focused(), 'Run test');
    await app.press('ok');
    await app.page.waitFor(`/Channel 1.*HLS (?!testing)/.test(document.querySelector('.report').textContent)`, 12000);
    const report = await app.text('.report');
    assert.match(report, /Worker OK/);
    assert.match(report, /Channel 1MPEG-TS PLAYER_ERROR_CONNECTION_FAILED HTTP 404/);
    assert.match(report, /HLS opened in/);
    assert.ok(!report.includes('127.0.0.1'));
    await app.shot('settings');
    // Sair a meio do teste larga o AVPlay, que o canal seguinte vai usar.
    await app.page.evaluate('window.mockOpenDelay = 3000');
    await new Promise((resolve) => setTimeout(resolve, 3200));
    await app.press('ok');
    await app.page.waitFor(`document.body.classList.contains('probing')`);
    await app.press('back');
    assert.equal(await app.page.evaluate(`document.body.classList.contains('probing')`), false);
    assert.equal(await app.page.evaluate('window.webapis.avplay.getState()'), 'NONE');
    await app.page.evaluate('window.mockOpenDelay = 0');
    await app.see('PT | Desporto');
    await app.press('up', 3);
    await app.press('right', 3);
    await app.press('ok');
    await app.press('down', 3);
    await app.press('up', 2);
    assert.equal(await app.focused(), 'Same as the TV');
    await app.press('right');
    assert.equal(await app.focused(), 'Português');
    await app.press('ok');
    await app.see('Teste de ligação');
    await app.press('down');
    assert.equal(await app.focused(), 'Trocar conta');
    await app.press('ok');
    await app.see('Palavra-passe');
    assert.equal(await app.page.evaluate(`document.querySelectorAll('input')[1].value`), 'test');
    await app.press('back');
    await app.press('down');
    await app.press('right');
    assert.equal(await app.focused(), 'Apagar conta');
    await app.press('ok');
    await app.press('left');
    assert.equal(await app.focused(), 'Sim');
    await app.press('ok');
    await app.see('Palavra-passe');
    assert.deepEqual(await app.page.evaluate(`[localStorage.account, localStorage.favorites]`), [null, '[]']);
});

test('the connection test goes on to another category when a channel is off', async () => {
    await app.signIn('Palavra-passe');
    const tried = [];
    app.answer((url, response) => {
        const id = (/\/live\/.*\/(\d+)\./.exec(url) || [])[1];
        if (!id) return null;
        if (tried.indexOf(id) < 0) tried.push(id);
        if (tried.length > 1) return null;
        response.statusCode = 404;
        return 'off';
    });
    await app.press('up', 3);
    await app.press('right', 3);
    await app.press('ok');
    await app.press('down', 3);
    assert.equal(await app.focused(), 'Testar');
    await app.press('ok');
    await app.page.waitFor(`/Canal 2.*HLS abriu em/.test(document.querySelector('.report').textContent)`, 25000);
    assert.match(await app.text('.report'), /Canal 1MPEG-TS PLAYER_ERROR_CONNECTION_FAILED HTTP 404 · HLS PLAYER_ERROR_CONNECTION_FAILED HTTP 404Canal 2/);
    assert.equal(tried.length, 2);
    app.answer(null);
    await app.press('back');
    await app.see('PT | Desporto');
});

test('a server that suddenly answers empty lists does not wipe the saved ones', async () => {
    app.answer((url) => (/action=get_live/.test(url) ? '[]' : null));
    await app.press('up', 3);
    await app.press('right', 3);
    await app.press('ok');
    await app.press('down', 2);
    assert.equal(await app.focused(), 'Atualizar agora');
    await app.press('ok');
    await app.see('resposta inesperada');
    app.answer(null);
    await app.press('back');
    await app.see('PT | Desporto');
});

test('starting without network says so, and recovers when it returns', async () => {
    app.answer((url) => (/player_api/.test(url) ? '' : null));
    await app.page.evaluate(`sessionStorage.mockOffline = '1', indexedDB.deleteDatabase('offside'), location.reload()`);
    await app.see('Sem ligação à internet');
    app.answer(null);
    await app.page.evaluate(`delete sessionStorage.mockOffline, mockNetwork(true)`);
    await app.see('PT | Desporto');
    assert.equal(await dialogs(), 0);
});

test('removing the account during an update leaves nothing behind', async () => {
    await app.press('up', 3);
    await app.press('right', 3);
    await app.press('ok');
    await app.press('down', 2);
    assert.equal(await app.focused(), 'Atualizar agora');
    await app.press('ok');
    await app.press('up');
    await app.press('right', 4);
    assert.equal(await app.focused(), 'Apagar conta');
    await app.press('ok');
    await app.press('left');
    await app.press('ok');
    await app.see('Palavra-passe');
    await new Promise((resolve) => setTimeout(resolve, 1000));
    const left = await app.page.evaluate(`new Promise((resolve) => {
        indexedDB.open('offside').onsuccess = (event) => {
            const request = event.target.result.transaction('meta').objectStore('meta').count();
            request.onsuccess = () => resolve(request.result);
        };
    })`);
    assert.equal(left, 0);
    await app.signIn('Palavra-passe');
});

test('the language follows the TV until another one is chosen', async () => {
    const tv = (language) => app.page.evaluate(`Object.defineProperty(navigator, 'language', { value: '${language}', configurable: true }),
        window.dispatchEvent(new Event('languagechange'))`);
    const tab = () => app.text('.topbar .selected');
    await tv('en-US');
    assert.equal(await tab(), 'CANAIS');
    await app.press('up', 3);
    await app.press('right', 3);
    await app.press('ok');
    await app.press('down', 3);
    await app.press('up', 2);
    assert.equal(await app.focused(), 'Igual à TV');
    await app.press('ok');
    await app.see('Connection test');
    await tv('pt-PT');
    await app.see('PT | Desporto');
    assert.equal(await tab(), 'CANAIS');
});

test('leaving while an account change is being checked cancels it', async () => {
    const settings = async () => {
        await app.press('up', 3);
        await app.press('right', 3);
        await app.press('ok');
        await app.see('Teste de ligação');
    };
    await settings();
    await app.press('down');
    assert.equal(await app.focused(), 'Trocar conta');
    await app.press('ok');
    await app.page.evaluate(`(() => {
        const send = XMLHttpRequest.prototype.send;
        XMLHttpRequest.prototype.send = function () { setTimeout(() => send.call(this), 1000); };
    })()`);
    await app.press('down', 2);
    await app.fill('test');
    await app.press('ok');
    await app.page.waitFor(`document.querySelector('.message').textContent`);
    await app.press('back');
    await app.see('Teste de ligação');
    await new Promise((resolve) => setTimeout(resolve, 1500));
    await app.see('Teste de ligação');
});

test('nothing failed in the page and AVPlay got no call out of turn', async () => {
    assert.deepEqual(app.page.problems, []);
    assert.deepEqual(await app.page.evaluate('window.mockMistakes'), []);
});
