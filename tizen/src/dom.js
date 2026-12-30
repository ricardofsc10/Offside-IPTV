import { nextIndex, scrollTop } from './navigation.js';

/** Cria um elemento. Os textos entram sempre como texto, nunca como HTML: vêm do servidor. */
export function el(tag, className, content) {
    const node = document.createElement(tag);
    if (className) node.className = className;
    [].concat(content === undefined || content === null ? [] : content).forEach((child) => {
        node.appendChild(typeof child === 'object' ? child : document.createTextNode(child));
    });
    return node;
}

export function button(label, onOk) {
    const node = el('div', 'button', label);
    node.onOk = onOk;
    node.setAttribute('data-focus', '');
    return node;
}

/**
 * O foco é uma classe e não o foco do browser: focar um campo de texto abre logo o teclado da TV,
 * e aqui o teclado só pode abrir com OK.
 */
export function createFocus(root) {
    let current = null;
    const items = () => [].slice.call(root.querySelectorAll('[data-focus]'))
        .filter((node) => node.offsetParent !== null);
    const focus = {
        get current() { return current; },
        set(node) {
            if (current) current.classList.remove('focus');
            current = node || null;
            if (current) current.classList.add('focus');
        },
        first() { focus.set(items()[0]); },
        move(direction) {
            const nodes = items();
            const next = nextIndex(nodes.map((n) => n.getBoundingClientRect()), nodes.indexOf(current), direction);
            if (next < 0) return false;
            focus.set(nodes[next]);
            return true;
        },
        onKey(key) {
            if (key === 'ok') {
                if (current && current.onOk) current.onOk();
                return true;
            }
            return ['up', 'down', 'left', 'right'].indexOf(key) >= 0 && focus.move(key);
        },
    };
    return focus;
}

/** A barra que mostra onde se vai numa lista ou num texto maior do que o espaço dele. */
function createScrollbar() {
    const thumb = el('div', 'thumb');
    const node = el('div', 'scrollbar', thumb);
    return {
        node,
        draw(visible, total, top) {
            node.classList.toggle('hidden', total <= visible);
            if (total <= visible) return;
            const height = Math.max(5, 100 * visible / total);
            thumb.style.height = height + '%';
            thumb.style.top = (100 - height) * top / (total - visible) + '%';
        },
    };
}

const LINES_PER_STEP = 3;

/** Um texto com altura máxima. Só pode receber o foco se não couber, e então ↑ ↓ fazem-no andar. */
export function createText(className, value) {
    const text = el('div', 'text', value);
    const bar = createScrollbar();
    const node = el('div', className, [text, bar.node]);
    let top = 0;
    const box = {
        node,
        long: false,
        /** Volta a medir. Escondido não tem medidas: chama-se outra vez quando aparece. */
        draw() {
            const hidden = text.offsetHeight - node.clientHeight;
            box.long = hidden > 1;
            top = Math.max(0, Math.min(top, hidden));
            text.style.transform = 'translateY(' + -top + 'px)';
            bar.draw(node.clientHeight, box.long ? text.offsetHeight : 0, top);
            if (box.long) node.setAttribute('data-focus', '');
            else node.removeAttribute('data-focus');
        },
        set(next) {
            if (next === text.textContent) return;
            text.textContent = next;
            top = 0;
            box.draw();
        },
        /** Devolve false no princípio e no fim do texto, para o foco poder sair. */
        onKey(key) {
            if (key !== 'up' && key !== 'down') return false;
            const before = top;
            top += (key === 'down' ? LINES_PER_STEP : -LINES_PER_STEP) * parseFloat(getComputedStyle(node).lineHeight);
            box.draw();
            return top !== before;
        },
    };
    return box;
}

/**
 * Lista ou grelha que só tem na página as linhas à vista, para 20 000 canais custarem o mesmo que 10.
 * `cell(i)` cria a célula i e `render(celula, item)` preenche-a.
 */
