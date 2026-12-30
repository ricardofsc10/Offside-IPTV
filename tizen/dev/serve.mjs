// Servidor de desenvolvimento: a app, o AVPlay a fingir e, na mesma porta, o tools/fake_xtream.py.
// Na app, o servidor é o próprio endereço desta página (por exemplo localhost:8097).
import { createReadStream, existsSync } from 'node:fs';
import http from 'node:http';
import { dirname, extname, join, normalize } from 'node:path';
import { fileURLToPath } from 'node:url';

const root = dirname(dirname(fileURLToPath(import.meta.url)));
const TYPES = { '.html': 'text/html', '.js': 'text/javascript', '.css': 'text/css', '.png': 'image/png', '.ttf': 'font/ttf' };

export function serve(port, apiPort) {
    const server = http.createServer((request, response) => {
        // Na TV a app fala com qualquer servidor. Aqui, o browser só deixa se este disser que sim.
        response.setHeader('Access-Control-Allow-Origin', '*');
        const path = decodeURIComponent(new URL(request.url, 'http://x').pathname);
        // Para os testes: `server.answer(url, response)` pode responder em vez do servidor.
        // `server.rewrite(url)` muda o que se pede ao servidor.
        const body = server.answer && server.answer(request.url, response);
        if (body !== undefined && body !== null) return response.end(body);
        if (/^\/(player_api\.php|live\/|movie\/|series\/|artwork\/)/.test(path)) {
            const upstream = http.request({ port: apiPort, host: '127.0.0.1', path: server.rewrite ? server.rewrite(request.url) : request.url, headers: request.headers },
                (answer) => {
                    response.writeHead(answer.statusCode, answer.headers);
                    answer.pipe(response);
                });
            upstream.on('error', () => { response.statusCode = 502; response.end(); });
            response.on('close', () => upstream.destroy());
            return upstream.end();
        }
        const file = path === '/$WEBAPIS/webapis/webapis.js'
            ? join(root, 'dev/avplay-mock.js')
            : join(root, 'dist', normalize(path === '/' ? '/index.html' : path));
        if (!existsSync(file) || !extname(file)) {
            response.statusCode = 404;
            return response.end();
        }
        response.setHeader('Content-Type', TYPES[extname(file)] || 'application/octet-stream');
        return createReadStream(file).pipe(response);
    });
    return new Promise((resolve) => server.listen(port, '127.0.0.1', () => resolve(server)));
}

if (process.argv[1] === fileURLToPath(import.meta.url)) {
    const port = Number(process.env.PORT || 8097);
    await serve(port, Number(process.env.API_PORT || 8099));
    console.log(`http://localhost:${port}`);
}
