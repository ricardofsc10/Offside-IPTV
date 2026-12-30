import { XtreamError } from './xtream.js';

const IDLE_TIMEOUT = 30000;

/**
 * GET com XMLHttpRequest, porque o Chromium 63 não deixa cancelar um fetch. O limite de tempo conta
 * desde os últimos dados recebidos: uma lista grande pode demorar, desde que continue a chegar.
 */
export function get(url, options) {
    const { binary, onProgress } = options || {};
    return new Promise((resolve, reject) => {
        const xhr = new XMLHttpRequest();
        let timer = null;
        const wait = () => {
            clearTimeout(timer);
            timer = setTimeout(() => {
                reject(new XtreamError('timeout'));
                xhr.abort();
            }, IDLE_TIMEOUT);
        };
        xhr.open('GET', url);
        if (binary) xhr.responseType = 'arraybuffer';
        // JSON é sempre UTF-8, mesmo quando o servidor diz outra coisa.
        else xhr.overrideMimeType('text/plain; charset=utf-8');
        xhr.onprogress = (event) => {
            wait();
            if (onProgress) onProgress(event.loaded);
        };
        xhr.onload = () => {
            clearTimeout(timer);
            resolve({ status: xhr.status, body: binary ? xhr.response : xhr.responseText });
        };
        xhr.onerror = () => {
            clearTimeout(timer);
            reject(new XtreamError('network'));
        };
        wait();
        xhr.send();
    });
}
