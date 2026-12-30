// Fala com a API Xtream, com os mesmos casos estranhos de windows/src/Offside.Core/Xtream: campos que
// vêm como número ou texto, servidores sem http:// e erros de autenticação.
// Os URLs têm as credenciais, por isso nunca vão para registos nem para mensagens de erro.

const API_FILES = ['player_api.php', 'get.php', 'xmltv.php'];
const NON_LIVE = ['movie', 'series', 'radio_streams'];
// Quase todos os servidores enviam a extensão. Sem ela, MP4 é a mais comum.
const DEFAULT_EXTENSION = 'mp4';

const LISTS = {
    live: ['get_live_categories', 'get_live_streams'],
    movie: ['get_vod_categories', 'get_vod_streams'],
    series: ['get_series_categories', 'get_series'],
};

/** kind: network, timeout, credentials, refused, inactive, server, malformed, storage. */
export class XtreamError extends Error {
    constructor(kind, detail) {
        super(kind);
        this.kind = kind;
        this.detail = detail === undefined ? '' : String(detail);
    }
}

function parseUrl(input) {
    const trimmed = String(input || '').trim();
    if (!trimmed || /\s/.test(trimmed)) return null;
    try {
        const url = new URL(trimmed.indexOf('://') >= 0 ? trimmed : 'http://' + trimmed);
        return (url.protocol === 'http:' || url.protocol === 'https:') && url.hostname ? url : null;
    } catch (e) {
        return null;
    }
}

function decode(text) {
    try {
        return decodeURIComponent(text);
    } catch (e) {
        return text;
    }
}

/** O endereço do servidor sem parâmetros, ficheiros da API nem barra final, ou null se não for válido. */
export function normalizeServer(input) {
    const url = parseUrl(input);
    if (!url) return null;
    const path = url.pathname.split('/').filter((s) => s && API_FILES.indexOf(decode(s)) < 0);
    const user = url.username ? url.username + (url.password ? ':' + url.password : '') + '@' : '';
    return [url.protocol + '//' + user + url.host].concat(path).join('/');
}

/** O utilizador e a palavra-passe de um link M3U (get.php), ou null se o endereço não os tiver. */
export function credentialsIn(input) {
    const url = parseUrl(input);
    if (!url) return null;
    const username = (url.searchParams.get('username') || '').trim();
    const password = url.searchParams.get('password') || '';
    return username && password ? { username, password } : null;
}

// Alguns servidores enviam os nomes prontos para HTML. A app escreve-os sempre como texto simples.
const ENTITIES = { amp: '&', quot: '"', apos: "'", lt: '<', gt: '>', '#39': "'", '#039': "'" };

/** Qualquer valor simples como texto limpo. Nulo, listas, objetos e "null" dão null. */
export function text(value) {
    if (value === true) return '1';
    if (value === false) return '0';
    if (typeof value !== 'string' && typeof value !== 'number') return null;
    const trimmed = String(value).trim();
    if (!trimmed || trimmed.toLowerCase() === 'null') return null;
    return trimmed.indexOf('&') < 0 ? trimmed : trimmed.replace(/&(amp|quot|apos|lt|gt|#0?39);/g, (_, name) => ENTITIES[name]);
}

/** Um número inteiro, ou null. */
export function int(value) {
    const t = text(value);
    return t !== null && /^-?\d+(\.0+)?$/.test(t) ? parseInt(t, 10) : null;
}

function isObject(value) {
    return value !== null && typeof value === 'object' && !Array.isArray(value);
}

function parseJson(body) {
    const clean = String(body).replace(/^\uFEFF/, '');
    try {
        return JSON.parse(clean);
    } catch (e) {
        try {
            // Alguns servidores deixam uma vírgula a mais no fim das listas.
            return JSON.parse(clean.replace(/,(\s*[\]}])/g, '$1'));
        } catch (e2) {
            // O erro original pode citar conteúdo, por isso é descartado.
            throw new XtreamError('malformed');
        }
    }
}

/** O PHP envia uma lista com falhas na numeração como objeto: {"0": {…}, "2": {…}}. Se não for lista, null. */
function asList(value) {
    if (Array.isArray(value)) return value;
    if (!isObject(value)) return null;
    const keys = Object.keys(value);
    return keys.length && keys.every((key) => /^\d+$/.test(key) && isObject(value[key])) ? keys.map((key) => value[key]) : null;
}

function parseArray(body) {
    const root = parseJson(body);
    // Uma conta expirada ou com a palavra-passe mudada recebe os dados da conta em vez da lista.
    if (isObject(root) && isObject(root.user_info)) parseAccount(body);
    const list = isObject(root) && root.user_info ? null : asList(root);
    if (!list) throw new XtreamError('malformed');
    return list.filter(isObject);
}

