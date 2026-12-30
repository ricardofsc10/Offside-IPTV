// O leitor de canais, por cima do AVPlay. Recebe o AVPlay de fora para poder ser testado sem TV.
import { languageCode, parseTracks, subtitleText } from './tracks.js';

// O AVPlay desiste sozinho ao fim de 20 s; isto é para quando nem isso faz.
const OPEN_TIMEOUT = 22000;
const RETRY_DELAY = 2000;
const MAX_RETRIES = 3;
const STABLE_AFTER = 60000;
// Uma recusa ao abrir pode ser só o limite de ligações da conta: o servidor demora uns segundos a dar
// por fechado o canal anterior.
const OPEN_RETRIES = [1000, 3000];
const WATCH_EVERY = 5000;
const STALLED_AFTER = 25000;
// A TV já disse que está à espera de vídeo: dá-se mais tempo a uma ligação lenta.
const FILLING_FOR = 40000;
// Só se confia num relógio que já andou várias vezes.
const CLOCK_WORKS = 3;
const SEEK_TIMEOUT = 30000;
// Parar tão perto do fim é ter acabado.
const NEAR_END = 30000;
// Um vídeo que se corta duas vezes no mesmo sítio só acabou se já ia
// adiantado; antes disso é o servidor.
const MOSTLY_SEEN = 0.7;
// Entre um formato e o seguinte, para um erro atrasado do primeiro não cair no segundo e para o servidor
// dar por fechada a ligação anterior: muitas contas só deixam ter uma.
const NEXT_FORMAT_DELAY = 300;
// Alguns servidores só mostram as faixas um pouco depois de o vídeo começar.
const TRACKS_RETRY = 1500;
// O seekTo não aceita o início exato.
const FIRST_POSITION = 1000;

/** Se vale a pena voltar a tentar abrir. Um formato impossível ou um ficheiro que não existe, não. */
const mayPass = (error) => !/TIMEOUT|NO_PICTURE|HTTP 404|NOT_?SUPPORTED/i.test(error);

/** Se a TV foi recusada ao abrir, o que pode ser da conta, em vez de o vídeo é que ter um problema. */
export const wasRefused = (error) => mayPass(error) && !/STALLED|STREAM_ENDED/.test(error);

function errorName(error) {
    if (typeof error === 'string') return error;
    // Da mensagem só o código: o resto pode trazer o endereço do canal, que tem as credenciais.
    const code = /PLAYER_ERROR_\w+/.exec((error && error.message) || '');
    if (code) return code[0];
    const name = (error && error.name) || 'ERROR';
    return error && typeof error.code === 'number' ? name + ' ' + error.code : name;
}

/**
 * Abre um endereço de cada vez no AVPlay. É a parte comum aos canais e aos filmes.
 * `languages()` dá o idioma preferido de cada tipo de faixa ({ AUDIO, TEXT }). `onTracks()` avisa que já se
 * sabe que faixas há, e `onSubtitle(texto, milissegundos)` traz cada legenda: null é uma legenda em imagem.
 */
