import { keepScreenOn, USER_AGENT } from '../device.js';
import { button, createFocus, el } from '../dom.js';
import { position as format } from '../format.js';
import { createVodPlayer } from '../player.js';
import { t } from '../strings.js';
import { mediaUrl } from '../xtream.js';
import { createSubtitles, hasChoices, openTracks } from './tracks.js';

const BANNER_MS = 5000;
const SAVE_EVERY = 10000;
// Vários toques seguidos somam-se e a TV só salta uma vez, quando eles param.
const SEEK_DELAY = 500;
const STEP = 10000;

/**
 * Leitor de filmes e episódios. `start` é onde retomar, em milissegundos. Nas séries, `previous` e `next`
 * abrem os episódios do lado; sem eles o botão fica apagado. `delay` é quanto esperar antes de abrir.
 */
export function vodScreen(app, { kind, item, series, title, subtitle, start, previous, next, delay }) {
    const status = el('div', 'status');
    const done = el('div', 'done');
    const bar = el('div', 'progress', done);
    const times = el('div', 'times');
    const hint = el('div', 'detail', t('vod_hint'));

    // Os botões e o sítio onde o foco começa são os que a Samsung pede (Media Player, no guia de design dela).
    const enable = (node, on) => {
        node.classList.toggle('disabled', !on);
        if (on) node.setAttribute('data-focus', '');
        else node.removeAttribute('data-focus');
        return node;
    };
    const episode = (label, open) => enable(button(t(label), () => change(open)), open);
    const rewind = button('−10 s', () => skip(-STEP));
    const play = button(t('pause'), toggle);
    const forward = button('+10 s', () => skip(STEP));
    // Fica apagado enquanto não se souber que há por onde escolher.
    const tracks = enable(button(t('tracks'), chooseTracks), false);
    const basic = [rewind, play, forward];
    const controls = el('div', 'controls', (kind === 'series'
        ? [episode('previous_episode', previous)].concat(basic, episode('next_episode', next)) : basic).concat(tracks));
    bar.onOk = toggle;

    const banner = el('div', 'banner', [
        el('div', 'channel ellipsis', title), el('div', 'status ellipsis', subtitle || ''),
        bar, times, controls, status, hint,
    ]);
    const subtitles = createSubtitles();
    const node = el('div', 'screen player', el('div', 'overlay', [subtitles.node, banner]));
    const focus = createFocus(controls);
    focus.set(bar);
    let state = 'opening';
    let at = start || 0;
    let duration = 0;
    let target = null;
    let bannerTimer = null;
    let seekTimer = null;
    let openTimer = null;
    let ticker = null;
    let savedAt = 0;
    let closeTracks = () => {};

    const player = createVodPlayer({
        avplay: window.webapis && window.webapis.avplay,
        userAgent: USER_AGENT,
        languages: () => app.tracks,
        onTracks: () => { if (hasChoices(player)) enable(tracks, true); },
        onSubtitle: subtitles.show,
        onState(now) {
            const wasOpening = state === 'opening';
            state = now.state;
            // Em pausa a proteção de ecrã tem de poder entrar (regra da Samsung).
            keepScreenOn(state !== 'paused' && state !== 'error');
            if (state === 'ended') {
                app.progress.save(kind, item, duration, duration, series);
                app.back();
                return;
            }
            const unsupported = /NOT_?SUPPORTED/i.test(now.error || '');
            const texts = {
                opening: t('opening'), buffering: t('loading'), paused: t('paused'),
                error: t(unsupported ? 'vod_unsupported' : 'vod_unavailable'),
            };
            status.textContent = texts[state] || '';
            status.classList.toggle('busy', state === 'opening' || state === 'buffering');
            hint.textContent = state === 'error' ? now.error + ' · ' + t('vod_retry') : t('vod_hint');
            banner.classList.toggle('error', state === 'error');
            controls.classList.toggle('hidden', state === 'error');
            subtitles.hold(state === 'paused');
            if (state === 'opening' || state === 'error') {
                closeTracks();
                subtitles.clear();
            }
            tick();
            showBanner();
            if (state === 'error' && !unsupported) app.explain(wasOpening ? [now.error] : [], (text) => { if (state === 'error') status.textContent = text; });
        },
    });

    function save() {
        savedAt = Date.now();
        app.progress.save(kind, item, at, duration, series);
    }

    function tick() {
        duration = player.duration() || duration;
        const real = player.position();
        if (real > 0) at = real;
        const shown = target === null ? at : target;
        times.textContent = format(shown) + ' / ' + (duration ? format(duration) : '-');
        done.style.width = (duration ? Math.min(100, 100 * shown / duration) : 0) + '%';
        play.textContent = t(player.paused ? 'resume_at' : 'pause');
        if (state === 'playing' && Date.now() - savedAt > SAVE_EVERY) save();
    }

    /** A barra só se esconde sozinha com o vídeo a andar. Ao aparecer, o foco começa no progresso. */
    function showBanner() {
        clearTimeout(bannerTimer);
        if (banner.classList.contains('hidden')) focus.set(bar);
        banner.classList.remove('hidden');
        if (state === 'playing') bannerTimer = setTimeout(() => banner.classList.add('hidden'), BANNER_MS);
    }

    function skip(by) {
        if (!duration || state === 'error') return;
        // Saltar para o fim exato acaba logo o vídeo; fica a uns segundos dele.
        target = Math.max(0, Math.min(duration - 5000, (target === null ? at : target) + by));
        subtitles.clear();
        clearTimeout(seekTimer);
        seekTimer = setTimeout(() => {
            player.seek(target);
            at = target;
            target = null;
        }, SEEK_DELAY);
        tick();
    }

    function pause(value) {
        player.setPaused(value);
        tick();
    }

    function toggle() { pause(!player.paused); }

    function chooseTracks() {
        if (!hasChoices(player)) return;
        closeTracks = openTracks(app, player, (type, language) => {
            subtitles.clear();
            app.saveTrack(type, language);
        });
    }

    function change(open) {
        app.back();
        open();
    }

    function open() {
        savedAt = Date.now();
        player.open(mediaUrl(app.account, kind, item), at);
    }

    return {
        node,
        shown() {
            document.body.classList.add('playing');
            keepScreenOn(true);
            status.textContent = t('opening');
            status.classList.add('busy');
            ticker = setInterval(tick, 500);
            if (delay) openTimer = setTimeout(open, delay);
            else open();
        },
        hidden() {
            clearInterval(ticker);
            clearTimeout(bannerTimer);
            clearTimeout(seekTimer);
            clearTimeout(openTimer);
            closeTracks();
            subtitles.clear();
            if (state !== 'ended') {
                tick();
                if (target !== null) at = target;
                save();
            }
            player.stop();
            keepScreenOn(false);
            document.body.classList.remove('playing');
        },
        reload() { if (state === 'error') open(); },
        /** A Samsung pede que ir para segundo plano a meio de um vídeo faça o mesmo que Voltar. */
        suspended() { app.back(); },
        onKey(key) {
            if (key === 'back' || key === 'stop') app.back();
            else if (key === 'previous' && previous) change(previous);
            else if (key === 'next' && next) change(next);
            else if (state === 'error') {
                if (['ok', 'play', 'playPause'].indexOf(key) >= 0) open();
            } else {
                const appeared = banner.classList.contains('hidden');
                showBanner();
                control(key, appeared);
            }
            return true;
        },
    };

    /** `appeared`: os botões não estavam à vista, e esta tecla fê-los aparecer. */
    function control(key, appeared) {
        const on = (button_, action) => () => {
            focus.set(button_);
            action();
        };
        const actions = {
            ok: () => (appeared ? focus.set(play) : focus.current.onOk()),
            up: () => focus.set(appeared ? play : bar),
            down: () => focus.set(play),
            left: () => (focus.current === bar ? skip(-STEP) : focus.move('left')),
            right: () => (focus.current === bar ? skip(STEP) : focus.move('right')),
            playPause: on(play, toggle),
            play: on(play, () => pause(false)),
            pause: on(play, () => pause(true)),
            rewind: on(rewind, () => skip(-STEP)),
            forward: on(forward, () => skip(STEP)),
        };
        if (actions[key]) actions[key]();
    }
}
