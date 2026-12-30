// Conduz um Chromium pelo protocolo de depuração. O Playwright não fala com o Chromium 63, o motor
// das TVs de 2019, e é nesse que interessa testar. CHROME escolhe o executável.
import { spawn } from 'node:child_process';
import { mkdtempSync, rmSync, writeFileSync } from 'node:fs';
import { tmpdir } from 'node:os';
import { join } from 'node:path';

export async function launch({ width = 1920, height = 1080 } = {}) {
    const profile = mkdtempSync(join(tmpdir(), 'offside-chrome-'));
    const child = spawn(process.env.CHROME || 'google-chrome', [
        '--headless', '--no-sandbox', '--disable-gpu', '--mute-audio', '--hide-scrollbars', '--remote-debugging-port=0',
        '--autoplay-policy=no-user-gesture-required', '--lang=en-US',
        // Sem isto o Chrome espera pelo porta-chaves do ambiente de trabalho, que um servidor não tem.
        '--password-store=basic',
        // A pergunta do Chrome para guardar a palavra-passe engole teclas. As TVs não a têm.
        '--incognito',
        `--user-data-dir=${profile}`, `--window-size=${width},${height}`, 'about:blank',
    ]);
    const port = await new Promise((resolve, reject) => {
        let output = '';
        child.stderr.on('data', (data) => {
            output += data;
            const found = /DevTools listening on ws:\/\/[^:]+:(\d+)/.exec(output);
            if (found) resolve(found[1]);
        });
        child.on('exit', () => reject(new Error('The browser did not start: ' + output.slice(-500))));
    });
    // A página pode aparecer na lista um pouco depois de o browser responder.
    let target;
    while (!target) {
        const targets = await (await fetch(`http://127.0.0.1:${port}/json`)).json();
        target = targets.find((t) => t.type === 'page' && t.webSocketDebuggerUrl);
        if (!target) await new Promise((resolve) => setTimeout(resolve, 30));
    }
    const socket = new WebSocket(target.webSocketDebuggerUrl);
    await new Promise((resolve) => { socket.onopen = resolve; });

    const waiting = new Map();
    const problems = [];
    let last = 0;
    socket.onmessage = ({ data }) => {
        const message = JSON.parse(data);
        if (message.id) {
            waiting.get(message.id)(message);
            waiting.delete(message.id);
        } else if (message.method === 'Runtime.exceptionThrown') {
            const details = message.params.exceptionDetails;
            problems.push((details.exception && details.exception.description) || details.text);
        }
    };
    const send = (method, params = {}) => new Promise((resolve, reject) => {
        const id = ++last;
        waiting.set(id, (m) => (m.error ? reject(new Error(method + ': ' + m.error.message)) : resolve(m.result)));
        socket.send(JSON.stringify({ id, method, params }));
    });
    await send('Page.enable');
    await send('Runtime.enable');
    await send('Emulation.setDeviceMetricsOverride', { width, height, deviceScaleFactor: 1, mobile: false });

    const page = {
        problems,
        send,
        goto: (url) => send('Page.navigate', { url }),
        async evaluate(expression) {
            const { result, exceptionDetails } = await send('Runtime.evaluate',
                { expression, awaitPromise: true, returnByValue: true });
            if (exceptionDetails) throw new Error(result.description || exceptionDetails.text);
            return result.value;
        },
        async waitFor(expression, timeout = 6000) {
            const limit = Date.now() + timeout;
            while (Date.now() < limit) {
                if (await page.evaluate(`Boolean(${expression})`).catch(() => false)) return;
                await new Promise((resolve) => setTimeout(resolve, 30));
            }
            throw new Error('Timed out waiting for: ' + expression);
        },
        async press(keyCode, times = 1) {
            for (let i = 0; i < times; i++) {
                await send('Input.dispatchKeyEvent', { type: 'rawKeyDown', windowsVirtualKeyCode: keyCode });
                await send('Input.dispatchKeyEvent', { type: 'keyUp', windowsVirtualKeyCode: keyCode });
            }
        },
        async type(text) {
            for (const char of text) await send('Input.dispatchKeyEvent', { type: 'char', text: char });
        },
        async screenshot(path) {
            const { data } = await send('Page.captureScreenshot',
                path.endsWith('.jpg') ? { format: 'jpeg', quality: 85 } : { format: 'png' });
            writeFileSync(path, Buffer.from(data, 'base64'));
        },
        async close() {
            socket.close();
            const exited = new Promise((resolve) => child.once('exit', resolve));
            child.kill();
            await exited;
            rmSync(profile, { recursive: true, force: true, maxRetries: 5, retryDelay: 100 });
        },
    };
    return page;
}
