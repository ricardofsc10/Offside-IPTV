import { core } from './library-core.js';
import { XtreamError } from './xtream.js';

const STALE_AFTER = 12 * 3600 * 1000;
const WORKER_START = 3000;

/**
 * Chama a biblioteca no worker. O código dele vem dentro da app (WORKER_SOURCE, posto pelo build)
 * porque a TV abre a página como ficheiro. Se o worker não arrancar, corre tudo aqui: mais lento, mas igual.
 */
function connect() {
    const local = (method, args) => Promise.resolve().then(() => core[method](...args));
    let worker;
    try {
        worker = new Worker(URL.createObjectURL(new Blob([WORKER_SOURCE], { type: 'text/javascript' })));
    } catch (e) {
        return Promise.resolve(local);
    }
    const waiting = {};
    let last = 0;
    worker.onmessage = (event) => {
        const { id, value, error } = event.data;
        const call = waiting[id];
        delete waiting[id];
        if (error) call.reject(new XtreamError(error.kind, error.detail));
        else call.resolve(value);
    };
    const remote = (method, args, transfer) => new Promise((resolve, reject) => {
        waiting[++last] = { resolve, reject };
        worker.postMessage({ id: last, method, args }, transfer || []);
    });
    remote.worker = true;
    // A primeira chamada toca mesmo na base de dados: um worker sem acesso a ela também não serve.
    return new Promise((resolve) => {
        const fallback = () => {
            worker.terminate();
            resolve(local);
        };
        const timer = setTimeout(fallback, WORKER_START);
        worker.onerror = fallback;
        remote('meta', ['live']).then(() => {
            clearTimeout(timer);
            worker.onerror = null;
            resolve(remote);
        }, fallback);
    });
}

export function createLibrary({ client, account }) {
    const ready = connect();
    const running = {};
    const call = (method, args, transfer) => ready.then((run) => run(method, args, transfer));

    // A conta e as listas gravam-se em sítios diferentes: se faltar a luz a meio de uma troca de conta,
    // podem não bater certo. Cada lista diz de quem é, e a de outra conta não conta.
    const ownerName = (owner) => owner.server + ' ' + owner.username;

    const library = {
        meta: (kind) => call('meta', [kind]).then((meta) => (meta && meta.owner === ownerName(account()) ? meta : null)),
        /** Se as listas são lidas fora da página, para o teste de ligação. */
        inWorker: () => ready.then((run) => run.worker === true),
        items: (kind, category) => call('items', [kind, category]),
        /** `hidden` são as categorias que não contam. */
        search: (kind, query, hidden) => call('search', [kind, query, 200, hidden]),
        byIds: (kind, ids) => (ids.length ? call('byIds', [kind, ids]) : Promise.resolve([])),
        clear: () => call('clear', []),
        isStale: (meta) => Math.abs(Date.now() - meta.updatedAt) > STALE_AFTER,

        /** Vai buscar a lista ao servidor. Dois pedidos ao mesmo tempo são o mesmo pedido. */
        refresh(kind, onProgress) {
            const owner = account();
            if (!owner) return Promise.reject(new XtreamError('network')); // Foi apagada entretanto.
            if (!running[kind] || running[kind].owner !== owner) {
                const mine = client.list(owner, kind, onProgress).then((list) => {
                    // A conta mudou entretanto: esta lista já não é dela.
                    if (account() !== owner) throw new XtreamError('network');
                    return call('save', [kind, list.categories, list.items, Date.now(), ownerName(owner)], [list.items]);
                });
                mine.owner = owner;
                running[kind] = mine;
                const done = () => { if (running[kind] === mine) delete running[kind]; };
                mine.then(done, done);
            }
            return running[kind];
        },
    };
    return library;
}
