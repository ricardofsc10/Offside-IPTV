import assert from 'node:assert/strict';
import { test } from 'node:test';
import * as x from '../src/xtream.js';

const kind = (expected) => (error) => error.kind === expected;

test('server addresses are normalized', () => {
    const cases = {
        'server.example:8080': 'http://server.example:8080',
        ' http://server.example:8080/ ': 'http://server.example:8080',
        'https://server.example/panel/player_api.php?username=test&password=test': 'https://server.example/panel',
        'http://server.example/get.php?username=test&password=test&type=m3u': 'http://server.example',
    };
    Object.keys(cases).forEach((input) => assert.equal(x.normalizeServer(input), cases[input]));
    ['', '   ', 'http://', 'two words', 'ftp://server.example'].forEach((bad) => assert.equal(x.normalizeServer(bad), null));
});

test('credentials come out of an M3U link', () => {
    assert.deepEqual(x.credentialsIn('server.example/get.php?username=test&password=example%2B1'),
        { username: 'test', password: 'example+1' });
    assert.equal(x.credentialsIn('server.example:8080'), null);
});

test('account: auth as number or text, and every refusal', () => {
    const body = (user) => JSON.stringify({ user_info: user });
    assert.deepEqual(x.parseAccount(body({ auth: 1, status: 'Active', allowed_output_formats: ['M3U8', 'ts'] })),
        { formats: ['m3u8', 'ts'], full: false });
    assert.deepEqual(x.parseAccount(body({ auth: '1' })), { formats: [], full: false });
    assert.throws(() => x.parseAccount(body({ auth: 0 })), kind('credentials'));
    assert.throws(() => x.parseAccount(body({ auth: 1, status: 'Expired' })), kind('inactive'));
    assert.throws(() => x.parseAccount('<html>'), kind('malformed'));
    assert.throws(() => x.parseAccount('[]'), kind('malformed'));
});

test('channels: mixed types, missing fields and other kinds of stream', () => {
    const channels = x.parseChannels(JSON.stringify([
        { num: 1, name: ' One ', stream_id: 10, category_id: 5, stream_type: 'live' },
        { num: '2', name: 'Two', stream_id: '11', category_id: '5' },
        { name: 'Film', stream_id: 12, stream_type: 'movie' },
        { name: null, stream_id: 13 },
        { name: 'No id' },
        null,
    ]));
    assert.deepEqual(channels, [
        { id: 10, name: 'One', number: 1, category: '5' },
        { id: 11, name: 'Two', number: 2, category: '5' },
    ]);
});

test('lists accept a trailing comma but not any object', () => {
    assert.deepEqual(x.parseCategories('[{"category_id":1,"category_name":"A"},]'), [{ id: '1', name: 'A' }]);
    assert.throws(() => x.parseCategories('{"error":"busy"}'), kind('malformed'));
    assert.throws(() => x.parseCategories('{"error":{"code":429}}'), kind('malformed'));
});

test('a list numbered with gaps arrives as an object', () => {
    const gaps = '{"0":{"category_id":1,"category_name":"A"},"2":{"category_id":3,"category_name":"C"}}';
    assert.deepEqual(x.parseCategories(gaps).map((c) => c.name), ['A', 'C']);
    const { episodes } = x.parseSeriesInfo('{"episodes":{"1":{"0":{"id":5},"2":{"id":6}}}}');
    assert.deepEqual(episodes.map((e) => [e.id, e.season]), [[5, 1], [6, 1]]);
    assert.equal(x.parseShortEpg('{"epg_listings":{"1":{"title":"QQ==","start_timestamp":1,"stop_timestamp":2}}}')[0].title, 'A');
});

test('an expired account is told as such, also when it answers a list', () => {
    assert.throws(() => x.parseChannels('{"user_info":{"auth":0}}'), kind('credentials'));
    assert.throws(() => x.parseChannels('{"user_info":{"auth":1,"status":"Expired"}}'), kind('inactive'));
    assert.throws(() => x.parseChannels('{"user_info":{"auth":1,"status":"Active"}}'), kind('malformed'));
});

const account = { server: 'http://server.example', username: 'te st', password: 'a/b', formats: [] };

test('stream addresses are escaped and ordered by format', () => {
    const formats = (a, preferred) => x.streamSources(a, 7, preferred).map((s) => s.format);
    assert.equal(x.streamSources(account, 7)[0].url, 'http://server.example/live/te%20st/a%2Fb/7.ts');
    assert.deepEqual(formats(account), ['MPEG-TS', 'HLS']);
    assert.deepEqual(formats({ ...account, formats: ['m3u8'] }), ['HLS', 'MPEG-TS']);
    assert.deepEqual(formats(account, 'HLS'), ['HLS', 'MPEG-TS']);
});

