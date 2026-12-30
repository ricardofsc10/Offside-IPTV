const plain = (value) => value.normalize('NFD').replace(/[\u0300-\u036f]/g, '').toLowerCase();

/** Diz se um nome tem todas as palavras escritas, por qualquer ordem e sem ligar a acentos. */
export function matcher(query) {
    const words = plain(query).split(/\s+/).filter(Boolean);
    return (name) => {
        const target = plain(name);
        return words.length > 0 && words.every((word) => target.indexOf(word) >= 0);
    };
}
