import { keepScreenOn, USER_AGENT } from '../device.js';
import { el } from '../dom.js';
import { clock } from '../format.js';
import { createPlayer } from '../player.js';
import { t } from '../strings.js';
import { streamSources } from '../xtream.js';
import { createSubtitles, hasChoices, openTracks } from './tracks.js';

const BANNER_MS = 5000;
// A saltar vários canais seguidos, só abre aquele em que se parou.
const ZAP_DELAY = 350;

export const describe = (failures) => failures.map((f) => f.format + ': ' + f.error).join(' · ');

export function playerScreen(app, channels, start) {
    const name = el('div', 'channel ellipsis');
    const status = el('div', 'status');
    const detail = el('div', 'detail');
    const guide = el('div', 'guide');
    const banner = el('div', 'banner', [name, guide, status, detail]);
    const subtitles = createSubtitles();
    const node = el('div', 'screen player', el('div', 'overlay', [subtitles.node, banner]));
    let index = start;
    let state = 'opening';
    let bannerTimer = null;
    let zapTimer = null;
    let closeTracks = () => {};

    const player = createPlayer({
        avplay: window.webapis && window.webapis.avplay,
        userAgent: USER_AGENT,
        // As legendas de um filme não se ligam sozinhas num canal.
        languages: () => ({ AUDIO: app.tracks.AUDIO }),
        onTracks: showHint,
        onSubtitle: subtitles.show,
        onState(next) {
            state = next.state;
            keepScreenOn(state !== 'error');
            if (next.format) app.preferredFormat = next.format;
            const texts = {
                opening: t('opening'), buffering: t('loading'), reconnecting: t('reconnecting'), error: t('live_unavailable'),
            };
            status.textContent = texts[state] || '';
            status.classList.toggle('busy', state !== 'playing' && state !== 'error');
            if (state === 'error') detail.textContent = describe(next.failures) + ' · ' + t('live_help');
            else showHint();
            if (state !== 'playing') subtitles.clear();
            banner.classList.toggle('error', state === 'error');
            showBanner();
            if (state === 'error') app.explain(next.failures.map((f) => f.error), (text) => { if (state === 'error') status.textContent = text; });
        },
    });

    function showHint() {
        if (state !== 'error') detail.textContent = state === 'playing' && hasChoices(player) ? t('tracks_hint') : '';
    }

    /** O programa de agora e o seguinte. Sem guia, a barra fica só com o nome do canal. */
    function showGuide(channel) {
        guide.textContent = '';
        app.guide(channel.id).then((programmes) => {
            if (channel !== channels[index]) return;
            const now = Date.now() / 1000;
            const left = programmes.filter((p) => p.stop > now);
            guide.textContent = '';
            left.slice(0, 2).forEach((p) => {
                const live = p.start <= now;
                guide.appendChild(el('div', live ? 'ellipsis' : 'ellipsis muted', [
                    el('b', '', t(live ? 'now' : 'next')), clock(p.start) + ' – ' + clock(p.stop) + '  ' + p.title,
                ]));
            });
        }).catch(() => {});
    }

    /** A barra só se esconde sozinha com o canal a dar: um erro fica à vista. */
    function showBanner() {
        clearTimeout(bannerTimer);
        banner.classList.remove('hidden');
        if (state === 'playing') bannerTimer = setTimeout(() => banner.classList.add('hidden'), BANNER_MS);
    }

    function openCurrent() {
        player.open(streamSources(app.account, channels[index].id, app.preferredFormat));
        showGuide(channels[index]);
    }

    function tune(delay) {
        const channel = channels[index];
        closeTracks();
        subtitles.clear();
        name.textContent = (channel.number === null ? '' : channel.number + '  ') + channel.name;
        state = 'opening';
        status.textContent = t('opening');
        status.classList.add('busy');
        detail.textContent = '';
        guide.textContent = '';
        banner.classList.remove('error');
        showBanner();
        clearTimeout(zapTimer);
        zapTimer = setTimeout(openCurrent, delay);
    }

    function zap(by) {
        index = (index + by + channels.length) % channels.length;
        player.stop();
        tune(ZAP_DELAY);
    }

    return {
        node,
        get index() { return index; },
        shown() {
            document.body.classList.add('playing');
            keepScreenOn(true);
            tune(0);
        },
        hidden() {
            clearTimeout(bannerTimer);
            clearTimeout(zapTimer);
            closeTracks();
            subtitles.clear();
            player.stop();
            keepScreenOn(false);
            document.body.classList.remove('playing');
        },
        reload() { if (state === 'error' || state === 'reconnecting') tune(0); },
        /** A Samsung pede que ir para segundo plano a meio de um vídeo faça o mesmo que Voltar. */
        suspended() { app.back(); },
        onKey(key) {
            if (key === 'back' || key === 'stop') app.back();
            else if (key === 'down' || key === 'channelUp') zap(1);
            else if (key === 'up' || key === 'channelDown') zap(-1);
            else if (key === 'right' && state === 'playing' && hasChoices(player)) {
                closeTracks = openTracks(app, player, (type, language) => {
                    subtitles.clear();
                    if (type === 'AUDIO') app.saveTrack(type, language);
                });
            } else if (key === 'ok') {
                if (state === 'error') tune(0);
                else if (state === 'playing' && !banner.classList.contains('hidden')) banner.classList.add('hidden');
                else {
                    showGuide(channels[index]);
                    showBanner();
                }
            }
            return true;
        },
    };
}
