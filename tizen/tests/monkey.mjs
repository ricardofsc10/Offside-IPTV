// Carrega em teclas ao acaso e estraga a rede, à procura de falhas que ninguém pensou em testar.
//
//   npm run build && node tests/monkey.mjs --seeds 1-20            só teclas
//   npm run build && node tests/monkey.mjs --seeds 1-20 --faults   com falhas da rede, do leitor e da TV
//   node tests/monkey.mjs --play "ok ok wait:300 hide"             repete uma sequência
//
// --steps N é o tamanho de cada sequência e --no-shrink mostra-a sem a encurtar. A mesma semente dá
// sempre a mesma sequência, mas os tempos da rede variam: uma falha rara pode pedir --repeat N.
// CHROME escolhe o browser, como nos testes *.e2e.mjs.
import http from 'node:http';
import { parseArgs } from 'node:util';
import { KEY, start } from './support.mjs';

// O relógio da página anda mais depressa, para as esperas de 15 e 30 segundos caberem no teste.
const SPEED = 5;
const MAX_NODES = 700;
const KEYS = { ...KEY, playPause: 10252, play: 415, pause: 19, stop: 413, rewind: 412, forward: 417, previous: 10232, next: 10233 };

const { values: options } = parseArgs({
    options: {
        seeds: { type: 'string', default: '1-10' },
        steps: { type: 'string', default: '150' },
        repeat: { type: 'string', default: '1' },
        faults: { type: 'boolean', default: false },
        play: { type: 'string' },
        'no-shrink': { type: 'boolean', default: false },
    },
});

const sleep = (ms) => new Promise((resolve) => setTimeout(resolve, ms));

/** Números ao acaso que se repetem com a mesma semente (mulberry32). */
function random(seed) {
    let a = seed * 0x9e3779b9;
    return () => {
        a = (a + 0x6d2b79f5) | 0;
        let t = Math.imul(a ^ (a >>> 15), 1 | a);
        t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
        return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
    };
}

/**
 * Uma sequência de ações em texto, para se poder copiar para --play:
 * `down`, `down*5` (toques seguidos), `down~12` (tecla presa), `wait:ms`, `type:texto`, `signin:utilizador`,
 * `exit` (Voltar até à pergunta de saída), `net:modo`, `offline`, `online`, `hide`, `show`,
 * `fail` e `end` (o vídeo falha ou acaba) e `reload`.
 */
