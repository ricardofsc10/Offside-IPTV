import assert from 'node:assert/strict';
import { beforeEach, mock, test } from 'node:test';
import { createPlayer, createVodPlayer } from '../src/player.js';

const HLS = { format: 'HLS', url: 'hls' };
const TS = { format: 'MPEG-TS', url: 'ts' };
let opened;
let states;
let prepares;
let listener;
let properties;
let seeks;
let time;
let pauses;
let slowSeek;
let seekDone;

function fakeAvplay() {
    return {
        open: (url) => opened.push(url),
        setListener: (value) => { listener = value; },
        setDisplayRect() {}, setDisplayMethod() {}, play() {}, stop() {}, close() {},
        setStreamingProperty: (name, value) => { properties[name] = value; },
        prepareAsync: (ok, fail) => prepares.push({ ok, fail }),
        seekTo: (position, ok) => { seeks.push(position); seekDone = ok; if (!slowSeek) ok(); },
        pause() { pauses++; }, getCurrentTime: () => time, getDuration: () => 60000,
    };
}
const options = () => ({ avplay: fakeAvplay(), userAgent: 'agent', onState: (s) => states.push(s) });
const player = () => createPlayer(options());
const names = () => states.map((s) => s.state);

beforeEach(() => {
    mock.timers.reset();
    mock.timers.enable({ apis: ['setTimeout', 'Date'] });
    opened = []; states = []; prepares = []; properties = {}; seeks = [];
    time = 5000; pauses = 0; slowSeek = false; seekDone = null;
});

test('falls back to the second format and identifies itself', () => {
    player().open([HLS, TS]);
    prepares[0].fail({ name: 'PLAYER_ERROR_CONNECTION_FAILED' });
    mock.timers.tick(300);
    prepares[1].ok();
    assert.deepEqual(opened, ['hls', 'ts']);
    assert.equal(properties.USER_AGENT, 'agent');
    assert.deepEqual(states[1], { state: 'playing', format: 'MPEG-TS' });
});

test('a channel that never opens fails once, with what each format answered', () => {
    player().open([HLS, TS]);
    prepares[0].fail({ name: 'NOT_SUPPORTED', message: 'http://secret' });
    mock.timers.tick(300);
    mock.timers.tick(22000);
    assert.deepEqual(states[1], { state: 'error', failures: [{ format: 'HLS', error: 'NOT_SUPPORTED' }, { format: 'MPEG-TS', error: 'TIMEOUT' }] });
    mock.timers.tick(60000);
    assert.equal(states.length, 2);
});

test('answers from the previous channel are ignored', () => {
    const p = player();
    p.open([HLS]);
    p.open([TS]);
    prepares[0].ok();
    prepares[0].fail('LATE');
    assert.deepEqual(names(), ['opening', 'opening']);
    prepares[1].ok();
    assert.equal(names().pop(), 'playing');
});

test('a dropped channel reconnects three times and then gives up', () => {
    player().open([HLS]);
    prepares[0].ok();
    listener.oncurrentplaytime();
    mock.timers.tick(5000);
    for (let i = 1; i <= 3; i++) {
        listener.onstreamcompleted();
        assert.equal(names().pop(), 'reconnecting');
        mock.timers.tick(2000);
        prepares[i].ok();
    }
    listener.onstreamcompleted();
    assert.equal(names().pop(), 'error');
});

test('after a minute of video the retries start over', () => {
    player().open([HLS]);
    prepares[0].ok();
    for (let i = 1; i <= 6; i++) {
        mock.timers.tick(61000);
        listener.onerror('PLAYER_ERROR_CONNECTION_FAILED');
        mock.timers.tick(2000);
        prepares[i].ok();
    }
    assert.equal(names().pop(), 'playing');
});

test('stopping cancels a pending reconnection', () => {
    const p = player();
    p.open([HLS]);
    prepares[0].ok();
    listener.onstreamcompleted();
    p.stop();
    mock.timers.tick(60000);
    assert.equal(opened.length, 1);
});

test('a movie resumes where it was, pauses and reaches the end once', () => {
    const p = createVodPlayer(options());
    assert.equal(p.position(), 0);
    p.open('movie', 42000);
    prepares[0].ok();
    assert.deepEqual(seeks, [42000]);
    assert.deepEqual([p.position(), p.duration()], [5000, 60000]);
    p.setPaused(true);
    p.setPaused(true);
    p.setPaused(false);
    time = 60000;
    listener.onstreamcompleted();
    listener.onstreamcompleted();
    assert.deepEqual(names(), ['opening', 'playing', 'paused', 'playing', 'ended']);
});