function createOpener({ avplay, userAgent, languages = () => ({}), onTracks = () => {}, onSubtitle = () => {} }) {
    // Cada abertura tem um número: as respostas de um vídeo que já não interessa são ignoradas.
    let session = 0;
    let timer = null;
    let watcher = null;
    let held = false;
    // A TV está a encher a memória antes de mostrar a imagem.
    let filling = false;
    let filled = 0;
    let filledAt = 0;
    // Se já se viu imagem desde que abriu, e até quando é que o vídeo andou.
    let seen = false;
    let aliveAt = 0;
    // As faixas do vídeo aberto, a posição da que está em uso e a que se escolheu neste vídeo.
    let tracks = { AUDIO: [], TEXT: [] };
    let current = { AUDIO: -1, TEXT: -1 };
    let picked = {};
    // O que ainda falta dizer à TV, que só aceita escolhas com o vídeo a andar.
    let pending = {};
    let jumping = false;
    let findTracks = () => {};

    const wanted = (type) => {
        if (picked[type] !== undefined) return picked[type];
        const known = tracks[type].map((track) => track.language).indexOf(languageCode(languages()[type]) || '');
        // Com várias faixas de áudio a TV pode ficar sem som até a app escolher uma: fica a primeira.
        return known >= 0 ? known : type === 'AUDIO' ? 0 : -1;
    };

    function applyTracks() {
        if (held || jumping || (!pending.AUDIO && !pending.TEXT)) return;
        try {
            const all = avplay.getTotalTrackInfo();
            tracks = { AUDIO: parseTracks(all, 'AUDIO'), TEXT: parseTracks(all, 'TEXT') };
        } catch (e) {
            return;
        }
        ['AUDIO', 'TEXT'].forEach((type) => {
            const list = tracks[type];
            if (!pending[type] || !list.length) return;
            const at = wanted(type);
            try {
                // Desligar as legendas é só deixar de as mostrar.
                if (at >= 0 && list[at] && (type === 'TEXT' || list.length > 1)) avplay.setSelectTrack(type, list[at].index);
                current[type] = at;
                pending[type] = false;
            } catch (e) { /* fica a que a TV escolher, e tenta-se outra vez a seguir */ }
        });
        onTracks();
    }

    /**
     * Um servidor que deixa de mandar vídeo sem fechar a ligação não dá erro: a imagem fica parada.
     * Só conta se o relógio já andou ou se a TV disse que está à espera de vídeo, porque pode haver
     * canais em que ela não diz as horas.
     */
    function watch(onStall) {
        let last = null;
        let moves = 0;
        let first = true;
        let since = Date.now();
        const look = () => {
            let now = last;
            try { now = avplay.getCurrentTime(); } catch (e) { /* conta como parado */ }
            if (last !== null && now !== last) moves++;
            // Uns segundos aberto sem estar à espera de vídeo também conta: há canais sem relógio.
            if (moves || (!first && !filling)) seen = true;
            first = false;
            const works = moves >= CLOCK_WORKS;
            if (now !== last || held || (!works && !filling)) since = aliveAt = Date.now();
            since = Math.max(since, filledAt);
            last = now;
            if (Date.now() - since >= (seen && filling ? FILLING_FOR : STALLED_AFTER)) onStall(seen ? 'STALLED' : 'NO_PICTURE');
            else watcher = setTimeout(look, WATCH_EVERY);
        };
        look();
    }

    function close() {
        session++;
        held = filling = seen = jumping = false;
        tracks = { AUDIO: [], TEXT: [] };
        current = { AUDIO: -1, TEXT: -1 };
        findTracks = () => {};
        filled = filledAt = 0;
        clearTimeout(timer);
        clearTimeout(watcher);
        try { avplay.stop(); } catch (e) { /* já parado */ }
        try { avplay.close(); } catch (e) { /* já fechado */ }
    }

    return {
        close,
        get filling() { return filling; },
        /** Até quando o vídeo andou: o tempo parado antes de se dar por isso não conta. */
        get aliveAt() { return aliveAt; },
        /** Em pausa o relógio parado é normal. */
        hold(value) { held = value; },
        /** Durante um salto o AVPlay não aceita mais nada. */
        jump(value) { jumping = value; },
        /** Diz à TV o que ficou por escolher: chama-se depois de uma pausa ou de um salto. */
        findTracks: () => findTracks(),
        /** As faixas de um tipo e a posição da que está em uso, em que -1 é nenhuma. */
        tracks: (type) => ({ list: tracks[type], current: pending[type] ? wanted(type) : current[type] }),
        select(type, at) {
            picked[type] = at;
            pending[type] = true;
            findTracks();
        },
        /** Um vídeo novo: as faixas escolhidas no anterior já não contam. */
        forgetTracks() { picked = {}; },
        /** Chama `action` daqui a `delay`, a não ser que entretanto se feche ou abra outra coisa. */
        later(action, delay) {
            timer = setTimeout(action, delay);
        },
        /**
         * onOpen(null) quando começa a dar ou onOpen(nome do erro), uma só vez. Depois de abrir:
         * onLost(erro, em branco) se falhar, onEnd(em branco) se acabar, em que "em branco" é nunca ter mostrado
         * imagem, onBuffering(true ou false).
         */
        open(url, { start, onOpen, onLost, onEnd, onBuffering }) {
            close();
            const mine = session;
            let settled = false;
            let playing = false;
            pending = { AUDIO: true, TEXT: true };
            let http = '';
            const finish = (error) => {
                if (settled || mine !== session) return;
                settled = true;
                clearTimeout(timer);
                playing = !error;
                onOpen(error);
            };
            const fail = (error) => {
                if (mine !== session) return;
                if (!settled) finish(errorName(error) + http);
                else if (playing) {
                    playing = false;
                    onLost(errorName(error) + http, !seen);
                }
            };
            findTracks = () => { if (playing && mine === session) applyTracks(); };
            // A TV começa a encher ao preparar, e costuma acabar só depois do play().
            const buffering = (value) => () => {
                if (mine !== session || filling === value) return;
                filling = value;
                filled = 0;
                if (!playing) return;
                if (!value) seen = true;
                onBuffering(value);
                if (!value) findTracks();
            };
            const play = () => {
                if (settled || mine !== session) return;
                try {
                    avplay.play();
                    finish(null);
                    if (mine !== session) return;
                    if (filling) onBuffering(true);
                    watch(fail);
                    findTracks();
                    setTimeout(() => { if (mine === session) findTracks(); }, TRACKS_RETRY);
                } catch (e) {
                    finish(errorName(e));
                }
            };
            timer = setTimeout(() => finish('TIMEOUT'), OPEN_TIMEOUT);
            try {
                avplay.open(url);
                avplay.setListener({
                    onbufferingstart: buffering(true),
                    onbufferingcomplete: buffering(false),
                    oncurrentplaytime: buffering(false),
                    onbufferingprogress(percent) {
                        // Enquanto encher, por devagar que seja, não está parado.
                        if (mine === session && percent > filled) filledAt = Date.now();
                        filled = percent;
                    },
                    // Um servidor que recusa a TV só se percebe pelo número. O resto do texto pode ter o endereço.
                    onevent: (type, data) => {
                        const code = /HTTP_ERROR/.test(type) && /\b[45]\d\d\b/.exec(String(data));
                        if (code) http = ' HTTP ' + code[0];
                    },
                    onsubtitlechange(duration, text, type) {
                        if (mine !== session || !playing || current.TEXT < 0) return;
                        onSubtitle(String(type) === '1' ? null : subtitleText(text), Number(duration));
                    },
                    onstreamcompleted: () => {
                        if (mine !== session || !playing) return fail('STREAM_ENDED');
                        playing = false;
                        onEnd(!seen);
                    },
                    onerror: fail,
                });
                try { avplay.setDisplayRect(0, 0, 1920, 1080); } catch (e) { /* já ocupa o ecrã todo */ }
                try { avplay.setDisplayMethod('PLAYER_DISPLAY_MODE_LETTER_BOX'); } catch (e) { /* opcional */ }
                try { avplay.setStreamingProperty('USER_AGENT', userAgent); } catch (e) { /* opcional */ }
                avplay.prepareAsync(() => {
                    if (settled || mine !== session) return;
                    if (!start) return play();
                    // Se não conseguir saltar para onde ficou, começa do início em vez de falhar.
                    try {
                        avplay.seekTo(Math.max(FIRST_POSITION, start), play, play);
                    } catch (e) {
                        play();
                    }
                }, fail);
            } catch (e) {
                finish(errorName(e));
            }
        },
    };
}

