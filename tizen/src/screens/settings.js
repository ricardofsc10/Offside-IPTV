import { tvInfo, USER_AGENT } from '../device.js';
import { showDialog } from '../dialog.js';
import { button, createFocus, el } from '../dom.js';
import { clock } from '../format.js';
import { createPlayer } from '../player.js';
import { errorDetail, errorText, megabytes, t } from '../strings.js';
import { streamSources } from '../xtream.js';
import { topBar } from './home.js';

// Muitas contas só deixam ter uma ligação, e o servidor demora a dar a anterior por fechada.
const BETWEEN_PROBES = 3000;

// "#### DESPORTO ####": um título no meio da lista, e não um canal.
const SEPARATOR = /([#=*_~•▬|-])\1/;

// O teste que está a correr. O AVPlay é um só: sair daqui tem de o largar, para não parar o canal seguinte.
let probing = null;

function stopProbe() {
    if (probing) probing.stop();
    probing = null;
    document.body.classList.remove('probing');
}

/** Abre um canal só com um formato e devolve o que aconteceu, para o teste de ligação. */
function probe(source) {
    return new Promise((resolve) => {
        const startedAt = Date.now();
        let settling = null;
        const finish = (text) => {
            stopProbe();
            resolve(text);
        };
        const player = createPlayer({
            avplay: window.webapis && window.webapis.avplay,
            userAgent: USER_AGENT,
            onState(next) {
                clearTimeout(settling);
                if (next.state === 'error') finish(next.failures[0].error);
                if (next.state !== 'playing') return;
                // Só conta quando há imagem: a TV pode abrir o canal e ficar ainda à espera de vídeo.
                const time = Date.now() - startedAt;
                settling = setTimeout(() => { if (probing === player) finish(t('test_opened') + ' ' + time + ' ms'); }, 500);
            },
        });
        probing = player;
        document.body.classList.add('probing');
        player.open([source]);
    });
}

export function settingsScreen(app) {
    const bar = topBar(app, 'settings');
    const languages = [[null, t('language_tv')], ['pt', 'Português'], ['en', 'English']].map((item) => {
        const node = button(item[1], () => app.changeLanguage(item[0]));
        if (item[0] === app.chosenLanguage) node.classList.add('selected');
        return node;
    });
    const report = el('div', 'report');
    const test = button(t('test_run'), runTest);
    const remove = button(t('remove_account'), () => showDialog(t('remove_question'), [
        { label: t('yes'), onOk: () => app.signOut() }, { label: t('no') },
    ]));
    const change = button(t('change_account'), () => app.changeAccount());
    const lists = el('span', 'detail');
    const update = button(t('update_now'), updateLists);
    const section = (title, children) => el('div', 'setting', [el('div', 'title', title.toUpperCase())].concat(children));
    const node = el('div', 'screen', [
        bar.node,
        el('div', 'columns', [section(t('language'), languages), section(t('account'), [change, remove])]),
        section(t('lists'), [update, lists]),
        section(t('test'), [test, el('span', 'detail', t('test_help')), report]),
    ]);
    const focus = createFocus(node);
    let running = false;
    let updating = false;
    let alive = true;

    function showUpdated() {
        app.library.meta('live').then((meta) => {
            if (!meta) return;
            const date = new Date(meta.updatedAt);
            lists.textContent = t('last_update') + ': ' + date.toLocaleDateString(app.language === 'pt' ? 'pt-PT' : 'en') + ' ' + clock(meta.updatedAt / 1000);
        }).catch(() => {});
    }

    /** As três listas, uma de cada vez: muitos servidores cortam pedidos ao mesmo tempo. */
    function updateLists() {
        if (updating) return;
        updating = true;
        lists.classList.add('busy');
        const progress = (bytes) => { lists.textContent = t('updating') + ' ' + megabytes(bytes); };
        lists.textContent = t('updating');
        ['live', 'movie', 'series'].reduce(
            // Uma que falhe não impede as outras.
            (before, kind) => before.then((failed) =>
                app.library.refresh(kind, progress).then(() => failed, (error) => failed || error)), Promise.resolve(null),
        ).then((failed) => { lists.textContent = failed ? errorText(failed) : t('updated'); })
            .then(() => {
                updating = false;
                lists.classList.remove('busy');
            });
    }

    function line(key) {
        const value = el('div', '', t('test_running'));
        report.appendChild(el('div', '', [el('div', 'key', key), value]));
        return (text) => { value.textContent = text; };
    }

    function header() {
        report.textContent = '';
        const version = line(t('version'));
        app.library.inWorker().then((yes) => version(app.version + ' · ' + tvInfo() + ' · Worker ' + (yes ? 'OK' : '-')));
        line(t('test_id'))(t(app.identified ? 'test_id_ok' : 'test_id_default'));
    }

    /**
     * Um canal de cada uma de várias categorias: em muitas listas o primeiro canal é um separador ou está
     * desligado. As listas já guardadas servem; sem elas, pede-se a primeira categoria ao servidor.
     */
    function channelsToTest(categories) {
        return app.library.meta('live').catch(() => null).then((meta) => {
            const known = meta ? app.categories.visible('live', meta.categories) : [];
            const load = known.length ? (id) => app.library.items('live', id) : (id) => app.client.channels(app.account, id);
            const from = known.length ? known : categories.slice(0, 1);
            const spread = [0, from.length >> 1, from.length - 1].filter((at, i, all) => from[at] && all.indexOf(at) === i);
            return spread.reduce((before, at) => before.then((found) => load(from[at].id).then((channels) => {
                const channel = channels.filter((item) => !SEPARATOR.test(item.name))[0] || channels[0];
                return channel ? found.concat(channel) : found;
            })), Promise.resolve([]));
        });
    }

    /** Experimenta os formatos de um canal, um de cada vez. A promessa diz se algum abriu. */
    function testChannel(channel, number) {
        const show = line(t('test_channel') + ' ' + number);
        const results = [];
        // Com pausa entre eles: muitas contas só deixam ter uma ligação aberta.
        return streamSources(app.account, channel.id).reduce((before, source) => before.then(() => {
            if (!alive) return undefined;
            show(results.concat(source.format + ' ' + t('test_running')).join(' · '));
            return probe(source).then((text) => {
                results.push(source.format + ' ' + text);
                show(results.join(' · '));
                return new Promise((next) => setTimeout(next, BETWEEN_PROBES));
            });
        }), Promise.resolve()).then(() => results.some((text) => text.indexOf(t('test_opened')) >= 0));
    }

    // Tudo o que vai para o ecrã aqui pode ser fotografado: nunca o servidor, o utilizador ou nomes de canais.
    function runTest() {
        if (running) return;
        running = true;
        header();
        const failure = (error) => errorText(error) + (error.detail ? ' (' + errorDetail(error) + ')' : '');
        const startedAt = Date.now();
        const showAccount = line(t('test_account'));
        app.client.login(app.account).then((info) => {
            showAccount('OK · ' + (Date.now() - startedAt) + ' ms · ' + (info.formats.join(', ') || '-'));
            const showCategories = line(t('test_categories'));
            return app.client.categories(app.account).then((categories) => {
                showCategories(String(categories.length));
                return channelsToTest(categories);
            }, (error) => {
                showCategories(failure(error));
                return [];
            });
        }, (error) => {
            showAccount(failure(error));
            return [];
        }).then((channels) => {
            if (!channels.length) return line(t('test_channel'))(t('test_none'));
            // O primeiro que abrir chega.
            return channels.reduce((before, channel, i) => before.then((opened) => opened || !alive || testChannel(channel, i + 1)), Promise.resolve(false));
        }).catch((error) => line(t('test_channel'))(failure(error))).then(() => { running = false; });
    }
    function stopTest() {
        alive = false;
        stopProbe();
    }
    header();
    showUpdated();

    return {
        node,
        shown() {
            bar.start();
            focus.set(bar.selected);
        },
        hidden: bar.stop,
        suspended() { if (running) app.openTab('settings'); },
        closed: stopTest,
        onKey(key) {
            if (key !== 'back') return focus.onKey(key);
            app.openTab('live');
            return true;
        },
    };
}
