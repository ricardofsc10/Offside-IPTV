// Uma conta com uma só ligação, num servidor que demora a dar a anterior por fechada.
import assert from 'node:assert/strict';
import { after, before, test } from 'node:test';
import { start } from './support.mjs';

const RELEASE = 2000;
let app;
let busyUntil = 0;
before(async () => { app = await start({ channels: 100, movies: 20, series: 10 }); });
after(() => app && app.close());

test('changing channel and opening a movie wait for the server to free the connection', async () => {
    await app.signIn();
    // A ligação de um canal conta até uns segundos depois de se abrir o seguinte.
    app.answer((url, response) => {
        if (!/^\/(live|movie)\//.test(url)) return null;
        if (Date.now() < busyUntil) {
            response.statusCode = 403;
            return 'limit';
        }
        busyUntil = Date.now() + RELEASE;
        return 'video';
    });
    await app.press('ok');
    await app.page.waitFor(`document.querySelector('.screen:not(.hidden) .row.focus .number')`);
    await app.press('ok');
    await app.video();
    for (let i = 0; i < 2; i++) {
        busyUntil = Date.now() + RELEASE;
        await app.press('down');
        await app.page.waitFor(`!document.getElementById('mock-video')`);
        await app.video();
    }
    assert.deepEqual(await app.page.evaluate('window.mockMistakes'), []);
});

test('a refusal that lasts says that the account is in use elsewhere', async () => {
    app.answer((url, response) => {
        if (/^\/live\//.test(url)) {
            response.statusCode = 403;
            return 'limit';
        }
        return /player_api\.php\?username=[^&]*&password=[^&]*$/.test(url)
            ? '{"user_info":{"auth":1,"status":"Active","active_cons":"1","max_connections":"1"}}' : null;
    });
    await app.press('down');
    await app.page.waitFor(`/connection limit/.test(document.querySelector('.banner .status').textContent)`, 9000);
    assert.match(await app.text('.banner .detail'), /HTTP 403/);
    await app.shot('live-limit');
});

test('a missing channel is not blamed on the connection limit, nor by a late answer', async () => {
    app.answer((url, response) => {
        if (/^\/live\//.test(url)) {
            response.statusCode = 404;
            return 'gone';
        }
        return /player_api\.php\?username=[^&]*&password=[^&]*$/.test(url)
            ? '{"user_info":{"auth":1,"status":"Active","active_cons":"1","max_connections":"1"}}' : null;
    });
    await app.press('down');
    await app.page.waitFor(`/HTTP 404/.test(document.querySelector('.banner .detail').textContent)`, 9000);
    await new Promise((resolve) => setTimeout(resolve, 500));
    assert.match(await app.text('.banner .status'), /isn’t available/);
});

test('an expired account is not taken for a broken channel', async () => {
    app.answer((url, response) => {
        if (/^\/live\//.test(url)) {
            response.statusCode = 403;
            return 'expired';
        }
        return /player_api/.test(url) ? '{"user_info":{"auth":1,"status":"Expired"}}' : null;
    });
    await app.press('down');
    await app.page.waitFor(`/isn’t active. · Expired/.test(document.querySelector('.banner .status').textContent)`, 9000);
});

test('without internet the channel is not to blame', async () => {
    app.answer((url, response) => {
        if (!/player_api|^\/live\//.test(url)) return null;
        response.destroy();
        return '';
    });
    await app.press('down');
    await app.page.waitFor(`/^Can’t reach the server/.test(document.querySelector('.banner .status').textContent)`, 12000);
});

test('changing to another account asks before removing the favorites, a new address keeps them', async () => {
    app.answer((url) => (/action=/.test(url) || !/player_api/.test(url) ? null : '{"user_info":{"auth":1,"status":"Active"}}'));
    await app.press('back');
    await app.press('right');
    await app.press('ok');
    const favorites = () => app.page.evaluate('localStorage.favorites');
    const before = await favorites();
    assert.notEqual(before, '[]');
    const change = async (field, value) => {
        await app.press('back');
        await app.see('PT | Desporto');
        await app.press('up', 12);
        await app.press('right', 3);
        await app.press('ok');
        await app.see('Connection test');
        await app.press('down');
        assert.equal(await app.focused(), 'Change account');
        await app.press('ok');
        await app.see('Password');
        await app.page.evaluate(`document.querySelectorAll('input')[${field}].value = ''`);
        await app.press('down', field);
        await app.fill(value);
        await app.press('down', 1 - field);
        await app.fill('test');
        await app.press('ok');
    };
    await change(1, 'other');
    await app.see('different account');
    // A pergunta fecha-se se a rede falhar: tem de se poder tentar outra vez.
    await app.page.evaluate('mockNetwork(false), mockNetwork(true)');
    await app.press('ok');
    await app.see('different account');
    assert.equal(await app.focused(), 'No');
    await app.press('ok');
    assert.equal(await favorites(), before);
    await app.press('back');
    await app.see('Connection test');
    await change(0, app.server.replace('127.0.0.1', 'localhost'));
    await app.see('PT | Desporto');
    assert.match(await app.page.evaluate('localStorage.account'), /localhost/);
    assert.equal(await favorites(), before);
});