/**
 * Canais em direto. onState recebe { state: 'opening' | 'playing' | 'buffering' | 'reconnecting' |
 * 'error' }. Em 'playing' vem o formato que abriu; em 'error', o que cada formato respondeu.
 */
export function createPlayer({ onState, ...options }) {
    const opener = createOpener(options);

    /**
     * Percorre os formatos até um abrir. `run` guarda o que se sabe deste canal: se já esteve a dar
     * volta a ligar várias vezes; se nunca abriu, só insiste uns segundos.
     */
    function connect(sources, run, before = []) {
        const failures = [];
        const giveUp = (latest) => {
            const list = before.concat(latest);
            if (run.played && run.retries > 0) {
                run.retries--;
                opener.close();
                onState({ state: 'reconnecting' });
                opener.later(() => connect(sources, run), RETRY_DELAY);
                return;
            }
            // Esperar outra vez por um formato que não respondeu era mais de um minuto em "A abrir": nesse
            // caso só se repetem os que foram recusados.
            const refused = sources.filter((s) => list.some((f) => f.format === s.format && mayPass(f.error)));
            if (!run.played && run.openings < OPEN_RETRIES.length && refused.length) {
                const slow = list.filter((f) => /TIMEOUT|NO_PICTURE/.test(f.error));
                opener.close();
                opener.later(() => connect(slow.length ? refused : sources, run, slow), OPEN_RETRIES[run.openings]);
                run.openings++;
                return;
            }
            opener.close();
            onState({ state: 'error', failures: list });
        };
        const attempt = (i) => {
            const source = sources[i];
            const playedBefore = run.played;
            let openedAt = 0;
            const next = (error) => {
                failures.push({ format: source.format, error });
                if (i + 1 >= sources.length) return giveUp(failures);
                opener.close();
                return opener.later(() => attempt(i + 1), NEXT_FORMAT_DELAY);
            };
            const lost = (error, blank) => {
                // Abriu mas nunca mostrou nada: conta como não ter aberto.
                if (blank) {
                    run.played = playedBefore;
                    onState({ state: 'opening' });
                    return next(error);
                }
                if (opener.aliveAt - openedAt >= STABLE_AFTER) run.retries = MAX_RETRIES;
                // O formato que deu passa a ser o primeiro a tentar.
                sources = [source].concat(sources.filter((other) => other !== source));
                return giveUp([{ format: source.format, error }]);
            };
            opener.open(source.url, {
                onOpen(error) {
                    if (!error) {
                        openedAt = Date.now();
                        run.played = true;
                        onState({ state: 'playing', format: source.format });
                        return;
                    }
                    next(error);
                },
                onLost: lost,
                // Um canal em direto não acaba: se acabou, o servidor fechou a ligação.
                onEnd: (blank) => lost('STREAM_ENDED', blank),
                onBuffering: (value) => onState({ state: value ? 'buffering' : 'playing' }),
            });
        };
        attempt(0);
    }

    return {
        open(sources) {
            opener.forgetTracks();
            onState({ state: 'opening' });
            connect(sources, { played: false, retries: MAX_RETRIES, openings: 0 });
        },
        stop: opener.close,
        tracks: opener.tracks,
        select: opener.select,
    };
}