export function parseAccount(body) {
    const root = parseJson(body);
    const user = isObject(root) ? root.user_info : null;
    if (!isObject(user)) throw new XtreamError('malformed');
    if (text(user.auth) !== '1') throw new XtreamError('credentials');
    const status = text(user.status);
    if (status && status.toLowerCase() !== 'active') throw new XtreamError('inactive', status);
    const formats = Array.isArray(user.allowed_output_formats) ? user.allowed_output_formats : [];
    const max = int(user.max_connections);
    return {
        formats: formats.map(text).filter(Boolean).map((f) => f.toLowerCase()),
        // Já não deixa abrir mais nada.
        full: max > 0 && int(user.active_cons) >= max,
    };
}

export function parseCategories(body) {
    return parseArray(body)
        .map((item) => ({ id: text(item.category_id), name: text(item.category_name) }))
        .filter((c) => c.id !== null && c.name !== null);
}

export function parseChannels(body) {
    const channels = [];
    parseArray(body).forEach((item) => {
        const type = text(item.stream_type);
        if (type && NON_LIVE.indexOf(type.toLowerCase()) >= 0) return;
        const id = int(item.stream_id);
        const name = text(item.name);
        if (id === null || name === null) return;
        channels.push({ id, name, number: int(item.num), category: text(item.category_id) });
    });
    return channels;
}

const extension = (item) => (text(item.container_extension) || DEFAULT_EXTENSION).toLowerCase();

export function parseMovies(body) {
    return parseArray(body).map((item) => ({
        id: int(item.stream_id),
        name: text(item.name),
        poster: text(item.stream_icon),
        extension: extension(item),
        category: text(item.category_id),
    })).filter((m) => m.id !== null && m.name !== null);
}

export function parseSeries(body) {
    return parseArray(body).map((item) => ({
        id: int(item.series_id),
        name: text(item.name),
        poster: text(item.cover),
        plot: text(item.plot),
        category: text(item.category_id),
    })).filter((s) => s.id !== null && s.name !== null);
}

export const parseItems = { live: parseChannels, movie: parseMovies, series: parseSeries };

/** Segundos, de duration_secs ou de um texto HH:MM:SS ou MM:SS. */
function duration(info) {
    const seconds = int(info.duration_secs);
    if (seconds > 0) return seconds;
    const parts = (text(info.duration) || '').split(':').map((part) => int(part));
    if (parts.length < 2 || parts.length > 3 || parts.indexOf(null) >= 0) return null;
    return parts.reduce((total, part) => total * 60 + part, 0) || null;
}

function details(info) {
    const source = isObject(info) ? info : {};
    const date = text(source.releasedate) || text(source.releaseDate) || text(source.release_date);
    const year = /\d{4}/.exec(date || '');
    return {
        plot: text(source.plot) || text(source.description),
        genre: text(source.genre),
        year: year ? year[0] : null,
        duration: duration(source),
        poster: text(source.movie_image) || text(source.cover_big) || text(source.cover),
    };
}

/** Um servidor sem dados envia info como lista vazia, e aí os campos vêm todos a null. */
export function parseMovieInfo(body) {
    const root = parseJson(body);
    if (!isObject(root)) throw new XtreamError('malformed');
    return details(root.info);
}

/** Os episódios vêm num objeto com uma lista por temporada ou numa lista de listas. */
export function parseSeriesInfo(body) {
    const root = parseJson(body);
    if (!isObject(root)) throw new XtreamError('malformed');
    // Uma conta expirada pode responder com os dados dela em vez dos episódios.
    if (isObject(root.user_info)) parseAccount(body);
    const groups = root.episodes;
    const seen = {};
    const episodes = [];
    const add = (item, season) => {
        if (!isObject(item)) return;
        const id = int(item.id);
        if (id === null || seen[id]) return;
        seen[id] = true;
        const own = int(item.season);
        episodes.push({
            id,
            season: own !== null ? own : int(season) || 0,
            number: int(item.episode_num),
            title: text(item.title),
            extension: extension(item),
            duration: isObject(item.info) ? duration(item.info) : null,
        });
    };
    if (groups !== null && typeof groups === 'object') {
        Object.keys(groups).forEach((key) => {
            const season = Array.isArray(groups) ? null : key;
            const list = isObject(groups[key]) && groups[key].id !== undefined ? [groups[key]] : asList(groups[key]);
            (list || []).forEach((item) => add(item, season));
        });
    }
    const order = (e) => (e.number === null ? Infinity : e.number);
    episodes.sort((a, b) => a.season - b.season || (order(a) === order(b) ? 0 : order(a) - order(b)));
    return { info: details(root.info), episodes };
}

/** Se os bytes parecem texto Latin-1: sem caracteres de controlo e quase só letras e espaços. */
function readable(bytes) {
    return /^[\x20-\x7e\xa0-\xff]+$/.test(bytes) && bytes.replace(/[^a-z ]/gi, '').length > bytes.length * 0.7;
}

