// Onde ficou cada filme e episódio, para "Continuar a ver".

const KEEP = 300;
// Os primeiros segundos não contam como ter começado, e os créditos finais não contam como faltar ver.
const STARTED = 30000;
const FINISHED = 0.95;

/** `storage` tem read() e write(value). As posições são em milissegundos. */
export function createProgress(storage) {
    let entries = storage.read() || {};

    const newest = () => Object.keys(entries).map((key) => entries[key]).sort((a, b) => b.at - a.at);

    return {
        get: (kind, id) => entries[kind + ':' + id] || null,

        /** `item` é o filme ou o episódio; `series` é a série a que o episódio pertence. */
        save(kind, item, position, duration, series) {
            if (!(duration > 0) || position < STARTED) return;
            const watched = position / duration >= FINISHED;
            entries[kind + ':' + item.id] = {
                kind, item, series: series || null, position: watched ? 0 : position, duration, watched, at: Date.now(),
            };
            const keys = Object.keys(entries);
            if (keys.length > KEEP) {
                keys.sort((a, b) => entries[b].at - entries[a].at).slice(KEEP).forEach((key) => { delete entries[key]; });
            }
            storage.write(entries);
        },

        /** Os filmes a meio, do mais recente para o mais antigo. */
        movies: () => newest().filter((e) => e.kind === 'movie' && !e.watched).map((e) => e.item),

        /** As séries de que se viu algum episódio, pela ordem em que foram vistas. */
        series() {
            const seen = {};
            return newest().filter((e) => e.series && !seen[e.series.id] && (seen[e.series.id] = true)).map((e) => e.series);
        },

        /** O último episódio visto de uma série, ou null. */
        lastEpisode: (id) => newest().filter((e) => e.series && e.series.id === id)[0] || null,

        isEmpty: () => !Object.keys(entries).length,

        clear() {
            entries = {};
            storage.write(entries);
        },
    };
}
