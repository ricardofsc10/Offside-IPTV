import { showMenu } from '../dialog.js';
import { el } from '../dom.js';
import { t } from '../strings.js';
import { trackNames } from '../tracks.js';

const DEFAULT_DURATION = 4000;
const LONGEST = 15000;

/** O sítio onde as legendas aparecem. A TV só as entrega: quem as desenha é a app. */
export function createSubtitles() {
    const node = el('div', 'subtitles hidden');
    let timer = null;
    let held = false;
    let duration = 0;
    let warned = false;
    const hide = () => {
        clearTimeout(timer);
        node.classList.add('hidden');
    };
    const wait = () => {
        clearTimeout(timer);
        if (!held) timer = setTimeout(hide, duration);
    };
    return {
        node,
        show(text, milliseconds) {
            // As legendas em imagem (dos Blu-ray e da TV) não chegam como texto: diz-se uma vez.
            if (text === null && warned) return;
            if (text === null) warned = true;
            hide();
            if (text === '') return;
            node.textContent = '';
            node.appendChild(el('span', '', text === null ? t('subtitles_image') : text));
            node.classList.remove('hidden');
            duration = milliseconds > 0 ? Math.min(LONGEST, milliseconds) : DEFAULT_DURATION;
            wait();
        },
        /** Em pausa, a legenda fica à vista. */
        hold(value) {
            if (held === value) return;
            held = value;
            if (!node.classList.contains('hidden')) wait();
        },
        clear() {
            warned = false;
            hide();
        },
    };
}

/** Se há alguma coisa para escolher neste vídeo. */
export const hasChoices = (player) => player.tracks('AUDIO').list.length > 1 || player.tracks('TEXT').list.length > 0;

/**
 * O menu do áudio e das legendas. `onSelect(tipo, idioma)` serve para o vídeo seguinte abrir igual; o
 * idioma é null ao desligar as legendas e undefined se a TV não souber qual é. Devolve quem o fecha.
 */
export function openTracks(app, player, onSelect) {
    const entries = [];
    const add = (type, label, unnamed) => {
        const { list, current } = player.tracks(type);
        const names = trackNames(list, app.language, unnamed);
        const entry = (at, name, language) => entries.push({
            name: label + ' · ' + name,
            aside: at === current ? t('in_use') : '',
            onOk() {
                player.select(type, at);
                onSelect(type, language);
            },
        });
        if (type === 'TEXT' && list.length) entry(-1, t('subtitles_off'), null);
        list.forEach((track, i) => entry(i, names[i], track.language || undefined));
    };
    add('AUDIO', t('audio'), t('track'));
    add('TEXT', t('subtitles'), t('track'));
    return showMenu(t('tracks'), entries, Math.max(0, entries.map((entry) => Boolean(entry.aside)).indexOf(true)));
}
