const two = (n) => ('0' + n).slice(-2);

/** Hora local de uns segundos Unix, como 21:05. */
export function clock(seconds) {
    const date = new Date(seconds * 1000);
    return two(date.getHours()) + ':' + two(date.getMinutes());
}

/** Posição num vídeo, como 4:07 ou 1:32:05. */
export function position(milliseconds) {
    const total = Math.max(0, Math.floor(milliseconds / 1000));
    const hours = Math.floor(total / 3600);
    const minutes = Math.floor(total / 60) % 60;
    return (hours ? hours + ':' + two(minutes) : minutes) + ':' + two(total % 60);
}

/** Duração de um filme, como 1 h 45 min. */
export function length(seconds) {
    const minutes = Math.round(seconds / 60);
    return (minutes >= 60 ? Math.floor(minutes / 60) + ' h ' : '') + (minutes % 60) + ' min';
}
