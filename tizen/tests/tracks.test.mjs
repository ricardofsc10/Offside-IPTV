import assert from 'node:assert/strict';
import { test } from 'node:test';
import { createCategories, mergeOrder } from '../src/categories.js';
import { languageCode, parseTracks, subtitleText, trackNames } from '../src/tracks.js';

test('tracks: languages in every form, and broken details', () => {
    assert.deepEqual(['pt', 'por', 'PT-br', 'pob', 'po', 'sp', 'und', '', null, 'xyz'].map(languageCode),
        ['por', 'por', 'por', 'por', 'por', 'spa', null, null, null, 'xyz']);
    const all = [
        { index: 0, type: 'VIDEO' }, { index: 1, type: 'AUDIO', extra_info: '{"language":"en"}' },
        { index: 2, type: 'AUDIO', extra_info: 'broken' }, { index: 3, type: 'TEXT', extra_info: '{"track_lang":"fre"}' },
        { index: 4, type: 'TEXT' }, { index: 5, type: 'TEXT', extra_info: 'null' },
    ];
    assert.deepEqual(parseTracks(all, 'AUDIO'), [{ index: 1, language: 'eng' }, { index: 2, language: null }]);
    assert.deepEqual(parseTracks(all, 'TEXT').map((track) => track.language), ['fra', null, null]);
});

test('tracks: repeated and unknown languages are told apart', () => {
    const tracks = ['por', 'eng', 'por', null, 'xyz'].map((language) => ({ language }));
    assert.deepEqual(trackNames(tracks, 'pt', 'Faixa'), ['Português 1', 'Inglês', 'Português 2', 'Faixa 4', 'XYZ']);
    assert.equal(trackNames(tracks, 'en', 'Track')[1], 'English');
});

test('subtitles lose their formatting and nothing else', () => {
    assert.equal(subtitleText('{\\an8}<font color="#fff">Olá</font><BR/>2 < 3 &amp; 5 > 4\r\nfim '), 'Olá\n2 < 3 & 5 > 4\nfim');
    assert.equal(subtitleText('&amp;lt;'), '&lt;');
    assert.equal(subtitleText(null), '');
});

test('categories: moving the visible ones leaves the hidden where they were', () => {
    assert.deepEqual(mergeOrder(['a', 'x', 'b', 'c'], ['c', 'a', 'b']), ['c', 'x', 'a', 'b']);
});

test('categories: order and hidden ones survive, and new ones go to the end', () => {
    let saved = null;
    const slot = { read: () => JSON.parse(saved), write: (value) => { saved = JSON.stringify(value); } };
    const list = (ids) => ids.split('').map((id) => ({ id }));
    const ids = (categories) => categories.map((category) => category.id).join('');
    const prefs = createCategories(slot);
    assert.equal(prefs.isEmpty(), true);
    prefs.hide('live', ['b']);
    assert.equal(prefs.move('live', list('abcd'), 'a', -1), false);
    assert.equal(prefs.move('live', list('abcd'), 'a', 1), true);
    const again = createCategories(slot);
    assert.equal(ids(again.sorted('live', list('abcd'))), 'cbad');
    assert.equal(ids(again.visible('live', list('nabcd'))), 'cadn');
    assert.equal(ids(again.visible('movie', list('abcd'))), 'abcd');
    again.show('live', ['b']);
    again.setOrder('live', []);
    assert.equal(again.isEmpty(), true);
});

test('categories: more than ten keep the provider order', () => {
    const prefs = createCategories({ read: () => ({ live: { order: ['z'], hidden: [] } }), write() {} });
    const list = Array.from({ length: 40 }, (_, i) => ({ id: String(i) })).concat({ id: 'z' });
    assert.deepEqual(prefs.sorted('live', list).map((c) => c.id), ['z'].concat(list.slice(0, 40).map((c) => c.id)));
});