test('a movie that fails says why and does not retry by itself', () => {
    createVodPlayer(options()).open('movie', 0);
    prepares[0].fail({ name: 'PLAYER_ERROR_NOT_SUPPORTED_FORMAT' });
    mock.timers.tick(60000);
    assert.deepEqual(states[1], { state: 'error', error: 'PLAYER_ERROR_NOT_SUPPORTED_FORMAT' });
    assert.equal(opened.length, 1);
});

test('during a slow seek the last skip and the pause wait their turn', () => {
    slowSeek = true;
    const p = createVodPlayer(options());
    p.open('movie', 0);
    prepares[0].ok();
    p.seek(20000);
    p.seek(30000);
    p.seek(40000);
    p.setPaused(true);
    assert.deepEqual([seeks, p.position(), p.paused, pauses], [[20000], 40000, true, 0]);
    seekDone();
    assert.deepEqual([seeks, p.position(), pauses], [[20000, 40000], 40000, 1]);
    seekDone();
    assert.equal(p.position(), 5000);
});

test('the start of a movie is never asked as 0, which the TV refuses', () => {
    const p = createVodPlayer(options());
    p.open('movie', 0);
    prepares[0].ok();
    p.seek(0);
    assert.deepEqual(seeks, [1000]);
});

test('a movie cut by the server is an error and not the end', () => {
    const p = createVodPlayer(options());
    p.open('movie', 0);
    prepares[0].ok();
    listener.onstreamcompleted();
    assert.deepEqual(states.pop(), { state: 'error', error: 'STREAM_ENDED' });
});

test('a picture that stops for 25 seconds reconnects, first with the format that worked', () => {
    player().open([HLS, TS]);
    prepares[0].fail('NO');
    mock.timers.tick(300);
    prepares[1].ok();
    for (let i = 0; i < 4; i++) {
        time += 5000;
        mock.timers.tick(5000);
    }
    assert.equal(names().pop(), 'playing');
    for (let i = 0; i < 6; i++) mock.timers.tick(5000);
    assert.equal(names().pop(), 'reconnecting');
    mock.timers.tick(2000);
    assert.deepEqual(opened, ['hls', 'ts', 'ts']);
});

test('a paused movie and a channel without a clock are not taken as stalled', () => {
    const p = createVodPlayer(options());
    p.open('movie', 0);
    prepares[0].ok();
    time += 5000;
    mock.timers.tick(5000);
    p.setPaused(true);
    for (let i = 0; i < 20; i++) mock.timers.tick(5000);
    assert.equal(names().pop(), 'paused');
    player().open([HLS]);
    prepares[1].ok();
    for (let i = 0; i < 20; i++) mock.timers.tick(5000);
    assert.equal(names().pop(), 'playing');
});

test('a channel address inside an error never gets out', () => {
    createVodPlayer(options()).open('movie', 0);
    prepares[0].fail({ name: 'X', message: 'PLAYER_ERROR_NOT_SUPPORTED_FILE http://host/test/test/1.ts' });
    assert.equal(states[1].error, 'PLAYER_ERROR_NOT_SUPPORTED_FILE');
});

test('a channel says it is loading until the first picture', () => {
    player().open([HLS]);
    listener.onbufferingstart();
    prepares[0].ok();
    assert.equal(names().pop(), 'buffering');
    listener.onbufferingcomplete();
    assert.equal(names().pop(), 'playing');
});

test('a format that opens and never shows a picture gives way to the next one', () => {
    time = 0;
    player().open([HLS, TS]);
    listener.onbufferingstart();
    prepares[0].ok();
    for (let i = 0; i < 6; i++) mock.timers.tick(5000);
    assert.deepEqual(opened, ['hls', 'ts']);
    listener.onbufferingstart();
    prepares[1].ok();
    for (let i = 0; i < 6; i++) mock.timers.tick(5000);
    assert.deepEqual(states.pop().failures.map((f) => f.error), ['NO_PICTURE', 'NO_PICTURE']);
});

test('the HTTP number of a refusal is shown, without the address', () => {
    player().open([HLS]);
    for (let i = 0; i < 3; i++) {
        listener.onevent('PLAYER_MSG_HTTP_ERROR_CODE', '403 http://host/live/test/test/1.m3u8');
        prepares[i].fail('PLAYER_ERROR_CONNECTION_FAILED');
        mock.timers.tick(3000);
    }
    assert.equal(states.pop().failures[0].error, 'PLAYER_ERROR_CONNECTION_FAILED HTTP 403');
    assert.equal(opened.length, 3);
});

