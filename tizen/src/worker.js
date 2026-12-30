import { core } from './library-core.js';

self.onmessage = (event) => {
    const { id, method, args } = event.data;
    Promise.resolve().then(() => core[method](...args)).then(
        (value) => self.postMessage({ id, value }),
        (error) => self.postMessage({ id, error: { kind: error.kind || 'storage', detail: error.detail || '' } }),
    );
};
