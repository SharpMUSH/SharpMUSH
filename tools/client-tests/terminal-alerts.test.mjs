import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// Play's alert sounds and notifications (terminal-alerts.js). A burst plays one sound; a notification shows only
// while the tab is not in front, and only once the browser allows it.
const root = new URL('../../SharpMUSH.Client/wwwroot/', import.meta.url);

function boot({ permission = 'granted', visible = 'hidden', focused = false, now = () => 0, audio = true, audioState = 'running', resumes = false, files = {} } = {}) {
    const notes = [];
    const fetched = [];
    const started = [];
    const peaks = [];
    const shown = [];
    class FakeAudioContext {
        constructor() { this.state = audioState; this.currentTime = 0; this.destination = {}; }
        createOscillator() {
            return {
                type: '', frequency: { setValueAtTime: f => notes.push(f), exponentialRampToValueAtTime() { } },
                connect: n => n, start() { }, stop() { }
            };
        }
        createGain() {
            return { gain: { setValueAtTime() { }, exponentialRampToValueAtTime: v => peaks.push(v) }, connect: n => n };
        }
        createBufferSource() {
            return { buffer: null, connect: n => n, start() { started.push(this.buffer); } };
        }
        decodeAudioData(bytes) { return Promise.resolve({ decoded: bytes }); }
        resume() {
            if (!resumes) return Promise.reject(new Error('not allowed yet'));
            this.state = 'running';
            return Promise.resolve();
        }
    }
    class FakeNotification {
        constructor(title, options) { this.title = title; this.options = options; shown.push(this); }
        close() { }
        static requestPermission() { FakeNotification.permission = 'granted'; return Promise.resolve('granted'); }
    }
    FakeNotification.permission = permission;
    const window = { Notification: FakeNotification, focus() { } };
    if (audio) window.AudioContext = FakeAudioContext;
    const document = { visibilityState: visible, hasFocus: () => focused };
    // A fetch that answers from files (an address to its bytes); any other address is a 404.
    const fetch = url => {
        fetched.push(url);
        return Promise.resolve(url in files
            ? { ok: true, status: 200, arrayBuffer: () => Promise.resolve(files[url]) }
            : { ok: false, status: 404 });
    };
    const context = vm.createContext({ window, document, Date: { now }, Promise, fetch });
    vm.runInContext(readFileSync(new URL('js/terminal-alerts.js', root), 'utf8'), context);
    return { alerts: window.SharpMUSH.Alerts, notes, peaks, shown, FakeNotification, audioState, fetched, started };
}

test('a sound plays its notes', () => {
    const { alerts, notes } = boot();
    assert.equal(alerts.play('Chime'), true);
    assert.equal(notes.length, 2);
});

test('a sound waits for the browser to let the page play, rather than piling up', () => {
    const { alerts, notes, audioState } = boot({ audioState: 'suspended' });
    assert.equal(alerts.play('Chime'), false);
    assert.equal(alerts.play('Chime'), false);
    assert.equal(notes.length, 0);
    assert.ok(audioState);
});

test('an unknown sound or no Web Audio plays nothing', () => {
    assert.equal(boot().alerts.play('Siren'), false);
    assert.equal(boot({ audio: false }).alerts.play('Ping'), false);
});

test('a burst plays one sound, and the gap lets the next through', () => {
    let clock = 10_000;
    const { alerts, notes } = boot({ now: () => clock });
    assert.equal(alerts.play('Ping'), true);
    clock += 200;
    assert.equal(alerts.play('Ping'), false);
    clock += 1000;
    assert.equal(alerts.play('Ping'), true);
    assert.equal(notes.length, 2);
});

test('a preview plays however recently the last sound did', async () => {
    const { alerts } = boot({ now: () => 5000 });
    alerts.play('Ping');
    assert.equal(await alerts.preview('Knock'), true);
});

test('a preview wakes suspended audio and then plays', async () => {
    const { alerts, notes } = boot({ audioState: 'suspended', resumes: true });
    assert.equal(await alerts.preview('Ping'), true);
    assert.equal(notes.length, 1);
});

test('a preview the browser will not wake plays nothing', async () => {
    const { alerts, notes } = boot({ audioState: 'suspended' });
    assert.equal(await alerts.preview('Ping'), false);
    assert.equal(notes.length, 0);
});

