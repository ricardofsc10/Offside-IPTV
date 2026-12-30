import assert from 'node:assert/strict';
import { beforeEach, mock, test } from 'node:test';
import { length, position } from '../src/format.js';
import { createProgress } from '../src/progress.js';
import { matcher } from '../src/search.js';
import { createFavorites } from '../src/store.js';
import { strings } from '../src/strings.js';

const MINUTE = 60000;
let saved;
const slot = () => ({ read: () => saved, write: (value) => { saved = JSON.parse(JSON.stringify(value)); } });

beforeEach(() => {
    saved = null;
    mock.timers.reset();
    mock.timers.enable({ apis: ['Date'] });
});

test('progress: the start does not count and the end marks it as watched', () => {
    const progress = createProgress(slot());
    const film = { id: 1, name: 'Film' };
    progress.save('movie', film, 10000, 90 * MINUTE);
    assert.equal(progress.get('movie', 1), null);
    progress.save('movie', film, 30 * MINUTE, 90 * MINUTE);
    assert.equal(createProgress(slot()).get('movie', 1).position, 30 * MINUTE);
    assert.deepEqual(progress.movies(), [film]);
    progress.save('movie', film, 88 * MINUTE, 90 * MINUTE);
    assert.equal(progress.get('movie', 1).watched, true);
    assert.deepEqual(progress.movies(), []);
});

test('progress: series appear once, newest first, with their last episode', () => {
    const progress = createProgress(slot());
    const save = (id, series) => {
        mock.timers.tick(1000);
        progress.save('series', { id }, 10 * MINUTE, 40 * MINUTE, series);
    };
    save(1, { id: 7 });
    save(2, { id: 8 });
    save(3, { id: 7 });
    assert.deepEqual(progress.series().map((s) => s.id), [7, 8]);
    assert.equal(progress.lastEpisode(7).item.id, 3);
    assert.equal(progress.lastEpisode(9), null);
});

test('progress: only the newest 300 entries are kept', () => {
    const progress = createProgress(slot());
    for (let id = 1; id <= 310; id++) {
        mock.timers.tick(1000);
        progress.save('movie', { id }, 10 * MINUTE, 90 * MINUTE);
    }
    assert.equal(Object.keys(saved).length, 300);
    assert.equal(progress.get('movie', 10), null);
    assert.ok(progress.get('movie', 11));
});

test('favorites toggle and survive a restart', () => {
    const favorites = createFavorites(slot());
    favorites.toggle(3);
    favorites.toggle(1);
    favorites.toggle(3);
    assert.deepEqual(createFavorites(slot()).ids(), [1]);
});

test('search ignores accents, case and word order', () => {
    assert.ok(matcher('noticias pt')('PT: Notícias 24'));
    assert.ok(!matcher('noticias uk')('PT: Notícias 24'));
    assert.ok(!matcher('  ')('Anything'));
});

test('times read like on a player', () => {
    assert.equal(position(247000), '4:07');
    assert.equal(position(5525000), '1:32:05');
    assert.equal(length(5400), '1 h 30 min');
    assert.equal(length(2700), '45 min');
});

test('both languages have the same texts', () => {
    assert.deepEqual(Object.keys(strings.en).sort(), Object.keys(strings.pt).sort());
});
