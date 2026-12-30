import { createFocus, createGrid, createList, el, poster } from '../dom.js';
import { errorDetail, errorText, t } from '../strings.js';
import { stateView } from './home.js';
import { endsEditing, isEditing } from './login.js';

const SEARCH_DELAY = 300;

/** A lista de canais, com os favoritos à direita de cada linha: → entra lá e OK marca ou desmarca. */
function channelList(app, visible, channels) {
    let onStar = false;
    const list = createList({
        rowHeight: 90,
        visible,
        render(row, channel) {
            const favorite = app.favorites.has(channel.id);
            const active = onStar && channel === list.item;
            row.classList.toggle('starring', active);
            row.appendChild(el('div', 'number', channel.number === null ? '' : String(channel.number)));
            row.appendChild(el('div', 'name ellipsis', channel.name));
            if (active) row.appendChild(el('div', 'star active', t(favorite ? 'favorite_remove' : 'favorite_add')));
            else if (favorite) row.appendChild(el('div', 'star', t('favorite')));
        },
        onOk(channel, index) {
            if (!onStar) return app.openPlayer(channels(), index);
            app.favorites.toggle(channel.id);
            return list.redraw();
        },
    });
    const { onKey } = list;
    list.onKey = (key) => {
        if (key === 'left' || key === 'right') {
            onStar = key === 'right';
            list.redraw();
            return true;
        }
        if (key !== 'ok' && onStar) {
            onStar = false;
            list.redraw();
        }
        return onKey(key);
    };
    return list;
}

function posterGrid(app, kind) {
    return createGrid({
        columns: 7,
        cellWidth: 249,
        cellHeight: 424,
        visible: 2,
        render(card, item) {
            card.appendChild(poster(item.poster, item.name));
            const entry = kind === 'movie' && app.progress.get('movie', item.id);
            if (entry && !entry.watched) {
                const bar = el('div', 'progress', el('div', 'done'));
                bar.firstChild.style.width = 100 * entry.position / entry.duration + '%';
                card.appendChild(bar);
            }
            card.appendChild(el('div', 'caption', item.name));
        },
        onOk: (item) => (kind === 'movie' ? app.openMovie(item) : app.openSeries(item)),
    });
}

/**
 * Os canais, filmes ou séries de uma categoria, ou de uma pesquisa se `load` receber o texto escrito
 * (`searching`). `empty` é o texto para quando não há nada.
 */
export function itemsScreen(app, { kind, title, load, empty, searching }) {
    const state = stateView();
    let items = [];
    const list = kind === 'live' ? channelList(app, searching ? 8 : 10, () => items) : posterGrid(app, kind);
    const input = el('input');
    input.type = 'text';
    input.tabIndex = -1;
    const box = el('div', 'field search', input);
    box.setAttribute('data-focus', '');
    box.onOk = () => {
        box.classList.add('editing');
        input.focus();
    };
    input.addEventListener('blur', () => box.classList.remove('editing'));
    const heading = el('div', 'heading', [
        el('div', 'title ellipsis', title),
        el('div', 'detail', kind === 'live' ? t('favorites_hint') : ''),
    ]);
    const node = el('div', 'screen', [searching ? box : heading, list.node, state.node]);
    const focus = createFocus(node);
    let timer = null;
    let last = 0;
    let alive = true;

    function enterList(value) {
        list.setFocused(value);
        focus.set(value ? null : searching ? box : null);
    }

    function run(query) {
        const mine = ++last;
        list.node.classList.add('hidden');
        state.busy(t('loading'));
        enterList(false);
        load(query).then((found) => {
            if (!alive || mine !== last) return;
            items = found;
            list.setItems(found);
            if (!found.length) {
                if (searching) state.show(t('no_results'));
                else focus.set(state.show(empty || t('category_empty'), '', app.back, t('back')));
                return;
            }
            state.hide();
            list.node.classList.remove('hidden');
            if (!searching) enterList(true);
        }).catch((error) => {
            if (!alive || mine !== last) return;
            focus.set(state.show(errorText(error), errorDetail(error), () => run(query)));
        });
    }

    function search() {
        clearTimeout(timer);
        const query = input.value.trim();
        if (query.length < 2) {
            last++;
            items = [];
            list.setItems(items);
            list.node.classList.add('hidden');
            enterList(false);
            state.show(t(query ? 'search_short' : 'search_hint'));
            return;
        }
        timer = setTimeout(() => run(query), SEARCH_DELAY);
    }

    if (searching) {
        input.placeholder = title;
        input.addEventListener('input', search);
        search();
        focus.set(box);
    } else {
        run();
    }

    return {
        node,
        closed() {
            alive = false;
            clearTimeout(timer);
        },
        shown() { if (list.size) list.redraw(); },
        /** Ao voltar do leitor, a lista fica no canal que estava a dar. */
        select(index) { list.setItems(items, index); },
        onRawKey(event) {
            if (!isEditing()) return false;
            // Manter OK premido para abrir o teclado não pode fechá-lo logo.
            if (!event.repeat && endsEditing(event)) {
                input.blur();
                if (event.keyCode === 13 && list.size && !list.node.classList.contains('hidden')) enterList(true);
            }
            return true;
        },
        onKey(key) {
            if (key === 'back') {
                app.back();
                return true;
            }
            if (focus.current === null && list.size) {
                if (!list.onKey(key) && key === 'up' && searching) enterList(false);
                return true;
            }
            if (key === 'down' && searching && list.size && !list.node.classList.contains('hidden')) {
                enterList(true);
                return true;
            }
            return focus.onKey(key);
        },
    };
}