test('a refusal while the server still counts the previous channel is tried again', () => {
    player().open([HLS]);
    prepares[0].fail('PLAYER_ERROR_CONNECTION_FAILED');
    mock.timers.tick(1000);
    prepares[1].fail('PLAYER_ERROR_CONNECTION_FAILED');
    mock.timers.tick(3000);
    prepares[2].ok();
    assert.deepEqual(names(), ['opening', 'playing']);
    states.length = 0;
    createVodPlayer(options()).open('movie', 0);
    prepares[3].fail('PLAYER_ERROR_CONNECTION_FAILED');
    mock.timers.tick(1000);
    prepares[4].ok();
    assert.deepEqual(names(), ['opening', 'playing']);
});

test('a slow connection that keeps filling is not taken as stalled', () => {
    createVodPlayer(options()).open('movie', 0);
    prepares[0].ok();
    for (let i = 0; i < 4; i++) {
        time += 5000;
        mock.timers.tick(5000);
    }
    listener.onbufferingstart();
    for (let i = 1; i <= 20; i++) {
        listener.onbufferingprogress(i * 4);
        mock.timers.tick(5000);
    }
    assert.equal(names().pop(), 'buffering');
    for (let i = 0; i < 9; i++) mock.timers.tick(5000);
    assert.deepEqual(states.pop(), { state: 'error', error: 'STALLED' });
});

test('a channel that always stalls soon after opening ends in an error', () => {
    player().open([HLS]);
    for (let i = 0; i < 4; i++) {
        prepares[i].ok();
        for (let j = 0; j < 4; j++) {
            time += 5000;
            mock.timers.tick(5000);
        }
        for (let j = 0; j < 6; j++) mock.timers.tick(5000);
        mock.timers.tick(2000);
    }
    assert.equal(names().pop(), 'error');
});

test('a movie shorter than the server says ends the second time it stops there', () => {
    const p = createVodPlayer(options());
    time = 45000;
    p.open('movie', 0);
    prepares[0].ok();
    pass(1, true);
    listener.onstreamcompleted();
    assert.equal(names().pop(), 'error');
    p.open('movie', 44000);
    prepares[1].ok();
    pass(1, true);
    listener.onstreamcompleted();
    assert.equal(names().pop(), 'ended');
});

test('a seek the TV never answers does not block the movie for good', () => {
    slowSeek = true;
    const p = createVodPlayer(options());
    p.open('movie', 0);
    prepares[0].ok();
    p.seek(20000);
    p.setPaused(true);
    assert.equal(pauses, 0);
    mock.timers.tick(30000);
    assert.equal(pauses, 1);
});

const pass = (count, moving) => {
    for (let i = 0; i < count; i++) {
        if (moving) time += 5000;
        mock.timers.tick(5000);
    }
};

test('a format that opens but never shows a picture gives way to the other one', () => {
    [
        () => { listener.onevent('PLAYER_MSG_HTTP_ERROR_CODE', '404'); pass(6); },
        () => listener.onerror('PLAYER_ERROR_CONNECTION_FAILED'),
        () => listener.onstreamcompleted(),
    ].forEach((breaks) => {
        opened = [];
        prepares = [];
        player().open([HLS, TS]);
        listener.onbufferingstart();
        prepares[0].ok();
        breaks();
        mock.timers.tick(300);
        assert.deepEqual(opened, ['hls', 'ts']);
    });
});

test('a channel without a clock that did show a picture reconnects when it stops', () => {
    player().open([TS]);
    listener.onbufferingstart();
    prepares[0].ok();
    listener.onbufferingcomplete();
    pass(100);
    listener.onbufferingstart();
    pass(9);
    assert.equal(names().pop(), 'reconnecting');
});

test('time spent stalled does not count as a stable channel', () => {
    player().open([HLS]);
    for (let i = 0; i < 4; i++) {
        prepares[i].ok();
        pass(5, true);
        listener.onbufferingstart();
        pass(9);
        mock.timers.tick(2000);
    }
    assert.equal(names().pop(), 'error');
});

test('a format that times out is not tried three times', () => {
    player().open([HLS, TS]);
    mock.timers.tick(22000);
    mock.timers.tick(300);
    for (let i = 1; i < 4; i++) {
        prepares[i].fail('PLAYER_ERROR_CONNECTION_FAILED');
        mock.timers.tick(3000);
    }
    assert.deepEqual(opened, ['hls', 'ts', 'ts', 'ts']);
    assert.deepEqual(states.pop().failures.map((f) => f.format + f.error), ['HLSTIMEOUT', 'MPEG-TSPLAYER_ERROR_CONNECTION_FAILED']);
});

test('a refused format is tried again even if the other one did not answer', () => {
    player().open([TS, HLS]);
    prepares[0].fail('PLAYER_ERROR_CONNECTION_FAILED');
    mock.timers.tick(300);
    mock.timers.tick(22000);
    mock.timers.tick(1000);
    prepares[2].ok();
    assert.deepEqual(opened, ['ts', 'hls', 'ts']);
    assert.equal(names().pop(), 'playing');
});

