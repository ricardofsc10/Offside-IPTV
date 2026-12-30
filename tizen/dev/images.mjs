// Desenha o ícone da app e as imagens que a loja da Samsung pede, em docs/store/samsung. Só é preciso
// correr quando o visual muda. Todos os nomes são inventados (tools/fake_xtream.py).
import { copyFileSync, readFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { start } from '../tests/support.mjs';
import { launch } from './browser.mjs';

const root = dirname(dirname(fileURLToPath(import.meta.url)));
const store = join(root, '../docs/store/samsung');
const font = readFileSync(join(root, '../app/src/main/res/font/barlow_semicondensed_extrabold.ttf')).toString('base64');

async function draw(file, width, height, background, body) {
    const page = await launch({ width, height });
    await page.send('Emulation.setDefaultBackgroundColorOverride', { color: { r: 0, g: 0, b: 0, a: 0 } });
    const html = `<style>
        @font-face { font-family: Barlow; src: url(data:font/ttf;base64,${font}); }
        body { margin: 0; height: ${height}px; background: ${background}; display: flex; align-items: center; justify-content: center; }
        .logo { background: #f5f7fa; color: #0b1220; font-family: Barlow; line-height: 1; border-bottom: .146em solid #19e08a; padding: .23em .354em .27em; }
        .field { width: 100%; height: 100%; background: linear-gradient(115deg, #0b1220 0 46%, #121b2c 46% 60%, #1c2638 60% 74%, #19e08a 74% 75%, #121b2c 75%); }
    </style>${body}`;
    await page.evaluate(`document.write(${JSON.stringify(html)}), document.close()`);
    await page.evaluate('document.fonts.load("96px Barlow").then(() => 1)');
    await page.screenshot(file);
    await page.close();
}

const logo = (size) => `<div class="logo" style="font-size:${size}px">OFFSIDE</div>`;

async function screenshots() {
    const app = await start({ channels: 600, movies: 1500, series: 300 });
    const shot = (name) => app.page.screenshot(join(store, name + '.jpg'));
    await app.signIn();
    await shot('screenshot-1-categories');
    // Documentários: nem canais de desporto nem nomes de competições.
    await app.press('down', 5);
    await app.press('ok');
    await app.page.waitFor(`document.querySelector('.screen:not(.hidden) .row.focus .number')`);
    await shot('screenshot-2-channels');
    await app.press('ok');
    await app.video();
    await app.page.waitFor(`document.querySelectorAll('.guide div').length === 2`);
    await new Promise((resolve) => setTimeout(resolve, 500));
    await shot('screenshot-3-player');
    await app.press('back', 2);
    await app.press('up', 8);
    await app.press('right');
    await app.press('ok');
    await app.see('Filmes 1');
    await app.press('ok');
    await app.page.waitFor(`document.querySelectorAll('.poster.loaded').length === 14`);
    await shot('screenshot-4-movies');
    await app.close();
}

await Promise.all([
    draw(join(root, 'static/icon.png'), 512, 423, '#0b1220', logo(96)),
    draw(join(store, 'logo-1920x1080.png'), 1920, 1080, 'transparent', logo(300)),
    draw(join(store, 'background-1920x1080.jpg'), 1920, 1080, '#0b1220', '<div class="field"></div>'),
    screenshots(),
]);
copyFileSync(join(root, 'static/icon.png'), join(store, 'icon-512x423.png'));