test('a notification shows only while the tab is not in front', () => {
    const hidden = boot({ visible: 'hidden' });
    assert.equal(hidden.alerts.notify('Bob', 'Ann waves.', 'sharpmush-hl-r1'), true);
    assert.equal(hidden.shown[0].title, 'Bob');
    assert.equal(hidden.shown[0].options.body, 'Ann waves.');
    assert.equal(hidden.shown[0].options.tag, 'sharpmush-hl-r1');

    const front = boot({ visible: 'visible', focused: true });
    assert.equal(front.alerts.notify('Bob', 'Ann waves.', 't'), false);

    const unfocused = boot({ visible: 'visible', focused: false });
    assert.equal(unfocused.alerts.notify('Bob', 'Ann waves.', 't'), true);
});

test('a notification needs the browser\'s permission', () => {
    for (const permission of ['default', 'denied']) {
        const { alerts, shown } = boot({ permission });
        assert.equal(alerts.notify('Bob', 'Ann waves.', 't'), false);
        assert.equal(shown.length, 0);
        assert.equal(alerts.permission(), permission);
    }
});

test('asking for permission answers what the browser decided', async () => {
    const { alerts } = boot({ permission: 'default' });
    assert.equal(await alerts.requestPermission(), 'granted');
    assert.equal(alerts.permission(), 'granted');
});

test('without notifications the page says so', async () => {
    const { alerts } = boot();
    const bare = vm.createContext({ window: {}, document: { visibilityState: 'hidden' }, Date, Promise });
    vm.runInContext(readFileSync(new URL('js/terminal-alerts.js', root), 'utf8'), bare);
    assert.equal(bare.window.SharpMUSH.Alerts.permission(), 'unsupported');
    assert.equal(await bare.window.SharpMUSH.Alerts.requestPermission(), 'unsupported');
    assert.equal(bare.window.SharpMUSH.Alerts.notify('a', 'b', 'c'), false);
    assert.ok(alerts);
});

test('every sound a setting can name plays', () => {
    for (const name of ['Chime', 'Ping', 'Knock', 'Bell', 'Pop', 'Rise', 'Chirp', 'Tweet', 'Warble']) {
        const { alerts, notes } = boot();
        assert.equal(alerts.play(name), true, name);
        assert.ok(notes.length > 0, name);
    }
});

test('the volume scales a sound, and zero plays nothing', () => {
    const full = boot();
    full.alerts.play('Ping', 100);
    const half = boot();
    half.alerts.play('Ping', 50);
    // Each note ramps up to its peak, then down to silence: the first ramp is the peak.
    assert.equal(half.peaks[0], full.peaks[0] / 2);

    const muted = boot();
    assert.equal(muted.alerts.play('Ping', 0), false);
    assert.equal(muted.alerts.cue('page', 'Ping', 1000, 0, false, false), false);
    assert.equal(muted.notes.length, 0);
});

test('a kind of line sounds once for a burst, and again once it has been quiet', () => {
    let clock = 10_000;
    const { alerts, notes } = boot({ now: () => clock });
    assert.equal(alerts.cue('activity', 'Ping', 5000, 60, false, true), true);
    // A steady stream, a line every two seconds, keeps it quiet: each line restarts the quiet time.
    for (let i = 0; i < 5; i++) {
        clock += 2000;
        assert.equal(alerts.cue('activity', 'Ping', 5000, 60, false, true), false);
    }
    clock += 5000;
    assert.equal(alerts.cue('activity', 'Ping', 5000, 60, false, true), true);
    assert.equal(notes.length, 2);
});

test('each kind keeps its own quiet time, so a page during a busy scene still sounds', () => {
    let clock = 10_000;
    const { alerts } = boot({ now: () => clock });
    assert.equal(alerts.cue('activity', 'Ping', 5000, 60, false, true), true);
    clock += 1000;
    assert.equal(alerts.cue('activity', 'Ping', 5000, 60, false, true), false);
    assert.equal(alerts.cue('page', 'Chime', 5000, 60, false, true), true);
});

test('two kinds at the same moment play one sound', () => {
    let clock = 10_000;
    const { alerts, notes } = boot({ now: () => clock });
    assert.equal(alerts.cue('page', 'Ping', 5000, 60, false, true), true);
    clock += 50;
    assert.equal(alerts.cue('channel', 'Knock', 5000, 60, false, true), false);
    assert.equal(notes.length, 1);
});

