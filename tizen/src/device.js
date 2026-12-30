// Tudo o que é da TV Samsung. Fora dela (num browser) cada parte falha em silêncio.

/**
 * O mesmo User-Agent das versões Android e Windows. Alguns servidores recusam clientes que não
 * conhecem, e a identificação normal da TV é um desses casos.
 */
export const USER_AGENT = 'okhttp/5.5.1';

const KEYS = {
    37: 'left', 38: 'up', 39: 'right', 40: 'down', 13: 'ok', 10009: 'back', 27: 'back',
    427: 'channelUp', 428: 'channelDown', 33: 'channelUp', 34: 'channelDown',
    10252: 'playPause', 415: 'play', 19: 'pause', 413: 'stop', 412: 'rewind', 417: 'forward',
    10232: 'previous', 10233: 'next',
};

function attempt(action) {
    try {
        return action();
    } catch (e) {
        return undefined;
    }
}

export const keyName = (event) => KEYS[event.keyCode];

export function registerKeys() {
    ['ChannelUp', 'ChannelDown', 'MediaPlayPause', 'MediaPlay', 'MediaPause', 'MediaStop', 'MediaRewind',
        'MediaFastForward', 'MediaTrackPrevious', 'MediaTrackNext'].forEach((key) => attempt(() => window.tizen.tvinputdevice.registerKey(key)));
}

/** Muda a identificação dos pedidos da página. Devolve uma promessa com true se a TV aceitou. */
export function applyUserAgent() {
    return new Promise((resolve) => {
        setTimeout(() => resolve(false), 1500);
        attempt(() => window.tizen.websetting.setUserAgentString(USER_AGENT, () => resolve(true), () => resolve(false)));
        if (!window.tizen || !window.tizen.websetting) resolve(false);
    });
}

export function exitApp() {
    attempt(() => window.tizen.application.getCurrentApplication().exit());
}

export function keepScreenOn(on) {
    attempt(() => {
        const states = window.webapis.appcommon.AppCommonScreenSaverState;
        window.webapis.appcommon.setScreenSaver(on ? states.SCREEN_SAVER_OFF : states.SCREEN_SAVER_ON);
    });
}

let online = true;
export const isOffline = () => !online;

// O idioma do menu da TV, se ela avisar que mudou com a app aberta.
let locale = null;
export const tvLanguage = () => locale || navigator.language;

/** Chama `callback` quando o idioma da TV pode ter mudado. */
export function onLanguageChange(callback) {
    window.addEventListener('languagechange', callback);
    document.addEventListener('visibilitychange', () => { if (!document.hidden) callback(); });
    attempt(() => window.tizen.systeminfo.addPropertyValueChangeListener('LOCALE', (value) => {
        locale = value.language;
        callback();
    }));
}

/**
 * Avisa quando a rede cai ou volta. Junta o aviso do browser e o da Samsung, sem repetir. Ao voltar de
 * segundo plano pergunta à TV: a mudança pode ter acontecido enquanto a app estava parada.
 */
export function onNetworkChange(callback) {
    online = attempt(() => window.webapis.network.isConnectedToGateway()) !== false;
    if (!online) callback(false);
    const report = (value) => {
        if (value === online) return;
        online = value;
        callback(online);
    };
    window.addEventListener('offline', () => report(false));
    window.addEventListener('online', () => report(true));
    attempt(() => {
        const states = window.webapis.network.NetworkState;
        window.webapis.network.addNetworkStateChangeListener((state) => {
            if (state === states.GATEWAY_DISCONNECTED) report(false);
            if (state === states.GATEWAY_CONNECTED) report(true);
        });
    });
    document.addEventListener('visibilitychange', () => {
        if (!document.hidden) attempt(() => report(window.webapis.network.isConnectedToGateway()));
    });
}

// Lido ao arrancar: mudar o User-Agent também muda o que o browser diz de si.
const engine = /Chrom(?:e|ium)\/(\d+)/.exec(navigator.appVersion);

export function tvInfo() {
    const tizen = attempt(() => window.tizen.systeminfo.getCapability('http://tizen.org/feature/platform.version'));
    return 'Tizen ' + (tizen || '-') + ' · Chromium ' + (engine ? engine[1] : '-');
}
