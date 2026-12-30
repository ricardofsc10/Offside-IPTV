// Arranca a app num browser contra o tools/fake_xtream.py, para os testes *.e2e.mjs.
// SHOTS=pasta guarda capturas de ecrã.
import { spawn } from 'node:child_process';
import { rmSync, writeFileSync } from 'node:fs';
import { createServer } from 'node:net';
import { tmpdir } from 'node:os';
import { join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { launch } from '../dev/browser.mjs';
import { serve } from '../dev/serve.mjs';

export const KEY = {
    left: 37, up: 38, right: 39, down: 40, ok: 13, back: 10009, channelUp: 427, channelDown: 428, done: 65376, cancel: 65385,
    playPause: 10252, forward: 417, next: 10233, stop: 413,
};

const freePort = () => new Promise((resolve) => {
    const server = createServer().listen(0, '127.0.0.1', () => {
        const { port } = server.address();
        server.close(() => resolve(port));
    });
});

export async function start({ channels = 2000, movies = 1000, series = 100 } = {}) {
    const port = await freePort();
    const api = await freePort();
    const media = join(tmpdir(), `offside-media-${process.pid}.ts`);
    writeFileSync(media, Buffer.alloc(200000, 0x47));
    const script = fileURLToPath(new URL('../../tools/fake_xtream.py', import.meta.url));
    const fake = spawn('python3', [script, '--showcase', '--posters', '--channels', channels, '--movies', movies,
        '--series', series, '--port', api, '--live-file', media, '--movie-file', media, '--episode-file', media].map(String));
    await new Promise((resolve) => fake.stdout.once('data', resolve));
    const server = await serve(port, api);
    // Os canais só respondem em .m3u8: o .ts dá 404, e assim cada canal passa pelo segundo formato.
    server.rewrite = (url) => (/^\/live\//.test(url) ? url.replace(/\.ts$/, '.off').replace(/\.m3u8$/, '.ts') : url);
    const page = await launch();
    await page.goto(`http://127.0.0.1:${port}/`);

    const text = (selector) => page.evaluate(`(document.querySelector(${JSON.stringify(selector)}) || {}).textContent`);
    const app = {
        page,
        text,
        answer(value) { server.answer = value; },
        server: `127.0.0.1:${port}`,
        press: (key, times) => page.press(KEY[key], times),
        // Com um diálogo aberto, o foco que conta é o dele.
        focused: async () => (await text('#dialogs .focus')) || text('#app .screen:not(.hidden) .focus'),
        see: (value) => page.waitFor(`document.body.innerText.toLowerCase().includes(${JSON.stringify(value.toLowerCase())})`),
        video: () => page.waitFor(`document.getElementById('mock-video')`),
        shot: (name) => (process.env.SHOTS ? page.screenshot(join(process.env.SHOTS, name + '.png')) : undefined),
        async fill(value) {
            await app.press('ok');
            await page.waitFor(`document.activeElement.tagName === 'INPUT'`);
            await page.type(value);
            await app.press('done');
        },
        async signIn(shows = 'Sign in') {
            await app.see(shows);
            for (const value of [app.server, 'test', 'test']) await app.fill(value);
            await app.press('ok');
            await app.see('PT | Desporto');
        },
        async close() {
            await page.close();
            server.closeAllConnections();
            server.close();
            fake.kill();
            rmSync(media, { force: true });
        },
    };
    return app;
}
