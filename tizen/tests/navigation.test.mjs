import assert from 'node:assert/strict';
import { test } from 'node:test';
import { nextIndex, scrollTop } from '../src/navigation.js';

const box = (left, top, width = 100, height = 50) => ({ left, top, right: left + width, bottom: top + height });

test('focus goes to the closest aligned item', () => {
    // Duas abas em cima e três botões em baixo, o do meio desalinhado.
    const rects = [box(0, 0), box(120, 0), box(0, 100), box(140, 100), box(0, 200)];
    assert.equal(nextIndex(rects, 0, 'right'), 1);
    assert.equal(nextIndex(rects, 1, 'left'), 0);
    assert.equal(nextIndex(rects, 0, 'down'), 2);
    assert.equal(nextIndex(rects, 1, 'down'), 3);
    assert.equal(nextIndex(rects, 4, 'up'), 2);
    // Para os lados não muda de linha.
    assert.equal(nextIndex(rects, 2, 'right'), 3);
    assert.equal(nextIndex([box(0, 0), box(120, 100)], 0, 'right'), -1);
});

test('focus stays when nothing is in that direction', () => {
    const rects = [box(0, 0), box(120, 0)];
    assert.equal(nextIndex(rects, 0, 'left'), -1);
    assert.equal(nextIndex(rects, 1, 'down'), -1);
});

test('focus that got lost starts at the first item', () => {
    assert.equal(nextIndex([box(0, 0)], -1, 'down'), 0);
    assert.equal(nextIndex([], -1, 'down'), -1);
});

test('the list only scrolls when the row would be hidden', () => {
    assert.equal(scrollTop(5, 0, 10, 100), 0);
    assert.equal(scrollTop(10, 0, 10, 100), 1);
    assert.equal(scrollTop(3, 8, 10, 100), 3);
    assert.equal(scrollTop(99, 0, 10, 100), 90);
    assert.equal(scrollTop(2, 5, 10, 3), 0);
});
