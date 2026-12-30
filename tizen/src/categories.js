// A ordem das categorias e as que estão escondidas, por tipo (live, movie, series).

/**
 * A ordem completa depois de se mexer só em algumas, as que estão à vista: ocupam entre si os lugares
 * que já tinham, e as escondidas ficam onde estavam. É a mesma regra da app Android.
 */
export function mergeOrder(all, reordered) {
    const next = reordered.filter((id) => all.indexOf(id) >= 0);
    let i = 0;
    return all.map((id) => (reordered.indexOf(id) >= 0 ? next[i++] : id));
}

/** `storage` tem read() e write(value). As categorias novas do fornecedor aparecem no fim. */
export function createCategories(storage) {
    let saved = storage.read() || {};
    const of = (kind) => saved[kind] || { order: [], hidden: [] };
    const change = (kind, values) => {
        saved[kind] = Object.assign({}, of(kind), values);
        storage.write(saved);
    };
    const prefs = {
        /** Todas, pela ordem escolhida. */
        sorted(kind, categories) {
            const { order } = of(kind);
            if (!order.length) return categories;
            const place = {};
            order.forEach((id, i) => { place[id] = i; });
            const rank = (id) => (place[id] === undefined ? order.length : place[id]);
            // O sort do Chromium 63 não mantém a ordem dos empates.
            return categories.map((category, i) => ({ category, i }))
                .sort((a, b) => rank(a.category.id) - rank(b.category.id) || a.i - b.i)
                .map((entry) => entry.category);
        },
        visible: (kind, categories) => prefs.sorted(kind, categories).filter((category) => !prefs.isHidden(kind, category.id)),
        hidden: (kind) => of(kind).hidden,
        isHidden: (kind, id) => of(kind).hidden.indexOf(id) >= 0,
        hide(kind, ids) { change(kind, { hidden: of(kind).hidden.filter((id) => ids.indexOf(id) < 0).concat(ids) }); },
        show(kind, ids) { change(kind, { hidden: of(kind).hidden.filter((id) => ids.indexOf(id) < 0) }); },
        order: (kind) => of(kind).order,
        setOrder(kind, order) { change(kind, { order }); },
        /** Troca uma categoria com a visível do lado: `by` é -1 ou 1. Devolve false se já está na ponta. */
        move(kind, categories, id, by) {
            const ids = prefs.visible(kind, categories).map((category) => category.id);
            const from = ids.indexOf(id);
            if (from < 0 || from + by < 0 || from + by >= ids.length) return false;
            ids.splice(from, 1);
            ids.splice(from + by, 0, id);
            change(kind, { order: mergeOrder(prefs.sorted(kind, categories).map((category) => category.id), ids) });
            return true;
        },
        isEmpty: () => Object.keys(saved).every((kind) => !of(kind).order.length && !of(kind).hidden.length),
        clear() {
            saved = {};
            storage.write(saved);
        },
    };
    return prefs;
}
