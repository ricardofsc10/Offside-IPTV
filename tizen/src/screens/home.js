import { showMenu } from '../dialog.js';
import { button, createFocus, createList, el } from '../dom.js';
import { clock as time } from '../format.js';
import { count, errorDetail, errorText, megabytes, t } from '../strings.js';

const TABS = [['live', 'tab_channels'], ['movie', 'tab_movies'], ['series', 'tab_series'], ['settings', 'tab_settings']];

/** A barra de cima dos ecrãs principais. */
export function topBar(app, selected) {
    const clock = el('div', 'clock');
    const tick = () => { clock.textContent = time(Date.now() / 1000); };
    const tabs = {};
    TABS.forEach((tab) => {
        tabs[tab[0]] = button(t(tab[1]).toUpperCase(), () => app.openTab(tab[0]));
    });
    tabs[selected].classList.add('selected');
    const node = el('div', 'topbar', [el('div', 'logo', 'OFFSIDE')].concat(TABS.map((tab) => tabs[tab[0]]), clock));
    let timer = null;
    return {
        node,
        selected: tabs[selected],
        start() {
            tick();
            timer = setInterval(tick, 10000);
        },
        stop() { clearInterval(timer); },
    };
}

/** Mensagem no lugar de uma lista: a carregar, vazia ou um erro. Devolve o botão, se tiver um. */
export function stateView() {
    const node = el('div', 'state hidden');
    const waiting = el('p', 'busy');
    const waitingDetail = el('p', 'detail');
    return {
        node,
        /** A carregar. Mudar só o texto não pode recomeçar a animação. */
        busy(text, detail) {
            waiting.textContent = text;
            waitingDetail.textContent = detail || '';
            node.classList.remove('hidden');
            if (waiting.parentNode) return;
            node.textContent = '';
            node.appendChild(waiting);
            node.appendChild(waitingDetail);
        },
        show(text, detail, onOk, label) {
            node.textContent = '';
            node.classList.remove('hidden');
            node.appendChild(el('p', '', text));
            if (detail) node.appendChild(el('p', 'detail', detail));
            if (!onOk) return null;
            const action = button(label || t('retry'), onOk);
            node.appendChild(action);
            return action;
        },
        hide() { node.classList.add('hidden'); },
    };
}

/**
 * As categorias de um tipo (canais, filmes ou séries), com a pesquisa e os atalhos no topo. → numa
 * categoria abre o menu para a mover ou esconder.
 */