function createWindow({ node, columns, visible, cell, render, onOk }) {
    const cells = [];
    let items = [];
    let index = 0;
    let top = 0;
    let focused = false;

    const scrollbar = createScrollbar();
    node.appendChild(scrollbar.node);

    for (let i = 0; i < visible * columns; i++) {
        cells.push(cell(i));
        node.appendChild(cells[i]);
    }

    function draw() {
        const rows = Math.ceil(items.length / columns);
        top = scrollTop(Math.floor(index / columns), top, visible, rows);
        scrollbar.draw(visible, rows, top);
        cells.forEach((target, i) => {
            const at = top * columns + i;
            const item = items[at];
            target.classList.toggle('hidden', !item);
            target.classList.toggle('focus', focused && at === index);
            if (item && target.item !== item) {
                target.item = item;
                target.textContent = '';
                render(target, item);
            }
        });
    }

    function step(by) {
        const next = Math.max(0, Math.min(items.length - 1, index + by));
        if (next === index) return false;
        index = next;
        draw();
        return true;
    }

    const lastRow = () => Math.floor((items.length - 1) / columns);
    const row = () => Math.floor(index / columns);

    return {
        node,
        get index() { return index; },
        get item() { return items[index]; },
        get size() { return items.length; },
        setItems(list, selected) {
            items = list;
            index = Math.max(0, Math.min(selected || 0, items.length - 1));
            top = Math.max(0, row() - (visible >> 1));
            draw();
        },
        setFocused(value) {
            focused = value;
            draw();
        },
        /** Volta a desenhar tudo, quando muda alguma coisa que não está nos itens. */
        redraw() {
            cells.forEach((target) => { target.item = null; });
            draw();
        },
        onKey(key) {
            if (key === 'up') return row() > 0 && step(-columns);
            if (key === 'down') return row() < lastRow() && step(columns);
            if (key === 'left') return index % columns > 0 && step(-1);
            if (key === 'right') return index % columns < columns - 1 && step(1);
            // Canal +/- salta uma página, para chegar depressa ao fim de listas grandes.
            if (key === 'channelUp') return step(-visible * columns);
            if (key === 'channelDown') return step(visible * columns);
            if (key === 'ok' && items.length) {
                onOk(items[index], index);
                return true;
            }
            return false;
        },
    };
}

export function createList({ rowHeight, visible, render, onOk }) {
    const node = el('div', 'list');
    node.style.height = rowHeight * visible + 'px';
    const cell = (i) => {
        const target = el('div', 'row hidden');
        target.style.top = i * rowHeight + 'px';
        return target;
    };
    return createWindow({ node, columns: 1, visible, cell, render, onOk });
}

export function createGrid({ columns, cellWidth, cellHeight, visible, render, onOk }) {
    const node = el('div', 'list');
    node.style.height = cellHeight * visible + 'px';
    const cell = (i) => {
        const target = el('div', 'card hidden');
        target.style.left = (i % columns) * cellWidth + 'px';
        target.style.top = Math.floor(i / columns) * cellHeight + 'px';
        return target;
    };
    return createWindow({ node, columns, visible, cell, render, onOk });
}

// Uma passagem rápida pela grelha não chega a pedir as capas que ficaram para trás.
const POSTER_DELAY = 150;
// O browser só abre 6 ligações por servidor. Se as capas as ocuparem todas, a API fica à espera.
const MAX_LOADING = 4;
const POSTER_TIMEOUT = 10000;
// Por servidor, o que está a carregar e o que espera: um que não responde só atrasa as capas dele.
const hosts = {};

function nextPoster(host) {
    // As capas de um ecrã que se fechou ou escondeu dão o lugar às que se estão a ver.
    host.loading.filter((entry) => !entry.node.offsetParent).forEach((entry) => {
        entry.finish(false);
        host.waiting.push(entry);
    });
    while (host.loading.length < MAX_LOADING && host.waiting.length) loadPoster(host, host.waiting.shift());
}

function loadPoster(host, { node, url }) {
    if (!node.isConnected) return;
    if (!node.offsetParent) {
        // O ecrã dela está escondido, por exemplo atrás do leitor: fica para quando voltar.
        setTimeout(() => queuePoster(node, url), 1000);
        return;
    }
    const image = el('img');
    const entry = { node, url };
    let timer = null;
    entry.finish = (loaded) => {
        clearTimeout(timer);
        image.onload = image.onerror = null;
        host.loading.splice(host.loading.indexOf(entry), 1);
        if (loaded) node.classList.add('loaded');
        else {
            image.src = '';
            if (image.parentNode) node.removeChild(image);
        }
    };
    const end = (loaded) => () => {
        entry.finish(loaded);
        nextPoster(host);
    };
    timer = setTimeout(end(false), POSTER_TIMEOUT);
    image.onload = end(true);
    image.onerror = end(false);
    host.loading.push(entry);
    image.src = url;
    node.appendChild(image);
}

function queuePoster(node, url) {
    const name = (/^\w+:\/\/([^/]+)/.exec(url) || [])[1] || '';
    const host = hosts[name] = hosts[name] || { loading: [], waiting: [] };
    host.waiting.push({ node, url });
    nextPoster(host);
}

/** Capa de um filme ou série. Sem imagem, ou se ela falhar, fica o nome. */
export function poster(url, name) {
    const node = el('div', 'poster', el('span', '', name));
    // As capas do TMDB vêm muitas vezes no tamanho original, pesado demais para a memória da TV.
    const light = url && url.replace(/(image\.tmdb\.org\/t\/p\/)[^/]+/, '$1w342');
    if (url) setTimeout(() => queuePoster(node, light), POSTER_DELAY);
    return node;
}