function sequence(seed, steps, faults) {
    const next = random(seed);
    const int = (min, max) => min + Math.floor(next() * (max - min + 1));
    const pick = (table) => {
        let at = next() * table.reduce((sum, [weight]) => sum + weight, 0);
        const [, value] = table.find(([weight]) => (at -= weight) < 0) || table[table.length - 1];
        return typeof value === 'function' ? value() : value;
    };
    const arrow = () => pick([[4, 'down'], [2, 'up'], [3, 'right'], [2, 'left']]);
    const tab = (n) => ['exit', 'up~12', 'left*3', 'right*' + n, 'ok'].filter((action) => action !== 'right*0');
    const search = () => [tab(int(0, 2)), 'wait:80', 'up*3', 'ok', 'wait:20', 'ok', 'type:li'];
    const watch = [tab(0), 'wait:80', 'down*2', 'ok', 'wait:80', 'ok', 'wait:200'];
    const table = [
        [22, 'ok'], [34, arrow], [9, 'back'],
        [6, () => arrow() + '*' + int(2, 8)], [3, () => arrow() + '~' + int(5, 30)],
        [1, () => pick([[1, 'ok'], [1, 'back']]) + '~' + int(3, 10)],
        [2, () => 'ok*' + int(2, 3)], [1, () => 'back*' + int(2, 4)],
        [3, () => pick([[1, 'channelUp'], [1, 'channelDown']])],
        [3, () => pick(['playPause', 'play', 'pause', 'stop', 'rewind', 'forward', 'previous', 'next'].map((key) => [1, key]))],
        [4, () => 'type:' + pick([[3, 'li'], [2, 'hd'], [1, 'zzz'], [2, 'n'], [1, 'a'], [1, 'mar']])], [2, 'done'],
        [12, () => 'wait:' + pick([[5, () => int(5, 60)], [3, () => int(60, 300)], [1, () => int(300, 900)]])],
        [2, () => 'signin:' + pick([[2, 'test'], [1, 'other']])], [1, 'exit'],
        // Caminhos que teclas soltas raramente acertam.
        [3, () => tab(int(0, 3))],
        [2, search], [2, () => [search(), 'wait:150', 'type:n', 'done', 'down', 'wait:150']],
        [2, () => [tab(int(1, 2)), 'wait:80', 'ok', 'wait:80', 'ok', 'wait:80', 'ok']],
        // Mover e esconder categorias, e escolher áudio e legendas num filme e num canal.
        [2, () => [tab(int(0, 2)), 'wait:80', 'right', pick([[2, 'ok'], [1, 'down'], [1, 'down*2']]), 'ok', arrow, arrow, 'ok'].map((a) => (typeof a === 'function' ? a() : a))],
        [2, () => [tab(int(1, 2)), 'wait:80', 'ok', 'wait:80', 'ok', 'wait:80', 'ok', 'wait:250', 'down', 'right*5', 'ok', 'down*' + int(1, 4), 'ok']],
        [1, () => [watch, 'right', 'down', 'ok']],
        [2, () => [tab(3), 'down*3', 'ok']], [1, () => [tab(3), 'down*2', 'ok']],
        [2, () => [tab(3), 'down', 'ok', 'signin:' + pick([[1, 'test'], [1, 'other']])]],
    ];
    if (faults) {
        const modes = [
            [4, 'ok'], [3, 'slow'], [2, '500'], [2, 'drop'], [2, 'cut'], [2, 'hang'],
            [1, 'stall'], [1, 'junk'], [1, 'empty'], [1, 'down'], [1, 'mix'],
        ];
        table.push(
            [6, () => 'net:' + pick(modes)],
            // Sair do teste de ligação a meio e ir ver um canal, numa conta em que só o HLS abre.
            [2, () => [watch, 'net:stall', tab(3), 'down*3', 'ok', 'wait:100', watch, 'wait:900', 'wait:900', 'wait:900']],
            [2, () => [tab(2), 'wait:80', 'ok', 'wait:80', 'net:slow', 'ok', 'offline', 'net:mix', 'online', 'wait:400']],
            [2, 'offline'], [3, 'online'], [2, 'hide'], [2, 'show'], [3, 'fail'], [2, 'end'], [1, 'reload'],
        );
    }
    const actions = [];
    while (actions.length < steps) actions.push(...[pick(table)].flat(Infinity));
    return actions;
}

/**
 * Um intermediário entre a app e o fake_xtream.py, que falha conforme o `mode`: slow (demora), 500,
 * drop (corta a ligação), cut (corta a meio), hang (não responde até voltar a ok), stall (não responde
 * só ao MPEG-TS), junk (HTML), empty (lista vazia), down (desligado) e mix (um ao acaso em cada pedido).
 */
