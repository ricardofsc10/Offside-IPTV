// O que fica guardado na TV fora das listas: a conta, as preferências, os favoritos e o progresso.

function read(key) {
    try {
        return JSON.parse(localStorage.getItem(key));
    } catch (e) {
        return null;
    }
}

function write(key, value) {
    try {
        localStorage.setItem(key, JSON.stringify(value));
    } catch (e) {
        // Sem espaço: a app continua a funcionar, só não se lembra disto.
    }
}

export const store = {
    slot: (key) => ({ read: () => read(key), write: (value) => write(key, value) }),
    account: () => read('account'),
    saveAccount: (account) => write('account', account),
    clearAccount: () => localStorage.removeItem('account'),
    language: () => read('language'),
    saveLanguage: (language) => write('language', language),
    /** Os idiomas do áudio e das legendas escolhidos da última vez: { AUDIO, TEXT }. */
    tracks: () => read('tracks') || {},
    saveTracks: (tracks) => write('tracks', tracks),
};

/** Os ids dos canais favoritos, pela ordem em que foram marcados. */
export function createFavorites(storage) {
    let ids = storage.read() || [];
    return {
        ids: () => ids.slice(),
        has: (id) => ids.indexOf(id) >= 0,
        toggle(id) {
            ids = ids.indexOf(id) >= 0 ? ids.filter((other) => other !== id) : ids.concat(id);
            storage.write(ids);
        },
        clear() {
            ids = [];
            storage.write(ids);
        },
    };
}
