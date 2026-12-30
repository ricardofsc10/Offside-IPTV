// Os nomes das faixas de áudio e de legendas, e o texto das legendas sem a formatação que trazem.

const LANGUAGES = {
    por: ['Portuguese', 'Português'], eng: ['English', 'Inglês'], spa: ['Spanish', 'Espanhol'],
    fra: ['French', 'Francês'], deu: ['German', 'Alemão'], ita: ['Italian', 'Italiano'],
    nld: ['Dutch', 'Neerlandês'], ara: ['Arabic', 'Árabe'], rus: ['Russian', 'Russo'],
    pol: ['Polish', 'Polaco'], tur: ['Turkish', 'Turco'], ron: ['Romanian', 'Romeno'],
    ukr: ['Ukrainian', 'Ucraniano'], jpn: ['Japanese', 'Japonês'], swe: ['Swedish', 'Sueco'],
};
// O mesmo idioma pode vir com duas letras, com o código antigo de três ou com a região.
const ALIASES = {
    pt: 'por', pb: 'por', pob: 'por', en: 'eng', es: 'spa', fr: 'fra', fre: 'fra', de: 'deu', ger: 'deu', it: 'ita',
    nl: 'nld', dut: 'nld', ar: 'ara', ru: 'rus', pl: 'pol', tr: 'tur', ro: 'ron', rum: 'ron', uk: 'ukr', ja: 'jpn', sv: 'swe',
    // Não são códigos de idioma, mas a TV de 2019 mostrou "po" nas legendas em português: parece cortar os de três
    // letras. Aí o polaco ("pol") também dá "po", e não há como os distinguir.
    po: 'por', sp: 'spa', ge: 'deu', du: 'nld', tu: 'tur', jp: 'jpn',
};
const UNKNOWN = ['', 'und', 'unknown', 'null', 'undefined', 'none', 'mis', 'zxx', 'qaa'];

/** O código do idioma numa só forma, ou null se a TV não souber qual é. */
export function languageCode(value) {
    const code = String(value === undefined || value === null ? '' : value).trim().toLowerCase().split(/[-_]/)[0];
    return UNKNOWN.indexOf(code) >= 0 ? null : ALIASES[code] || code;
}

/** As faixas de um tipo (AUDIO ou TEXT), pela ordem da TV: { index, language }. */
export function parseTracks(all, type) {
    return all.filter((track) => track.type === type).map((track) => {
        let info = {};
        try {
            info = JSON.parse(track.extra_info) || {};
        } catch (e) { /* sem pormenores: fica sem idioma */ }
        return { index: track.index, language: languageCode(type === 'TEXT' ? info.track_lang : info.language) };
    });
}

/** O nome de cada faixa. As que não se distinguem pelo idioma levam um número. */
export function trackNames(tracks, language, unnamed) {
    const names = tracks.map((track) => {
        const known = track.language && LANGUAGES[track.language];
        return known ? known[language === 'pt' ? 1 : 0] : (track.language || '').toUpperCase();
    });
    return names.map((name, i) => {
        if (!name) return unnamed + ' ' + (i + 1);
        if (names.indexOf(name) === names.lastIndexOf(name)) return name;
        return name + ' ' + (names.slice(0, i).filter((other) => other === name).length + 1);
    });
}

const ENTITIES = { amp: '&', lt: '<', gt: '>', quot: '"', apos: "'", nbsp: ' ', '#39': "'" };

/** Uma legenda como texto simples, com as mudanças de linha dela. */
export function subtitleText(value) {
    return String(value === undefined || value === null ? '' : value)
        .replace(/<br\s*\/?>|\\N/gi, '\n')
        .replace(/<\/?[a-z][^>]*>|\{\\[^}]*\}/gi, '')
        .replace(/&(amp|lt|gt|quot|apos|nbsp|#39);/g, (_, name) => ENTITIES[name])
        .replace(/\r/g, '')
        .trim();
}