async function faultyProxy(target) {
    const [host, port] = target.split(':');
    const sockets = new Set();
    const waiting = new Set();
    const proxy = { mode: 'ok', random: Math.random };
    const server = http.createServer((request, response) => {
        const mode = proxy.mode === 'mix'
            ? ['ok', 'ok', 'slow', '500', 'drop', 'cut'][Math.floor(proxy.random() * 6)] : proxy.mode;
        // Na TV a app pode falar com qualquer servidor; num browser é preciso esta autorização.
        response.setHeader('Access-Control-Allow-Origin', '*');
        const forward = () => {
            // O servidor a fingir só conhece a conta test; `other` serve para trocar de conta.
            const path = request.url.replace('username=other', 'username=test').replace('/other/', '/test/');
            const upstream = http.request({ host, port, path }, (answer) => {
                response.writeHead(answer.statusCode, { 'Content-Type': answer.headers['content-type'] || 'text/plain' });
                if (mode !== 'cut') return answer.pipe(response);
                return answer.once('data', (data) => {
                    response.write(data.subarray(0, data.length >> 1));
                    setTimeout(() => request.socket.destroy(), 20);
                });
            });
            upstream.on('error', () => request.socket.destroy());
            response.on('close', () => upstream.destroy());
            upstream.end();
        };
        if (mode === 'drop' || mode === 'down') request.socket.destroy();
        else if (mode === '500') response.writeHead(500).end('error');
        else if (mode === 'junk') response.end('<html>Service unavailable</html>');
        else if (mode === 'empty') response.end('[]');
        else if (mode === 'slow') setTimeout(forward, 50 + proxy.random() * 900);
        else if (mode === 'hang' || (mode === 'stall' && /ts$/.test(request.url))) waiting.add(forward);
        else forward();
    });
    server.on('connection', (socket) => {
        sockets.add(socket);
        socket.on('close', () => sockets.delete(socket));
    });
    await new Promise((resolve) => server.listen(0, '127.0.0.1', resolve));
    proxy.address = `127.0.0.1:${server.address().port}`;
    proxy.set = (mode) => {
        proxy.mode = mode;
        if (mode === 'down') sockets.forEach((socket) => socket.destroy());
        // Os pedidos presos respondem quando o servidor volta.
        if (mode === 'ok') waiting.forEach((forward) => forward());
        if (mode === 'ok' || mode === 'down') waiting.clear();
    };
    proxy.close = () => {
        sockets.forEach((socket) => socket.destroy());
        server.close();
    };
    return proxy;
}

