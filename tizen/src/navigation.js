// A parte da navegação por foco que não depende da página, para poder ser testada sozinha.

/**
 * O índice do retângulo para onde o foco vai a partir de `from`, ou -1 se não houver nenhum nessa
 * direção. Ganha o mais próximo, e desalinhar custa mais do que a distância.
 */
export function nextIndex(rects, from, direction) {
    const a = rects[from];
    if (!a) return rects.length ? 0 : -1;
    const vertical = direction === 'up' || direction === 'down';
    const forward = direction === 'down' || direction === 'right';
    const start = vertical ? 'top' : 'left';
    const end = vertical ? 'bottom' : 'right';
    const sideStart = vertical ? 'left' : 'top';
    const sideEnd = vertical ? 'right' : 'bottom';
    let best = -1;
    let bestScore = Infinity;
    rects.forEach((b, i) => {
        if (i === from) return;
        const distance = forward ? b[start] - a[end] : a[start] - b[end];
        if (distance < 0) return;
        const gap = Math.max(0, b[sideStart] - a[sideEnd], a[sideStart] - b[sideEnd]);
        // Para os lados só na mesma linha: senão → no último botão de uma linha ia parar aos separadores.
        if (!vertical && gap > 0) return;
        const score = distance + gap * 3 + Math.abs(b[sideStart] - a[sideStart]) / 100;
        if (score < bestScore) {
            best = i;
            bestScore = score;
        }
    });
    return best;
}

/** A primeira linha à vista, para que `index` fique visível mexendo a lista o menos possível. */
export function scrollTop(index, top, visible, count) {
    let next = top;
    if (index < next) next = index;
    if (index >= next + visible) next = index - visible + 1;
    return Math.max(0, Math.min(next, count - visible));
}
