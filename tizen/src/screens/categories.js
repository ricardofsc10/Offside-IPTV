import { createList, el } from '../dom.js';
import { t } from '../strings.js';

/** Todas as categorias de um tipo, para mostrar ou esconder: OK troca. */
export function categoriesScreen(app, kind, categories, selected) {
    const prefs = app.categories;
    const total = el('div', 'detail');
    const isHidden = (entry) => entry.category && prefs.isHidden(kind, entry.category.id);
    const ids = categories.map((category) => category.id);
    const list = createList({
        rowHeight: 90,
        visible: 9,
        render(row, entry) {
            row.classList.toggle('off', Boolean(isHidden(entry)));
            row.appendChild(el('div', 'name ellipsis' + (entry.category ? '' : ' special'), entry.name));
            if (entry.category) row.appendChild(el('div', 'aside', t(isHidden(entry) ? 'category_hidden' : 'category_visible')));
        },
        onOk(entry) {
            if (!entry.category) entry.run();
            else if (isHidden(entry)) prefs.show(kind, [entry.category.id]);
            else prefs.hide(kind, [entry.category.id]);
            draw();
        },
    });
    const node = el('div', 'screen', [
        el('div', 'heading', [el('div', 'title ellipsis', t('manage_categories').toUpperCase()), total]),
        el('p', 'muted note', t('manage_help')),
        list.node,
    ]);

    function draw() {
        const visible = ids.filter((id) => !prefs.isHidden(kind, id)).length;
        total.textContent = visible + ' ' + t('season_of') + ' ' + ids.length + ' ' + t('visible_count');
        list.redraw();
    }

    const actions = [
        { name: t('show_all'), run: () => prefs.show(kind, ids) },
        { name: t('hide_all'), run: () => prefs.hide(kind, ids) },
        { name: t('provider_order'), run: () => { prefs.setOrder(kind, []); fill(list.index); } },
    ];
    function fill(index) {
        const entries = prefs.sorted(kind, categories).map((category) => ({ category, name: category.name || t('other') }));
        const at = entries.map((entry) => entry.category.id).indexOf(selected);
        list.setItems(actions.concat(entries), index === undefined ? actions.length + Math.max(0, at) : index);
    }
    fill();
    draw();

    return {
        node,
        shown() { list.setFocused(true); },
        onKey(key) {
            if (key === 'back') app.back();
            else list.onKey(key);
            return true;
        },
    };
}