/** Corre na página antes da app: acelera o relógio e define as verificações. */
function instrument(SPEED, MAX_NODES) {
    const { setTimeout: later, setInterval: every } = window;
    const started = Date.now();
    const now = Date.now;
    window.setTimeout = (action, delay, ...args) => later(action, (delay || 0) / SPEED, ...args);
    const intervals = new Set();
    const { clearInterval: stop } = window;
    window.setInterval = (action, delay, ...args) => {
        const id = every(action, (delay || 0) / SPEED, ...args);
        intervals.add(id);
        return id;
    };
    window.clearInterval = (id) => {
        intervals.delete(id);
        stop(id);
    };
    Date.now = () => Math.floor(started + (now() - started) * SPEED);

    const errors = [];
    const consoleError = console.error;
    console.error = (...args) => {
        errors.push('console.error: ' + args.join(' '));
        consoleError.apply(console, args);
    };

    let listener = {};
    let webapis;
    let hidden = false;
    Object.defineProperty(document, 'hidden', { get: () => hidden });
    Object.defineProperty(window, 'webapis', {
        get: () => webapis,
        set(value) {
            webapis = value;
            const { avplay } = value;
            const { setListener } = avplay;
            avplay.setListener = (next) => {
                listener = next;
                setListener(next);
            };
        },
    });

    const all = (selector, node) => [].slice.call((node || document).querySelectorAll(selector));
    const visible = (node) => node.offsetParent !== null;
    const one = (selector, node) => all(selector, node).filter(visible);
    let closedSince = 0;
    let account = localStorage.account;
    let signingIn = false;
    // O que tinha o foco em cada ecrã quando outro o tapou.
    const left = new WeakMap();
    const covered = new WeakMap();
    let previous = null;
    const name = (node) => (node.querySelector('.name, .caption') || node).textContent;
    window.addEventListener('keydown', () => {
        const screen = one('#app > .screen')[0];
        const focused = screen && one('.focus', screen);
        if (focused && focused.length === 1) left.set(screen, name(focused[0]));
    }, true);

    window.monkey = {
        hide(value) {
            hidden = value;
            document.dispatchEvent(new Event('visibilitychange'));
        },
        fail() { if (webapis.avplay.getState() !== 'NONE') listener.onerror('PLAYER_ERROR_CONNECTION_FAILED'); },
        end() { if (webapis.avplay.getState() === 'PLAYING') listener.onstreamcompleted(); },
        exitDialog: () => /exit|sair/i.test((document.querySelector('.dialog') || {}).textContent),
        login: () => one('.login').length > 0,
        /** O que está errado agora, em frases curtas. As falhas iguais têm de dar o mesmo texto. */
        check() {
            const wrong = errors.splice(0).concat(window.mockMistakes.splice(0));
            const screens = all('#app > .screen').filter((screen) => !screen.classList.contains('hidden'));
            all('#app > .screen.hidden').forEach((screen) => { if (!covered.has(screen)) covered.set(screen, localStorage.categories); });
            if (screens.length !== 1) return wrong.concat(screens.length + ' screens visible');
            const screen = screens[0];
            const dialogs = all('.dialog');
            if (dialogs.length > 1) wrong.push('more than one dialog');
            const watching = screen.classList.contains('player');
            const state = webapis.avplay.getState();

            const scope = dialogs[0] || screen;
            const focused = one('.focus', scope);
            if (focused.length > 1) wrong.push('more than one focus');
            if (!focused.length && (dialogs.length || !watching) && one('[data-focus], .row, .card', scope).length) {
                wrong.push('nothing has the focus');
            }
            focused.forEach((node) => {
                const box = node.getBoundingClientRect();
                if (box.left < 0 || box.top < 0 || box.right > 1920 || box.bottom > 1080) wrong.push('focus outside the screen');
            });

            if (!watching && !dialogs.length && focused.length === 1) {
                // Se entretanto se mexeu nas categorias, a que tinha o foco pode ter mudado de nome ou saído da lista.
                const same = covered.has(screen) && covered.get(screen) === localStorage.categories;
                covered.delete(screen);
                const before = same && !(previous && previous.classList.contains('player')) && left.get(screen);
                // "Continuar a ver" pode ter saído da lista.
                if (before && before !== name(focused[0]) && !/^(Continu)/.test(before)) wrong.push('Back does not return to where it was');
            }
            // Um aviso por cima não é ter saído do ecrã.
            if (!dialogs.length) previous = screen;
            if (intervals.size > 1) wrong.push('a timer was left running');

            const probing = document.body.classList.contains('probing');
            if (state !== 'NONE' && !watching && !probing) wrong.push('player open outside the player screen');
            if (state !== 'NONE' && hidden) wrong.push('player open in the background');
            if (all('video').length > 1) wrong.push('more than one player');
            if (document.body.classList.contains('playing') !== watching) wrong.push('the page background does not match the screen');
            // O ecrã diz que está a dar (sem mensagem de estado) e o AVPlay está fechado.
            const status = all('.status', screen).pop();
            if (!watching || status.textContent || state === 'PLAYING') closedSince = 0;
            else closedSince = closedSince || now();
            // Um menu de um vídeo não pode ficar aberto depois de ele fechar.
            if (/^(Audio and|Áudio e)/.test((document.querySelector('.menu') || {}).textContent) && !watching) wrong.push('a menu outlived its video');
            if (closedSince && now() - closedSince > 150) wrong.push('the screen says it is playing and it is not');

            const nodes = all('*').length;
            if (nodes > MAX_NODES) wrong.push('too many nodes');

            // A conta só muda no ecrã de entrada ou ao ser apagada.
            const login = screen.classList.contains('login');
            const changed = localStorage.account && localStorage.account !== account;
            if (changed && !login && !signingIn) wrong.push('the account changed on its own');
            account = localStorage.account;
            signingIn = login;

            const read = (key) => JSON.parse(localStorage.getItem(key));
            const favorites = read('favorites') || [];
            if (!Array.isArray(favorites) || favorites.some((id, i) => typeof id !== 'number' || favorites.indexOf(id) !== i)) {
                wrong.push('invalid favorites');
            }
            const categories = read('categories') || {};
            Object.keys(categories).forEach((kind) => ['order', 'hidden'].forEach((key) => {
                const ids = categories[kind][key];
                if (ids.some((id, i) => typeof id !== 'string' || ids.indexOf(id) !== i)) wrong.push('invalid categories');
            }));
            const progress = read('progress') || {};
            Object.keys(progress).forEach((key) => {
                const { kind, item, position, duration, at } = progress[key];
                if (key !== kind + ':' + item.id || !(position >= 0 && position < duration) || !(at > 0)) wrong.push('invalid progress');
            });
            return wrong;
        },
        describe() {
            const focused = one('.focus').map((node) => node.textContent.slice(0, 40) || node.className);
            return document.body.innerText.replace(/\s+/g, ' ').slice(0, 160) + ' | focus: ' + JSON.stringify(focused);
        },
    };
}