export function homeScreen(app, kind) {
    const { library, categories: prefs } = app;
    const bar = topBar(app, kind);
    const state = stateView();
    const list = createList({
        rowHeight: 90,
        visible: 9,
        render(row, entry) {
            row.classList.toggle('moving', Boolean(moving) && entry.id === moving.id);
            row.appendChild(el('div', 'name ellipsis' + (entry.special ? ' special' : ''), entry.name));
            const aside = entry.aside || (entry.count ? count(kind, entry.count) : '');
            if (aside) row.appendChild(el('div', 'aside', aside));
        },
        onOk: (entry) => entry.open(),
    });
    const hint = el('div', 'detail');
    const heading = el('div', 'heading', [el('div', 'title', t('categories').toUpperCase()), hint]);
    const node = el('div', 'screen', [bar.node, heading, list.node, state.node]);
    const focus = createFocus(node);
    // Todas, pela ordem do fornecedor. A escolhida pelo utilizador e as escondidas vêm de `prefs`.
    let categories = [];
    // A categoria que se está a mover e a ordem que havia antes.
    let moving = null;
    let inList = false;
    let alive = true;

    function enterList(value) {
        inList = value && list.size > 0;
        list.setFocused(inList);
        focus.set(inList ? null : bar.selected);
    }

    function entries() {
        const shortcuts = [{ key: 'search', name: t('search'), special: true, open: () => app.openSearch(kind) }];
        const add = (name, ids) => {
            if (ids.length) shortcuts.push({
                key: 'continue',
                name,
                special: true,
                open: () => app.openItems(kind, name, () => library.byIds(kind, ids)),
            });
        };
        if (kind === 'live') {
            shortcuts.push({
                key: 'favorites',
                name: t('favorites'),
                special: true,
                open: () => app.openItems(kind, t('favorites'), () => library.byIds(kind, app.favorites.ids()), t('favorites_none')),
            });
        } else {
            add(t('continue'), (kind === 'movie' ? app.progress.movies() : app.progress.series()).map((item) => item.id));
        }
        const visible = prefs.visible(kind, categories);
        const rows = visible.map((category) => {
            const name = category.name || t('other');
            const key = 'category ' + category.id;
            return {
                key, name, id: category.id, count: category.count, open: () => app.openItems(kind, name, () => library.items(kind, category.id)),
            };
        });
        const hidden = categories.length - visible.length;
        const manage = {
            key: 'manage', name: t('manage_categories'), special: true, aside: hidden + ' ' + t('hidden_count'), open: () => app.openCategories(kind, categories),
        };
        return { all: shortcuts.concat(rows, hidden ? manage : []), first: shortcuts.length };
    }

    function options(entry) {
        const { id } = entry;
        showMenu(entry.name, [
            { name: t('category_move'), onOk: () => move({ id, order: prefs.order(kind) }) },
            {
                name: t('category_hide'),
                onOk() {
                    prefs.hide(kind, [id]);
                    show({ categories });
                },
            },
            { name: t('manage_categories'), onOk: () => app.openCategories(kind, categories, id) },
        ]);
    }

    /** Começa ou, com null, acaba de mover uma categoria. */
    function move(next) {
        moving = next;
        show({ categories });
        list.redraw();
    }

    /** A ordem grava-se a cada passo, para uma lista que chegue entretanto do servidor não a desfazer. */
    function moveKey(key) {
        if (key === 'up' || key === 'down') {
            if (prefs.move(kind, categories, moving.id, key === 'up' ? -1 : 1)) show({ categories });
        } else if (key === 'ok') move(null);
        else if (key === 'back') {
            prefs.setOrder(kind, moving.order);
            move(null);
        }
    }

    function show(meta) {
        const first = !list.size;
        const selected = list.item && list.item.key;
        categories = meta.categories;
        if (moving && !categories.some((category) => category.id === moving.id)) moving = null;
        if (!categories.length) state.show(t('categories_none'));
        else if (prefs.visible(kind, categories).length) state.hide();
        else state.show(t('categories_all_hidden'));
        hint.textContent = !categories.length ? '' : t(moving ? 'category_moving' : 'categories_hint');
        list.node.classList.remove('hidden');
        const { all: next, first: start } = entries();
        // Com poucas entradas, o que vem por baixo tem de caber no ecrã.
        list.node.style.height = 90 * Math.min(9, next.length) + 'px';
        // Numa atualização o foco fica na mesma categoria; da primeira vez começa na primeira.
        // Se ela desapareceu, passa para a que ficou no lugar dela.
        const same = next.map((entry) => entry.key).indexOf(selected);
        list.setItems(next, first ? start : same >= 0 ? same : list.index);
        // Quem já anda nos separadores enquanto a lista carrega não pode perder o foco.
        if (first && (!focus.current || focus.current === bar.selected || !focus.current.offsetParent)) enterList(true);
    }

    function download() {
        const progress = (bytes) => {
            if (alive && !list.size) state.busy(t('updating'), megabytes(bytes));
        };
        return library.refresh(kind, progress).then((meta) => { if (alive) show(meta); });
    }

    function load() {
        list.node.classList.add('hidden');
        state.busy(t('loading'));
        focus.set(bar.selected);
        library.meta(kind).then((meta) => {
            if (!meta) return download();
            if (alive) show(meta);
            // Com uma lista já guardada, a atualização é por trás e uma falha não incomoda ninguém.
            if (library.isStale(meta)) download().catch(() => {});
            return undefined;
        }).catch((error) => {
            if (alive) focus.set(state.show(errorText(error), errorDetail(error), load));
        });
    }
    load();

    return {
        node,
        shown() {
            bar.start();
            // Ao voltar, os favoritos e o "Continuar a ver" podem ter mudado.
            if (list.size) show({ categories });
        },
        hidden: bar.stop,
        closed() { alive = false; },
        reload() { if (!list.size) load(); },
        onKey(key) {
            if (moving) {
                moveKey(key);
                return true;
            }
            if (key === 'back') {
                app.confirmExit();
                return true;
            }
            if (inList) {
                if (key === 'right' && list.item.id !== undefined) options(list.item);
                else if (!list.onKey(key) && key === 'up') enterList(false);
                return true;
            }
            if (key === 'down' && list.size) {
                enterList(true);
                return true;
            }
            return focus.onKey(key);
        },
    };
}