function fromBase64(value) {
    const raw = text(value);
    if (raw === null || / /.test(raw)) return raw; // Com espaços é texto simples.
    let bytes = null;
    try {
        bytes = atob(raw);
        return text(decodeURIComponent(bytes.split('').map((c) => '%' + ('0' + c.charCodeAt(0).toString(16)).slice(-2)).join('')));
    } catch (e) {
        // Se o texto é base64 mas não UTF-8, é Latin-1. Os outros casos já vêm como texto simples.
        return bytes !== null && (/=$/.test(raw) || readable(bytes)) ? text(bytes) : raw;
    }
}

/** O programa de agora e os seguintes, por ordem. As horas vêm em segundos. */
export function parseShortEpg(body) {
    const root = parseJson(body);
    const listings = (isObject(root) && asList(root.epg_listings)) || [];
    return listings.filter(isObject).map((item) => ({
        title: fromBase64(item.title),
        start: int(item.start_timestamp),
        stop: int(item.stop_timestamp),
    })).filter((p) => p.title && p.start && p.stop > p.start).sort((a, b) => a.start - b.start);
}

function apiUrl(account, action, extra) {
    const params = [['username', account.username], ['password', account.password]];
    if (action) params.push(['action', action]);
    const query = params.concat(extra || []).map((p) => p[0] + '=' + encodeURIComponent(p[1])).join('&');
    return account.server + '/player_api.php?' + query;
}

/** kind é movie ou series, como no endereço. Num episódio, o id é o do episódio. */
export function mediaUrl(account, kind, item) {
    return [account.server, kind, encodeURIComponent(account.username), encodeURIComponent(account.password),
        item.id + '.' + encodeURIComponent(item.extension)].join('/');
}

/**
 * Os endereços de um canal, por ordem de preferência. O MPEG-TS vai primeiro: numa TV de 2019 abriu mais
 * depressa do que o HLS em três medições seguidas. A Samsung só documenta o HLS no AVPlay, por isso ele
 * fica como alternativa. `preferred` é o que já abriu nesta conta.
 */
export function streamSources(account, id, preferred) {
    const formats = account.formats || [];
    const hls = { format: 'HLS', extension: 'm3u8' };
    const ts = { format: 'MPEG-TS', extension: 'ts' };
    let order = [ts, hls];
    if (formats.length && formats.indexOf('ts') < 0) order = [hls, ts];
    if (preferred === ts.format) order = [ts, hls];
    if (preferred === hls.format) order = [hls, ts];
    return order.map((f) => ({
        format: f.format,
        url: [account.server, 'live', encodeURIComponent(account.username),
            encodeURIComponent(account.password), id + '.' + f.extension].join('/'),
    }));
}

/** `get(url, options)` devolve uma promessa com { status, body } e falha com XtreamError network ou timeout. */
export function createClient(get) {
    function fetchBody(url, options) {
        return get(url, options).then((response) => {
            const status = response.status;
            if (status >= 200 && status < 300) return response.body;
            if (status === 401) throw new XtreamError('credentials', 'HTTP 401');
            // Um 403 tanto pode ser a conta como o servidor a recusar este aparelho.
            if (status === 403) throw new XtreamError('refused', 'HTTP 403');
            throw new XtreamError('server', 'HTTP ' + status);
        });
    }
    return {
        login: (account) => fetchBody(apiUrl(account)).then(parseAccount),
        categories: (account) => fetchBody(apiUrl(account, 'get_live_categories')).then(parseCategories),
        // Nem todos os servidores respeitam o category_id, por isso a lista é sempre filtrada aqui.
        channels: (account, category) =>
            fetchBody(apiUrl(account, 'get_live_streams', [['category_id', category]]))
                .then(parseChannels)
                .then((all) => all.filter((c) => c.category === category)),
        /** As categorias em texto e a lista em bytes: a lista pode ter dezenas de MB e lê-se noutra thread. */
        list: (account, kind, onProgress) =>
            fetchBody(apiUrl(account, LISTS[kind][0])).then((categories) =>
                fetchBody(apiUrl(account, LISTS[kind][1]), { binary: true, onProgress })
                    .then((items) => ({ categories, items }))),
        movieInfo: (account, id) => fetchBody(apiUrl(account, 'get_vod_info', [['vod_id', id]])).then(parseMovieInfo),
        seriesInfo: (account, id) =>
            fetchBody(apiUrl(account, 'get_series_info', [['series_id', id]])).then(parseSeriesInfo),
        shortEpg: (account, id) =>
            fetchBody(apiUrl(account, 'get_short_epg', [['stream_id', id], ['limit', 3]])).then(parseShortEpg),
    };
}