class Failure extends Error {}

const app = await start({ channels: 300, movies: 200, series: 30 });
const { page } = app;
const proxy = await faultyProxy(app.server);
const origin = `http://${app.server}`;
await page.send('Page.addScriptToEvaluateOnNewDocument', { source: `(${instrument})(${SPEED}, ${MAX_NODES})` });

async function check() {
    const wrong = page.problems.splice(0).map((problem) => problem.split('\n').slice(0, 2).join(' '));
    wrong.push(...await page.evaluate('monkey.check()'));
    if (wrong.length) throw new Failure(wrong[0]);
}

const ready = () => page.waitFor(`window.monkey && document.querySelector('#app .screen')`);
const down = (key, autoRepeat) =>
    page.send('Input.dispatchKeyEvent', { type: 'rawKeyDown', windowsVirtualKeyCode: KEYS[key], autoRepeat });
// Em segundo plano a app não recebe teclas: a primeira só chega depois de ela voltar.
const show = () => page.evaluate('document.hidden && monkey.hide(false)');

/** Voltar, as vezes que forem precisas, tem de chegar sempre à pergunta de saída. */
async function exit() {
    await show();
    for (let i = 0; i < 12; i++) {
        if (await page.evaluate('monkey.exitDialog()')) return page.press(KEYS.back);
        await page.press(KEYS.back);
        await check();
    }
    throw new Failure('Back does not reach the exit question');
}

async function signIn(username = 'test') {
    await show();
    if (!await page.evaluate(`monkey.login() && !document.querySelector('.dialog')`)) return;
    await page.evaluate(`document.activeElement.blur()`);
    await page.press(KEYS.up, 4);
    for (const value of [proxy.address, username, 'test']) {
        await page.press(KEYS.ok);
        await page.evaluate(`document.activeElement.value = ''`);
        await page.type(value);
        await page.press(KEYS.done);
    }
    await page.press(KEYS.ok);
}

async function act(action) {
    const [, name, times, held, value] = /^(\w+)(?:\*(\d+)|~(\d+)|:(.+))?$/.exec(action);
    if (KEYS[name] || name === 'type') await show();
    if (name === 'wait') {
        const limit = Date.now() + Number(value);
        do {
            await sleep(Math.min(100, Math.max(0, limit - Date.now())));
            await check();
        } while (Date.now() < limit);
    } else if (name === 'type') await page.type(value);
    else if (name === 'signin') await signIn(value);
    else if (name === 'exit') await exit();
    else if (name === 'net') proxy.set(value);
    else if (name === 'offline' || name === 'online') await page.evaluate(`window.dispatchEvent(new Event('${name}'))`);
    else if (name === 'hide' || name === 'show') await page.evaluate(`monkey.hide(${name === 'hide'})`);
    else if (name === 'fail' || name === 'end') await page.evaluate(`monkey.${name}()`);
    else if (name === 'reload') {
        await page.evaluate('window.monkey = null');
        await page.send('Page.reload');
        await ready();
    } else if (held) {
        for (let i = 0; i < held; i++) {
            await down(name, i > 0);
            await check();
        }
        await page.send('Input.dispatchKeyEvent', { type: 'keyUp', windowsVirtualKeyCode: KEYS[name] });
    } else {
        for (let i = 0; i < (times || 1); i++) {
            await page.press(KEYS[name]);
            await check();
        }
    }
    await check();
}