test('a jump to near the end that never ends is an error, not a finished movie', () => {
    slowSeek = true;
    const p = createVodPlayer(options());
    p.open('movie', 0);
    prepares[0].ok();
    pass(4, true);
    p.seek(55000);
    pass(5);
    assert.notEqual(names().pop(), 'ended');
});

test('a movie resumed at its real end finishes even without a picture', () => {
    const p = createVodPlayer(options());
    time = 57000;
    p.open('movie', 57000);
    listener.onbufferingstart();
    prepares[0].ok();
    listener.onstreamcompleted();
    assert.equal(names().pop(), 'ended');
});

test('a movie cut twice early on is an error, not a finished movie', () => {
    const p = createVodPlayer(options());
    time = 5000;
    for (let i = 0; i < 3; i++) {
        p.open('movie', 5000);
        prepares[i].ok();
        listener.onstreamcompleted();
        assert.equal(names().pop(), 'error');
    }
});

test('a stalled movie only counts as finished near a known end', () => {
    const stall = (duration) => {
        time = 20000;
        prepares = [];
        const o = options();
        o.avplay.getDuration = () => duration;
        createVodPlayer(o).open('movie', 0);
        prepares[0].ok();
        listener.onevent('PLAYER_MSG_HTTP_ERROR_CODE', '503');
        pass(4, true);
        pass(6);
        return names().pop();
    };
    assert.equal(stall(60000), 'ended');
    assert.equal(stall(0), 'error');
    assert.equal(stall(5400000), 'error');
});

test('pausing while the movie fills shows the pause, and resuming shows the wait', () => {
    const p = createVodPlayer(options());
    p.open('movie', 0);
    prepares[0].ok();
    p.setPaused(true);
    listener.onbufferingstart();
    assert.equal(names().pop(), 'paused');
    p.setPaused(false);
    assert.equal(names().pop(), 'buffering');
});

test('the audio is chosen when the tracks only appear with the picture', () => {
    const o = options();
    let tracks = [];
    const chosen = [];
    o.avplay.getTotalTrackInfo = () => tracks;
    o.avplay.setSelectTrack = (type, index) => chosen.push(index);
    createPlayer(o).open([HLS]);
    listener.onbufferingstart();
    prepares[0].ok();
    mock.timers.tick(4000);
    tracks = [{ type: 'AUDIO', index: 1 }, { type: 'AUDIO', index: 2 }];
    listener.onbufferingcomplete();
    assert.deepEqual(chosen, [1]);
});

test('a resumed movie that never shows a picture keeps its place', () => {
    const p = createVodPlayer(options());
    time = 45000;
    for (let i = 0; i < 3; i++) {
        p.open('movie', 45000);
        listener.onbufferingstart();
        prepares[i].ok();
        listener.onstreamcompleted();
        assert.equal(names().pop(), 'error');
    }
    time = 0;
    p.open('movie', 30000);
    prepares[3].ok();
    listener.onstreamcompleted();
    assert.equal(names().pop(), 'error');
});

test('the audio is chosen after a pause that came before the tracks', () => {
    const o = options();
    let tracks = [];
    let held = false;
    const chosen = [];
    o.avplay.pause = () => { held = true; };
    o.avplay.play = () => { held = false; };
    o.avplay.getTotalTrackInfo = () => tracks;
    o.avplay.setSelectTrack = (type, index) => {
        if (held) throw new Error('InvalidStateError');
        chosen.push(index);
    };
    const p = createVodPlayer(o);
    p.open('movie', 0);
    listener.onbufferingstart();
    prepares[0].ok();
    p.setPaused(true);
    tracks = [{ type: 'AUDIO', index: 1 }, { type: 'AUDIO', index: 2 }];
    listener.onbufferingcomplete();
    mock.timers.tick(5000);
    assert.deepEqual(chosen, []);
    p.setPaused(false);
    assert.deepEqual(chosen, [1]);
});

test('a movie only ends if it got somewhere, even if the TV answers 0 at the end', () => {
    const p = createVodPlayer(options());
    time = 0;
    p.open('movie', 0);
    prepares[0].ok();
    pass(3);
    listener.onstreamcompleted();
    assert.equal(names().pop(), 'error');
    p.open('movie', 0);
    prepares[1].ok();
    time = 59000;
    p.position();
    time = 0;
    listener.onstreamcompleted();
    assert.equal(names().pop(), 'ended');
});

test('a movie cut while going back to the start did not end', () => {
    slowSeek = true;
    const p = createVodPlayer(options());
    p.open('movie', 0);
    prepares[0].ok();
    time = 57000;
    assert.equal(p.position(), 57000);
    p.seek(30000);
    p.seek(0);
    listener.onstreamcompleted();
    assert.equal(names().pop(), 'error');
});