test('out of sight only: quiet while the character is shown in a tab in front', () => {
    let clock = 10_000;
    const front = boot({ visible: 'visible', focused: true, now: () => clock });
    assert.equal(front.alerts.cue('page', 'Ping', 5000, 60, true, true), false);
    // Lines seen do not start the quiet time: looking away, the next one sounds at once.
    front.alerts.cue('page', 'Ping', 5000, 60, true, true);
    clock += 100;
    assert.equal(front.alerts.cue('page', 'Ping', 5000, 60, true, false), true);

    const hidden = boot({ visible: 'hidden' });
    assert.equal(hidden.alerts.cue('page', 'Ping', 5000, 60, true, true), true);

    // Off, a line in sight sounds too.
    const anyway = boot({ visible: 'visible', focused: true });
    assert.equal(anyway.alerts.cue('page', 'Ping', 5000, 60, false, true), true);
});

test('a cue waits for the browser to let the page play', () => {
    const { alerts, notes } = boot({ audioState: 'suspended' });
    assert.equal(alerts.cue('page', 'Ping', 5000, 60, false, true), false);
    assert.equal(notes.length, 0);
});

const settle = () => new Promise(resolve => setImmediate(resolve));

test('a pack sound plays its file once fetched, and is fetched only once', async () => {
    let clock = 10_000;
    const { alerts, fetched, started } = boot({ now: () => clock, files: { '/api/wiki-assets/a1/knock.ogg': 'bytes' } });
    assert.equal(alerts.play('/api/wiki-assets/a1/knock.ogg', 60), true);
    await settle();
    assert.equal(started.length, 1);
    assert.deepEqual(started[0], { decoded: 'bytes' });
    clock += 5000;
    assert.equal(alerts.play('/api/wiki-assets/a1/knock.ogg', 60), true);
    await settle();
    assert.equal(started.length, 2);
    assert.deepEqual(fetched, ['/api/wiki-assets/a1/knock.ogg']);
});

test('a kind of line can play a pack sound', async () => {
    const { alerts, started } = boot({ now: () => 10_000, files: { '/s/a.mp3': 'a' } });
    assert.equal(alerts.cue('page', '/s/a.mp3', 5000, 60, false, false), true);
    await settle();
    assert.equal(started.length, 1);
});

test('another site\'s address plays nothing and is never fetched', () => {
    const { alerts, fetched } = boot();
    for (const name of ['//elsewhere.example/a.mp3', 'https://elsewhere.example/a.mp3', '/\\elsewhere.example/a.mp3', 'a.mp3'])
        assert.equal(alerts.play(name), false, name);
    assert.equal(alerts.cue('page', 'https://elsewhere.example/a.mp3', 0, 60, false, false), false);
    assert.deepEqual(fetched, []);
});

test('a pack sound that will not load plays nothing, and is tried again later', async () => {
    let clock = 10_000;
    const { alerts, fetched, started } = boot({ now: () => clock });
    alerts.play('/gone.ogg');
    await settle();
    clock += 5000;
    alerts.play('/gone.ogg');
    await settle();
    assert.equal(started.length, 0);
    assert.equal(fetched.length, 2);
});

test('a preview of a pack sound loads it first, then plays it at once', async () => {
    const { alerts, started } = boot({ now: () => 5000, files: { '/s/b.wav': 'b' } });
    assert.equal(await alerts.preview('/s/b.wav', 80), true);
    assert.equal(started.length, 1);
});

test('a pack sound that will not load plays the usual sound instead', async () => {
    const { alerts, notes, started } = boot({ now: () => 10_000 });
    assert.equal(alerts.cue('page', '/gone.ogg', 5000, 60, false, false, 'Ping'), true);
    await settle();
    assert.equal(started.length, 0);
    assert.deepEqual(notes, [1318.5]);
});

test('two sounds waiting on the same file start as one', async () => {
    let clock = 10_000;
    const { alerts, started } = boot({ now: () => clock, files: { '/s/a.mp3': 'a' } });
    assert.equal(alerts.cue('page', '/s/a.mp3', 5000, 60, false, false), true);
    clock += 1000;
    assert.equal(alerts.cue('channel', '/s/a.mp3', 5000, 60, false, false), true);
    await settle();
    assert.equal(started.length, 1);
});
