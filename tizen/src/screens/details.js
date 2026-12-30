import { button, createFocus, createList, createText, el, poster } from '../dom.js';
import { length, position } from '../format.js';
import { errorDetail, errorText, t } from '../strings.js';
import { stateView } from './home.js';

// Entre fechar um episódio e abrir o seguinte, para o servidor dar a primeira ligação por fechada.
const NEXT_EPISODE_DELAY = 300;

function summary(item) {
    const cover = el('div', 'cover', poster(item.poster, item.name));
    const meta = el('div', 'meta');
    const plot = createText('plot', item.plot);
    return {
        cover,
        meta,
        plot,
        fill(info) {
            meta.textContent = [info.year, info.genre, info.duration && length(info.duration)].filter(Boolean).join(' · ');
            plot.set(info.plot || item.plot || '');
            if (!item.poster && info.poster) cover.replaceChild(poster(info.poster, item.name), cover.firstChild);
        },
    };
}

export function movieScreen(app, movie) {
    const about = summary(movie);
    const actions = el('div', 'actions');
    const node = el('div', 'screen detail-screen', [
        about.cover,
        el('div', 'about', [el('h1', '', movie.name), about.meta, about.plot.node, actions]),
    ]);
    const focus = createFocus(node);
    // O detalhe é um extra: se o servidor não o tiver, o filme abre na mesma.
    app.client.movieInfo(app.account, movie.id).then(about.fill).catch(() => {});

    return {
        node,
        shown() {
            const entry = app.progress.get('movie', movie.id);
            const play = (start) => () => app.openVod({ kind: 'movie', item: movie, title: movie.name, start });
            actions.textContent = '';
            (entry && !entry.watched
                ? [button(t('resume_at') + ' (' + position(entry.position) + ')', play(entry.position)), button(t('play_from_start'), play(0))]
                : [button(t('play'), play(0))]
            ).forEach((action) => actions.appendChild(action));
            focus.set(actions.firstChild);
            about.plot.draw();
        },
        onKey(key) {
            if (key === 'back') app.back();
            else if (focus.current !== about.plot.node || !about.plot.onKey(key)) focus.onKey(key);
            return true;
        },
    };
}

export function seriesScreen(app, series) {
    const about = summary(series);
    const state = stateView();
    const heading = el('div', 'title');
    const hint = el('div', 'detail hidden', t('episodes_hint'));
    const list = createList({
        rowHeight: 90,
        visible: 9,
        render(row, episode) {
            const entry = app.progress.get('series', episode.id);
            row.appendChild(el('div', 'number', episode.number === null ? '' : String(episode.number)));
            row.appendChild(el('div', 'name ellipsis', label(episode)));
            let aside = episode.duration ? length(episode.duration) : '';
            if (entry) {
                aside = entry.watched ? t('watched')
                    : Math.ceil((entry.duration - entry.position) / 60000) + ' ' + t('minutes_left');
            }
            row.appendChild(el('div', 'aside', aside));
        },
        onOk: (episode) => play(episode),
    });
    const node = el('div', 'screen detail-screen', [
        el('div', 'side', [about.cover, el('h2', '', series.name), about.meta, about.plot.node]),
        el('div', 'episodes', [
            el('div', 'heading', [heading, hint]), list.node, state.node,
        ]),
    ]);
    const focus = createFocus(node);
    let seasons = [];
    let season = 0;
    let episodes = [];
    let loading = false;

    const label = (episode) => episode.title || t('episode') + ' ' + (episode.number === null ? '' : episode.number);
    const seasonName = (number) => (number === 0 ? t('extras') : t('season') + ' ' + number);

    function showSeason(index, selected) {
        season = index;
        heading.textContent = seasonName(seasons[season]).toUpperCase()
            + (seasons.length > 1 ? ' (' + (season + 1) + ' ' + t('season_of') + ' ' + seasons.length + ')' : '');
        const shown = episodes.filter((episode) => episode.season === seasons[season]);
        list.setItems(shown, Math.max(0, shown.map((episode) => episode.id).indexOf(selected)));
    }

    function play(episode, delay) {
        const at = episodes.indexOf(episode);
        const entry = app.progress.get('series', episode.id);
        const other = (next) => next && (() => play(next, NEXT_EPISODE_DELAY));
        // Ao voltar do leitor, a lista tem de estar no episódio que se viu, que pode já ser outro.
        showSeason(seasons.indexOf(episode.season), episode.id);
        app.openVod({
            kind: 'series',
            item: episode,
            series: { id: series.id },
            title: series.name,
            subtitle: seasonName(episode.season) + ' · ' + label(episode),
            start: entry ? entry.position : 0,
            previous: other(episodes[at - 1]),
            next: other(episodes[at + 1]),
            delay,
        });
    }

    function enterPlot(value) {
        list.setFocused(!value);
        focus.set(value ? about.plot.node : null);
    }

    function load() {
        if (loading) return;
        loading = true;
        list.node.classList.add('hidden');
        state.busy(t('loading'));
        focus.set(null);
        app.client.seriesInfo(app.account, series.id).then((found) => {
            loading = false;
            about.fill(found.info);
            episodes = found.episodes;
            if (!episodes.length) return focus.set(state.show(t('episodes_none'), '', app.back, t('back')));
            episodes.forEach((episode) => { if (seasons.indexOf(episode.season) < 0) seasons.push(episode.season); });
            hint.classList.toggle('hidden', seasons.length < 2);
            state.hide();
            focus.set(null);
            list.node.classList.remove('hidden');
            list.setFocused(true);
            // Abre no último episódio visto. Sem nenhum, na primeira temporada que não seja a de extras.
            const seen = app.progress.lastEpisode(series.id);
            const known = seen ? seasons.indexOf(seen.item.season) : -1;
            const first = seasons[0] === 0 && seasons.length > 1 ? 1 : 0;
            return showSeason(known >= 0 ? known : first, seen && seen.item.id);
        }).catch((error) => {
            loading = false;
            seasons = [];
            focus.set(state.show(errorText(error), errorDetail(error), load));
        });
    }
    load();

    return {
        node,
        shown() {
            about.plot.draw();
            if (list.size) list.redraw();
        },
        reload() { if (!list.size) load(); },
        onKey(key) {
            if (key === 'back') {
                app.back();
                return true;
            }
            const inPlot = focus.current === about.plot.node;
            if (inPlot && about.plot.onKey(key)) return true;
            if (!list.size) return focus.onKey(key);
            if (inPlot) {
                if (key === 'down' || key === 'right') enterPlot(false);
            } else if (key === 'left' && season > 0) showSeason(season - 1);
            else if (key === 'right' && season < seasons.length - 1) showSeason(season + 1);
            // O resumo comprido fica à esquerda: chega-se lá com ← na primeira temporada ou ↑ no primeiro episódio.
            else if (key === 'left' ? about.plot.long : key !== 'right' && !list.onKey(key) && key === 'up' && about.plot.long) {
                enterPlot(true);
            }
            return true;
        },
    };
}