/** Com tudo outra vez a funcionar, a app tem de voltar às categorias, no máximo com um OK em "Tentar". */
async function recovers() {
    proxy.set('ok');
    for (const action of ['show', 'online', 'wait:700', 'exit', 'wait:300', 'signin', 'wait:700']) await act(action);
    const list = `document.querySelector('.screen:not(.hidden) .topbar') && document.querySelector('.screen:not(.hidden) .row:not(.hidden)')`;
    if (!await page.evaluate(`Boolean(${list})`)) {
        // O foco pode ter ficado noutro separador: "Tentar de novo" está logo abaixo.
        if (await page.evaluate(`/^SETTINGS|^DEFINI/i.test(document.querySelector('.screen:not(.hidden) .focus').textContent)`)) await act('down');
        await act('ok');
    }
    await page.waitFor(list, 4000).catch(async () => {
        throw new Failure('does not recover: ' + await page.evaluate('monkey.describe()'));
    });
    await check();
}

/** Corre uma sequência numa app acabada de instalar, já com a conta. Devolve a falha ou null. */
async function play(actions, seed, toTheEnd = true) {
    proxy.set('ok');
    proxy.random = random(seed + 1000);
    // Uma página do mesmo endereço sem a app, para poder apagar o que ela guardou.
    await page.goto(origin + '/app.css');
    await page.waitFor(`location.pathname === '/app.css' && document.readyState === 'complete'`);
    await page.evaluate(`localStorage.clear(); new Promise((resolve) => {
        indexedDB.deleteDatabase('offside').onsuccess = resolve;
    })`);
    const account = { server: `http://${proxy.address}`, username: 'test', password: 'test', formats: ['m3u8', 'ts'] };
    await page.evaluate(`localStorage.account = ${JSON.stringify(JSON.stringify(account))}`);
    page.problems.length = 0;
    await page.goto(origin + '/');
    await ready();
    let at = 0;
    try {
        for (; at < actions.length; at++) await act(actions[at]);
        if (toTheEnd) await recovers();
        return null;
    } catch (error) {
        if (!(error instanceof Failure)) throw error;
        return {
            message: error.message,
            actions: actions.slice(0, at + 1),
            recovering: at === actions.length,
            screen: await page.evaluate('monkey.describe()').catch(() => ''),
        };
    }
}

/** Procura o fim mais curto que ainda falha e tira-lhe pedaços cada vez mais pequenos. */
async function shrink(failure, seed) {
    let best = failure;
    const same = async (actions) => {
        for (let i = 0; i < 2; i++) {
            const found = await play(actions, seed, failure.recovering);
            if (found && found.message.slice(0, 25) === failure.message.slice(0, 25)) return found;
        }
        return null;
    };
    for (let size = 8; size < best.actions.length; size *= 2) {
        const found = await same(best.actions.slice(-size));
        if (found) best = found;
    }
    for (let size = best.actions.length >> 1; size >= 1; size = size === 1 && best.changed ? 1 : size >> 1) {
        best.changed = false;
        for (let from = best.actions.length - size; from > -size; from -= size) {
            const at = Math.max(0, from);
            const found = await same(best.actions.filter((_, i) => i < at || i >= at + size));
            if (found) best = { ...found, changed: true };
        }
    }
    return best;
}

const close = async () => {
    proxy.close();
    await app.close();
};
['SIGINT', 'SIGTERM'].forEach((signal) => process.once(signal, () => close().finally(() => process.exit(130))));

let failed = 0;
try {
    const [first, last = first] = options.seeds.split('-').map(Number);
    const seeds = options.play ? [0] : Array.from({ length: last - first + 1 }, (_, i) => first + i);
    for (const seed of seeds) {
        const actions = options.play ? options.play.trim().split(/\s+/) : sequence(seed, Number(options.steps), options.faults);
        let failure = null;
        for (let i = 0; i < Number(options.repeat) && !failure; i++) failure = await play(actions, seed);
        if (!failure) {
            console.log(`ok      seed ${seed}`);
            continue;
        }
        failed++;
        if (!options.play && !options['no-shrink']) failure = await shrink(failure, seed);
        console.log(`FAILED  seed ${seed}: ${failure.message}\n        --play "${failure.actions.join(' ')}"\n        ${failure.screen}`);
    }
} finally {
    await close();
}
process.exitCode = failed ? 1 : 0;
