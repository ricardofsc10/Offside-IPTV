// As listas de canais, filmes e séries em IndexedDB. Corre num worker, para ler 50 000 filmes não
// parar o ecrã. Cada categoria é um só registo: abrir uma categoria é uma leitura, e gravar tudo são
// umas dezenas de escritas em vez de dezenas de milhares.
import { matcher } from './search.js';
import { parseCategories, parseItems, XtreamError } from './xtream.js';

const DATABASE = 'offside';
const OTHER = 'other';
const DAY = 24 * 3600 * 1000;
let opening = null;
// Quantas vezes se apagou tudo: uma gravação que começou antes não pode voltar a escrever.
let cleared = 0;

function open() {
    if (!opening) {
        opening = new Promise((resolve, reject) => {
            const request = indexedDB.open(DATABASE, 1);
            request.onupgradeneeded = () => {
                request.result.createObjectStore('meta');
                request.result.createObjectStore('items');
            };
            request.onsuccess = () => {
                // Se a TV fechar a base de dados, o pedido seguinte abre-a outra vez.
                request.result.onclose = () => { opening = null; };
                resolve(request.result);
            };
            request.onerror = () => reject(new XtreamError('storage'));
        });
        opening.catch(() => { opening = null; });
    }
    return opening;
}

/** Corre `work` numa transação e devolve o resultado quando ela fica gravada. */
function transaction(mode, work) {
    return open().then((db) => new Promise((resolve, reject) => {
        const tx = db.transaction(['meta', 'items'], mode);
        const output = {};
        tx.oncomplete = () => resolve(output.value);
        tx.onerror = tx.onabort = () => reject(new XtreamError('storage'));
        try {
            work(tx.objectStore('meta'), tx.objectStore('items'), output);
        } catch (e) {
            tx.abort(); // Senão ficava gravado o que já tinha sido pedido.
        }
    }));
}

// As chaves são [tipo, categoria]. Uma lista vazia vem depois de qualquer texto na ordem do IndexedDB.
const allOf = (kind) => IDBKeyRange.bound([kind], [kind, []]);

function read(work) {
    return transaction('readonly', (meta, items, output) => {
        const request = work(meta, items);
        request.onsuccess = () => { output.value = request.result; };
    });
}

/** Percorre as categorias uma a uma, sem as ter todas em memória. `visit` devolve false para parar. */
function scan(kind, visit) {
    return transaction('readonly', (meta, items) => {
        items.openCursor(allOf(kind)).onsuccess = (event) => {
            const cursor = event.target.result;
            if (cursor && visit(cursor.value, cursor.key[1]) !== false) cursor.continue();
        };
    });
}

export const core = {
    ping: () => Promise.resolve(true),

    meta: (kind) => read((meta) => meta.get(kind)),

    items: (kind, category) => read((meta, items) => items.get([kind, category])).then((found) => found || []),

    /** Troca a lista inteira de uma vez: se falhar a meio, fica a que lá estava. */
    save(kind, categoriesText, bytes, now, owner) {
        const mine = cleared;
        const groups = {};
        const names = parseCategories(categoriesText);
        const named = names.length;
        names.forEach((category) => { groups[category.id] = []; });
        parseItems[kind](new TextDecoder().decode(bytes)).forEach((item) => {
            const key = item.category !== null && groups[item.category] ? item.category : OTHER;
            delete item.category;
            (groups[key] = groups[key] || []).push(item);
        });
        if (!names.some((category) => category.id === OTHER)) names.push({ id: OTHER, name: null });
        const categories = names
            .filter((category) => groups[category.id] && groups[category.id].length)
            .map((category) => ({ id: category.id, name: category.name, count: groups[category.id].length }));
        const record = { updatedAt: now, owner, categories };
        return core.meta(kind).then((old) => {
            // Um servidor com problemas responde listas vazias: não podem apagar as que já cá estão. Se um
            // dia depois continuarem vazias, é porque foram mesmo tiradas.
            const had = old && old.owner === owner ? old.categories : [];
            const lostNames = !named && had.some((category) => category.name !== null);
            if (mine !== cleared) throw new XtreamError('network');
            if (had.length && (!categories.length || lostNames) && !(old.emptySince && now - old.emptySince > DAY)) {
                old.emptySince = old.emptySince || now;
                return transaction('readwrite', (meta) => meta.put(old, kind))
                    .then(() => { throw new XtreamError('malformed'); });
            }
            return transaction('readwrite', (meta, items) => {
                items.delete(allOf(kind));
                categories.forEach((category) => items.put(groups[category.id], [kind, category.id]));
                meta.put(record, kind);
            });
        }).then(() => record);
    },

    search(kind, query, limit, hidden) {
        const matches = matcher(query);
        const found = [];
        const seen = {};
        return scan(kind, (items, category) => {
            if (hidden.indexOf(category) >= 0) return true;
            for (let i = 0; i < items.length && found.length < limit; i++) {
                const item = items[i];
                if (!seen[item.id] && matches(item.name)) {
                    seen[item.id] = true;
                    found.push(item);
                }
            }
            return found.length < limit;
        }).then(() => found);
    },

    /** Os itens com estes ids, pela mesma ordem. Os que já não existem ficam de fora. */
    byIds(kind, ids) {
        const found = {};
        ids.forEach((id) => { found[id] = null; });
        return scan(kind, (items) => items.forEach((item) => {
            if (found[item.id] === null) found[item.id] = item;
        })).then(() => ids.map((id) => found[id]).filter(Boolean));
    },

    clear() {
        cleared++;
        return transaction('readwrite', (meta, items) => {
            meta.clear();
            items.clear();
        });
    },
};