/**
 * Filmes e episódios. onState recebe { state: 'opening' | 'playing' | 'paused' | 'buffering' |
 * 'ended' | 'error' }. As posições são em milissegundos.
 */
export function createVodPlayer({ onState, ...options }) {
    const { avplay } = options;
    const opener = createOpener(options);
    let state = 'closed';
    let paused = false;
    // O AVPlay não aceita mais nada enquanto salta: o que se pedir entretanto espera pelo fim do salto.
    let jump = 0;
    let target = null;
    let nextTarget = null;
    let nextPaused = null;
    // Onde o vídeo se cortou da última vez, para perceber que afinal é ali que ele acaba.
    let cut = null;
    // A última posição conhecida: ao acabar, a TV pode já responder 0.
    let lastAt = 0;
    const settle = () => {
        jump++;
        target = nextTarget = nextPaused = null;
    };
    const change = (next, error) => {
        state = next;
        onState({ state, error });
    };
    const started = () => state === 'playing' || state === 'paused' || state === 'buffering';
    const ask = (method) => {
        try {
            return started() ? avplay[method]() || 0 : 0;
        } catch (e) {
            return 0;
        }
    };
    const position = () => {
        if (nextTarget !== null) return nextTarget;
        if (target !== null) return target;
        const at = ask('getCurrentTime');
        if (at > 0) lastAt = at;
        return at;
    };
    const player = {
        open(url, start) {
            paused = false;
            lastAt = 0;
            settle();
            opener.forgetTracks();
            change('opening');
            const fail = (error) => {
                opener.close();
                change('error', error);
            };
            const nearEnd = () => ask('getDuration') > 0 && ask('getDuration') - position() < NEAR_END;
            const attempt = (tries) => opener.open(url, {
                start,
                onOpen(error) {
                    if (!error) return change('playing');
                    if (tries >= OPEN_RETRIES.length || !mayPass(error)) return fail(error);
                    opener.close();
                    return opener.later(() => attempt(tries + 1), OPEN_RETRIES[tries]);
                },
                onLost: (error) => (/^STALLED/.test(error) && target === null && nearEnd() ? change('ended') : fail(error)),
                // Longe do fim, foi o servidor que fechou a ligação e não o filme que acabou.
                onEnd(blank) {
                    const at = position() || lastAt;
                    // Se nunca saiu do zero, não acabou: nunca chegou a dar.
                    const near = at > 0 && at >= ask('getDuration') * 0.9;
                    // A duração que o servidor diz pode estar errada: se acabar outra vez ali, é o fim.
                    const again = cut && cut.url === url && Math.abs(cut.at - at) < NEAR_END
                        && at > ask('getDuration') * MOSTLY_SEEN;
                    // Sem imagem, só acabou se já se retomou perto do fim.
                    if (again || (near && !(blank && !ask('getDuration')))) return change('ended');
                    if (!blank && at) cut = { url, at };
                    return fail('STREAM_ENDED');
                },
                onBuffering: (value) => change(paused ? 'paused' : value ? 'buffering' : 'playing'),
            });
            attempt(0);
        },
        setPaused(value) {
            if (!started() || value === player.paused) return;
            if (target !== null) {
                nextPaused = value;
                return;
            }
            try {
                if (value) avplay.pause();
                else avplay.play();
            } catch (e) {
                return;
            }
            paused = value;
            opener.hold(paused);
            if (!paused) opener.findTracks();
            change(paused ? 'paused' : opener.filling ? 'buffering' : 'playing');
        },
        get paused() { return nextPaused === null ? paused : nextPaused; },
        seek(to) {
            if (!started()) return;
            to = Math.max(FIRST_POSITION, to);
            if (target !== null) {
                nextTarget = to;
                return;
            }
            settle();
            const mine = jump;
            target = lastAt = to;
            opener.jump(true);
            const done = () => {
                if (mine !== jump) return;
                const then = nextTarget;
                const pause = nextPaused;
                settle();
                opener.jump(false);
                opener.findTracks();
                if (pause !== null) player.setPaused(pause);
                if (then !== null) player.seek(then);
            };
            setTimeout(done, SEEK_TIMEOUT); // Se a TV nunca responder ao salto.
            try { avplay.seekTo(target, done, done); } catch (e) { done(); }
        },
        position,
        duration: () => ask('getDuration'),
        tracks: opener.tracks,
        select: opener.select,
        stop() {
            state = 'closed';
            settle();
            opener.close();
        },
    };
    return player;
}
