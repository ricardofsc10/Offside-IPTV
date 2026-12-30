// Junta a app em dist/ e cria o .wgt, ainda por assinar.
import { execFileSync } from 'node:child_process';
import { cpSync, mkdirSync, readdirSync, readFileSync, rmSync, writeFileSync } from 'node:fs';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { build } from 'esbuild';

const root = dirname(fileURLToPath(import.meta.url));
const dist = join(root, 'dist');
const { version } = JSON.parse(readFileSync(join(root, 'package.json'), 'utf8'));

rmSync(dist, { recursive: true, force: true });
mkdirSync(dist);
cpSync(join(root, 'static'), dist, { recursive: true });
cpSync(join(root, '../app/src/main/res/font'), join(dist, 'fonts'), { recursive: true });
// A licença da Barlow pede que o texto acompanhe a letra.
cpSync(join(root, '../docs/OFL-Barlow.txt'), join(dist, 'fonts/OFL_Barlow.txt'));
cpSync(join(root, '../LICENSE'), join(dist, 'LICENSE'));
const config = join(dist, 'config.xml');
writeFileSync(config, readFileSync(config, 'utf8').replace('@VERSION@', version));

const options = { bundle: true, format: 'iife', target: 'chrome63' }; // Tizen 5.0, as TVs de 2019.
// O worker vai dentro do app.js, como texto: ver src/library.js.
const worker = await build({ ...options, entryPoints: [join(root, 'src/worker.js')], minify: true, write: false });
await build({
    ...options,
    entryPoints: [join(root, 'src/main.js')],
    outfile: join(dist, 'app.js'),
    define: { VERSION: JSON.stringify(version), WORKER_SOURCE: JSON.stringify(worker.outputFiles[0].text) },
});

// A Samsung recusa nomes de ficheiros com sinais que não sejam espaços e _.
const names = readdirSync(dist).concat(readdirSync(join(dist, 'fonts')));
const refused = names.filter((name) => !/^[\w ]+(\.\w+)?$/.test(name));
if (refused.length) throw new Error(`Nomes que a Samsung recusa: ${refused.join(', ')}`);

const wgt = join(root, 'OffsideIPTV_unsigned.wgt');
rmSync(wgt, { force: true });
// No Windows o Python instala-se como `python`.
execFileSync(process.platform === 'win32' ? 'python' : 'python3', ['-m', 'zipfile', '-c', wgt, ...readdirSync(dist)], { cwd: dist });
console.log(`Offside IPTV ${version}: ${wgt}`);