test('HTTP errors keep the code and never the address', async () => {
    const failing = (status) => x.createClient(() => Promise.resolve({ status, body: '' })).login(account);
    for (const [status, expected] of [[401, 'credentials'], [403, 'refused'], [500, 'server'], [0, 'server']]) {
        await assert.rejects(failing(status), (error) => {
            assert.equal(error.kind, expected);
            assert.ok(!(error.message + error.detail).includes('server.example'));
            return true;
        });
    }
});

test('channels are filtered here when the server ignores the category', async () => {
    const body = JSON.stringify([{ stream_id: 1, name: 'A', category_id: 1 }, { stream_id: 2, name: 'B', category_id: '2' }]);
    const found = await x.createClient(() => Promise.resolve({ status: 200, body })).channels(account, '2');
    assert.deepEqual(found.map((c) => c.name), ['B']);
});

test('movies and series keep the poster and a default extension', () => {
    assert.deepEqual(x.parseMovies('[{"stream_id":"5","name":"Film","stream_icon":"","category_id":2,"container_extension":"MKV"},{"stream_id":6,"name":"Other"}]'), [
        { id: 5, name: 'Film', poster: null, extension: 'mkv', category: '2' },
        { id: 6, name: 'Other', poster: null, extension: 'mp4', category: null },
    ]);
    assert.deepEqual(x.parseSeries('[{"series_id":1,"name":"S","cover":"c.png","category_id":"3"},{"name":"No id"}]'),
        [{ id: 1, name: 'S', poster: 'c.png', plot: null, category: '3' }]);
    assert.equal(x.mediaUrl(account, 'movie', { id: 5, extension: 'mkv' }), 'http://server.example/movie/te%20st/a%2Fb/5.mkv');
});

test('movie details: empty info, and durations as seconds or text', () => {
    const info = (value) => x.parseMovieInfo(JSON.stringify({ info: value }));
    assert.equal(info([]).plot, null);
    assert.equal(info({ duration: '01:30:05' }).duration, 5405);
    assert.equal(info({ duration: 'soon' }).duration, null);
    const full = info({ description: 'P', releasedate: '2021-06-01', duration_secs: '60' });
    assert.deepEqual([full.plot, full.year, full.duration], ['P', '2021', 60]);
});

test('episodes come as an object by season or as a list of lists', () => {
    const e = (id, number, season) => ({ id: String(id), episode_num: number, title: 'T' + id, season });
    const ids = (episodes) => x.parseSeriesInfo(JSON.stringify({ episodes })).episodes.map((i) => [i.id, i.season]);
    assert.deepEqual(ids({ 2: [e(3, 1)], 1: [e(2, '2'), e(1, 1), e(1, 1)] }), [[1, 1], [2, 1], [3, 2]]);
    assert.deepEqual(ids([[e(1, 1, 1)], [e(2, 1, 2)]]), [[1, 1], [2, 2]]);
    assert.deepEqual(ids([]), []);
    assert.deepEqual(ids(null), []);
});

test('short guide: base64 with accents, plain text and broken entries', () => {
    const listing = (title, start, stop) => ({ title, start_timestamp: String(start), stop_timestamp: stop });
    const programmes = x.parseShortEpg(JSON.stringify({ epg_listings: [
        listing('Última hora', 200, 300),
        listing(Buffer.from('Notícias à noite').toString('base64'), 100, 200),
        listing('', 300, 400),
        listing('Backwards', 500, 400),
    ] }));
    assert.deepEqual(programmes.map((p) => p.title), ['Notícias à noite', 'Última hora']);
    assert.deepEqual(x.parseShortEpg('[]'), []);
});

test('the account says when its connections are all in use', () => {
    const account = (active, max) => x.parseAccount(JSON.stringify({ user_info: { auth: 1, active_cons: active, max_connections: max } })).full;
    assert.deepEqual([account('1', '1'), account('0', '1'), account('3', '0'), account(1, null)], [true, false, false, false]);
});

test('names written for HTML are read as plain text', () => {
    assert.equal(x.text('Sports &amp; News &#039;24'), "Sports & News '24");
    assert.equal(x.text('&lt;b&gt; & co'), '<b> & co');
});

test('guide titles in Latin-1 are read, with or without base64 padding', () => {
    ['Notícias', 'Notícias.', 'Wetten dass', 'Edição da Noite', 'Jogo'].forEach((title) => {
        const encoded = Buffer.from(title, 'latin1').toString('base64');
        const body = JSON.stringify({ epg_listings: [{ title: encoded, start_timestamp: 1, stop_timestamp: 2 }] });
        assert.equal(x.parseShortEpg(body)[0].title, title);
        assert.equal(x.parseShortEpg(body.replace(encoded, 'Wetten dass'))[0].title, 'Wetten dass');
    });
});

test('an expired account is not a series without episodes', () => {
    assert.throws(() => x.parseSeriesInfo('{"user_info":{"auth":1,"status":"Expired"}}'), kind('inactive'));
    assert.throws(() => x.parseSeriesInfo('{"user_info":{"auth":0}}'), kind('credentials'));
});
