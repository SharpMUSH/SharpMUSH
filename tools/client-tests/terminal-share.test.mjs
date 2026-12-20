import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// The terminal sockets a browser's tabs share. terminal-share-worker.js holds one socket per character: the first
// tab opens it and greets the server, a later tab joins with the session's token frame and backlog, every tab's
// lines go out on it, and it closes once no tab holds it. terminal-share.js is the page's side.
const root = new URL('../../SharpMUSH.Client/wwwroot/js/', import.meta.url);
const workerSource = readFileSync(new URL('terminal-share-worker.js', root), 'utf8');
const pageSource = readFileSync(new URL('terminal-share.js', root), 'utf8');
const pollsSource = readFileSync(new URL('shared-polls.js', root), 'utf8');

// Objects made in the scripts' own contexts: compared by what they hold.
const plain = v => JSON.parse(JSON.stringify(v));

const token = t => JSON.stringify({ type: 'resumeToken', token: t });
const seq = (n, data) => JSON.stringify({ type: 'seq', seq: n, data });

function clock() {
    let now = 0;
    let next = 1;
    const timers = new Map();
    return {
        now: () => now,
        setTimeout: (fn, ms) => { const id = next++; timers.set(id, { fn, at: now + ms }); return id; },
        clearTimeout: id => timers.delete(id),
        setInterval: (fn, ms) => { const id = next++; timers.set(id, { fn, at: now + ms, every: ms }); return id; },
        advance(ms) {
            now += ms;
            for (const [id, timer] of [...timers]) {
                if (timer.at > now || !timers.has(id)) continue;
                if (timer.every) timer.at = now + timer.every; else timers.delete(id);
                timer.fn();
            }
        }
    };
}

function worker({ fetch } = {}) {
    const time = clock();
    const sockets = [];
    class FakeWebSocket {
        constructor(url) { this.url = url; this.readyState = 0; this.sent = []; this.closedWith = null; sockets.push(this); }
        send(text) { this.sent.push(text); }
        close(code) { this.closedWith = code; this.readyState = 3; queueMicrotask(() => this.onclose?.({})); }
        open() { this.readyState = 1; this.onopen?.(); }
        receive(text) { this.onmessage?.({ data: text }); }
        drop() { this.readyState = 3; this.onclose?.({}); }
    }
    const self = {};
    const context = vm.createContext({
        self, WebSocket: FakeWebSocket, JSON, Date: { now: time.now }, Object, Map,
        setTimeout: time.setTimeout, clearTimeout: time.clearTimeout, setInterval: time.setInterval,
        clearInterval: time.clearTimeout, Promise, fetch
    });
    context.importScripts = name => {
        assert.equal(name, 'shared-polls.js');
        vm.runInContext(pollsSource, context);
    };
    vm.runInContext(workerSource, context);
    const tab = () => {
        const heard = [];
        const port = { onmessage: null, start() {}, postMessage: m => heard.push(m) };
        self.onconnect({ ports: [port] });
        return { heard, say: m => port.onmessage({ data: m }), last: op => heard.filter(m => m.op === op).at(-1) };
    };
    return { tab, sockets, time };
}

test('the first tab opens the socket and talks to the server through it', () => {
    const { tab, sockets } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    assert.equal(sockets.length, 1);
    sockets[0].open();
    assert.deepEqual(plain(a.last('opened')), { op: 'opened', id: 1, joined: false, token: null, holders: 1, backlog: [] });
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    sockets[0].receive(token('t1'));
    assert.deepEqual(plain(sockets[0].sent), ['{"type":"hello"}']);
    assert.equal(a.last('message').text, token('t1'));
});

test('a second tab joins the open socket with the token frame and the frames so far', () => {
    const { tab, sockets } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    sockets[0].receive(token('t1'));
    sockets[0].receive(seq(1, 'one'));
    sockets[0].receive('{"type":"reattached"}');
    sockets[0].receive(seq(2, 'two'));

    const b = tab();
    b.say({ op: 'attach', id: 7, key: 'k', url: 'ws://game/ws' });

    assert.equal(sockets.length, 1, 'no second socket');
    const opened = b.last('opened');
    assert.equal(opened.joined, true);
    assert.equal(opened.token, 't1');
    assert.equal(opened.holders, 2);
    assert.deepEqual(plain(opened.backlog), [token('t1'), seq(1, 'one'), seq(2, 'two')]);
    assert.equal(a.last('holders').count, 2);

    sockets[0].receive(seq(3, 'three'));
    assert.equal(a.last('message').text, seq(3, 'three'));
    assert.equal(b.last('message').text, seq(3, 'three'));
    b.say({ op: 'send', id: 7, text: 'say from b' });
    assert.equal(sockets[0].sent.at(-1), 'say from b');
});

test('a tab joining before the first frame has gone waits for it', () => {
    const { tab, sockets } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    const b = tab();
    b.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    assert.equal(b.last('opened'), undefined, 'nothing may reach the server ahead of the first frame');
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    assert.equal(b.last('opened').joined, true);
});

test('the socket stays while a tab holds it and closes when the last lets go', () => {
    const { tab, sockets } = worker();
    const a = tab();
    const b = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    b.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });

    a.say({ op: 'detach', id: 1, linger: false });
    assert.equal(sockets[0].closedWith, null);
    assert.equal(b.last('holders').count, 1);

    b.say({ op: 'detach', id: 1, linger: false });
    assert.equal(sockets[0].closedWith, 1000);
});

test('a page going away keeps the socket a little while for a reload to come back to', () => {
    const { tab, sockets, time } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    a.say({ op: 'detach', id: 1, linger: true });
    time.advance(5000);
    assert.equal(sockets[0].closedWith, null);

    const reloaded = tab();
    reloaded.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    assert.equal(reloaded.last('opened').joined, true);
    time.advance(20000);
    assert.equal(sockets[0].closedWith, null, 'the reloaded page holds it now');
});

test('a socket that drops tells every tab, and the next attach opens a new one', () => {
    const { tab, sockets } = worker();
    const a = tab();
    const b = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    b.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });

    sockets[0].drop();
    assert.equal(a.last('closed').op, 'closed');
    assert.equal(b.last('closed').op, 'closed');

    b.say({ op: 'attach', id: 2, key: 'k', url: 'ws://game/ws' });
    assert.equal(sockets.length, 2);
});

test('an opener that goes before its first frame closes the socket, and the waiting tab hears it failed', async () => {
    const { tab, sockets } = worker();
    const a = tab();
    const b = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    b.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    a.say({ op: 'detach', id: 1, linger: false });
    await new Promise(resolve => setImmediate(resolve));
    assert.equal(b.last('failed').op, 'failed');
});

test('a tab that stops pinging is let go', () => {
    const { tab, sockets, time } = worker();
    const a = tab();
    const b = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    b.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    for (let i = 0; i < 6; i++) { time.advance(5000); a.say({ op: 'ping' }); }
    assert.equal(a.last('holders').count, 1, 'b went silent');
});

test('a tab let go while its page was frozen hears its socket closed, and a send from it is answered closed', () => {
    const { tab, sockets, time } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    // The phone went to another app: the page stops pinging, and the worker lets go of its hold.
    time.advance(30000);
    assert.equal(a.last('closed')?.id, 1, 'told when it was let go, so the page reconnects when it wakes');
    const before = a.heard.length;
    a.say({ op: 'send', id: 1, text: '{"type":"line","text":"say hi"}' });
    assert.deepEqual(plain(a.heard.slice(before)), [{ op: 'closed', id: 1 }], 'a line for a hold it no longer has is not lost in silence');
});

test('a tab that finds the socket dead drops it for every tab, and the next attach opens a new one', () => {
    const { tab, sockets } = worker();
    const a = tab();
    const b = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    b.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });

    a.say({ op: 'drop', id: 1 });
    assert.equal(a.last('closed').op, 'closed');
    assert.equal(b.last('closed').op, 'closed');
    assert.equal(sockets[0].closedWith, 4000);

    a.say({ op: 'attach', id: 2, key: 'k', url: 'ws://game/ws' });
    assert.equal(sockets.length, 2, 'not joined to the dead socket');
});

test('a tab that comes to the front tells the others holding its socket, which hear how many are in front', () => {
    const { tab, sockets } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'ann', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    const b = tab();
    b.say({ op: 'attach', id: 2, key: 'ann', url: 'ws://game/ws' });
    const c = tab();
    c.say({ op: 'attach', id: 3, key: 'bea', url: 'ws://game/ws' });

    b.say({ op: 'front', id: 2, front: true });

    assert.equal(a.heard.filter(m => m.op === 'seen').length, 1, 'what a marked was seen in b');
    assert.equal(a.last('fronts').count, 1);
    assert.equal(b.last('fronts').count, 0, 'a tab does not count itself');
    assert.equal(c.heard.filter(m => m.op === 'seen' || m.op === 'fronts').length, 0, 'another character is another place');

    b.say({ op: 'front', id: 2, front: true });
    assert.equal(a.heard.filter(m => m.op === 'seen').length, 1, 'staying in front is not coming to it again');

    b.say({ op: 'front', id: 2, front: false });
    assert.equal(a.last('fronts').count, 0);

    b.say({ op: 'front', id: 2, front: true });
    b.say({ op: 'detach', id: 2, linger: false });
    assert.equal(a.last('fronts').count, 0, 'a tab that let go is in front of nothing');
});

test('one tab alerts for each frame: one in front, else the one holding longest', () => {
    const { tab, sockets } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    const b = tab();
    b.say({ op: 'attach', id: 2, key: 'k', url: 'ws://game/ws' });
    const heard = () => [a.last('message').heard, b.last('message').heard];

    sockets[0].receive(seq(1, 'one'));
    assert.deepEqual(heard(), [false, true], 'neither in front: the opener');

    b.say({ op: 'front', id: 2, front: true });
    sockets[0].receive(seq(2, 'two'));
    assert.deepEqual(heard(), [true, false], 'the tab in front');

    b.say({ op: 'front', id: 2, front: false });
    a.say({ op: 'detach', id: 1, linger: false });
    sockets[0].receive(seq(3, 'three'));
    assert.equal(b.last('message').heard, false, 'the tab left');
});

test('a joining tab hears which backlog frames a tab alerted for, and alerts for those that came while none held the socket', () => {
    const { tab, sockets } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    sockets[0].receive(token('t1'));
    sockets[0].receive(seq(1, 'one'));
    // A reload: the page goes, the socket lingers, and a page arrives meanwhile.
    a.say({ op: 'detach', id: 1, linger: true });
    sockets[0].receive(seq(2, 'two'));

    const b = tab();
    b.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    const opened = b.last('opened');
    assert.deepEqual(plain(opened.backlog), [token('t1'), seq(1, 'one'), seq(2, 'two')]);
    assert.deepEqual(plain(opened.heard), [true, true, false]);

    const c = tab();
    c.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    assert.deepEqual(plain(c.last('opened').heard), [true, true, true], 'b alerted for it');
});

// A fetch the test answers: each call waits until answer(status, body).
function server() {
    const asked = [];
    const fetch = (url, init) => new Promise(resolve => asked.push({
        url, auth: init.headers.Authorization ?? null,
        answer: (status, body) => resolve({ status, text: () => Promise.resolve(body) })
    }));
    return { asked, fetch };
}

const settle = () => new Promise(resolve => setImmediate(resolve));

test('the worker reads a watched route once for every tab watching it, and hands each the answer', async () => {
    const game = server();
    const { tab, time } = worker({ fetch: game.fetch });
    const a = tab();
    const b = tab();
    a.say({ op: 'watch', id: 1, key: 'ann', url: 'https://game/http/online', every: 30000, token: 'ta' });
    b.say({ op: 'watch', id: 4, key: 'ann', url: 'https://game/http/online', every: 30000, token: 'tb' });
    assert.equal(game.asked.length, 1, 'b waits for the read a started');
    game.asked[0].answer(200, '[1]');
    await settle();
    assert.deepEqual(plain(a.last('polled')), { op: 'polled', id: 1, status: 200, body: '[1]' });
    assert.deepEqual(plain(b.last('polled')), { op: 'polled', id: 4, status: 200, body: '[1]' });

    // The tabs ping while they live, as a page does.
    const live = ms => { for (let t = 0; t < ms; t += 5000) { a.say({ op: 'ping' }); b.say({ op: 'ping' }); time.advance(5000); } };
    live(30000);
    assert.equal(game.asked.length, 2, 'one read on the timer for both');
    live(30000);
    assert.equal(game.asked.length, 2, 'a tick while a read is under way leaves it to finish');
    game.asked[1].answer(200, '[2]');
    await settle();
    assert.equal(a.last('polled').body, '[2]');
    assert.equal(b.last('polled').body, '[2]');

    const c = tab();
    c.say({ op: 'watch', id: 2, key: 'bea', url: 'https://game/http/online', every: 30000, token: 'tc' });
    assert.equal(game.asked.length, 3, 'another character is another read');
});

test('a tab that watches later is answered from the last read while it is fresh, and a refresh reads for everyone', async () => {
    const game = server();
    const { tab, time } = worker({ fetch: game.fetch });
    const a = tab();
    a.say({ op: 'watch', id: 1, key: 'ann', url: 'u', every: 60000, token: 'ta' });
    game.asked[0].answer(200, '{"count":3}');
    await settle();

    time.advance(10000);
    const b = tab();
    b.say({ op: 'watch', id: 1, key: 'ann', url: 'u', every: 60000, token: 'tb' });
    assert.equal(game.asked.length, 1);
    assert.equal(b.last('polled').body, '{"count":3}');

    b.say({ op: 'refresh', id: 1, token: 'tb', within: 60000 });
    assert.equal(game.asked.length, 1, 'an answer within the minute will do');
    b.say({ op: 'refresh', id: 1, token: 'tb', within: 0 });
    assert.equal(game.asked.length, 2);
    assert.equal(game.asked[1].auth, 'Bearer tb', 'with the token given last');
    game.asked[1].answer(200, '{"count":0}');
    await settle();
    assert.equal(a.last('polled').body, '{"count":0}', 'a hears what b asked for');
});

test('a token the server refuses is tried with another watching tab\'s before the refusal is passed on', async () => {
    const game = server();
    const { tab } = worker({ fetch: game.fetch });
    const a = tab();
    const b = tab();
    a.say({ op: 'watch', id: 1, key: 'ann', url: 'u', every: 0, token: 'ta' });
    game.asked[0].answer(200, 'x');
    await settle();
    b.say({ op: 'refresh', id: 1, token: null, within: 0 });
    b.say({ op: 'watch', id: 1, key: 'ann', url: 'u', every: 0, token: 'tb' });
    b.say({ op: 'refresh', id: 1, token: 'tb', within: 0 });
    assert.equal(game.asked[1].auth, 'Bearer tb');
    game.asked[1].answer(401, '');
    await settle();
    assert.equal(game.asked[2].auth, 'Bearer ta');
    game.asked[2].answer(200, 'y');
    await settle();
    assert.equal(b.last('polled').status, 200);
});

test('the timer stops once no tab watches, and a page let go of is told to watch again', async () => {
    const game = server();
    const { tab, time } = worker({ fetch: game.fetch });
    const a = tab();
    a.say({ op: 'watch', id: 1, key: 'ann', url: 'u', every: 1000, token: 't' });
    game.asked[0].answer(200, 'x');
    await settle();
    a.say({ op: 'unwatch', id: 1 });
    time.advance(5000);
    assert.equal(game.asked.length, 1);

    const b = tab();
    b.say({ op: 'watch', id: 2, key: 'ann', url: 'u', every: 1000, token: 't' });
    time.advance(20000);
    assert.ok(b.heard.some(m => m.op === 'forgotten'), 'a page that stopped pinging hears it on waking');
});

test('a pong is passed to the tabs but kept out of the backlog', () => {
    const { tab, sockets } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    sockets[0].receive(token('t1'));
    sockets[0].receive('{"type":"pong","id":"1"}');
    assert.equal(a.last('message').text, '{"type":"pong","id":"1"}');

    const b = tab();
    b.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    assert.deepEqual(plain(b.last('opened').backlog), [token('t1')]);
});

test('the backlog keeps the latest thousand frames', () => {
    const { tab, sockets } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    sockets[0].open();
    a.say({ op: 'send', id: 1, text: '{"type":"hello"}' });
    for (let n = 1; n <= 1200; n++) sockets[0].receive(seq(n, 'x'));
    const b = tab();
    b.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    const backlog = b.last('opened').backlog;
    assert.equal(backlog.length, 1000);
    assert.equal(backlog[0], seq(201, 'x'));
});

function page({ shared = true, time = null } = {}) {
    const posted = [];
    const sockets = [];
    // Each worker the page makes gets a port of its own; posted holds what the page sent to any of them.
    const ports = [];
    class PageWebSocket {
        constructor(url) { this.url = url; this.readyState = 0; this.sent = []; this.closedWith = null; sockets.push(this); }
        send(text) { this.sent.push(text); }
        close(code) { this.closedWith = code; this.readyState = 3; this.onclose?.({}); }
        open() { this.readyState = 1; this.onopen?.(); }
        receive(text) { this.onmessage?.({ data: text }); }
    }
    const makePort = () => {
        const port = { onmessage: null, posted: [], start() {}, postMessage: m => { port.posted.push(m); posted.push(m); } };
        ports.push(port);
        return port;
    };
    const window = {
        setTimeout: time ? time.setTimeout : setTimeout,
        clearTimeout: time ? time.clearTimeout : clearTimeout,
        setInterval: () => 0, clearInterval: () => {},
        addEventListener: () => {},
        SharedWorker: shared ? function () { this.port = makePort(); } : undefined
    };
    const document = { baseURI: 'http://portal.test/' };
    vm.runInContext(pageSource, vm.createContext({ window, document, URL, Promise, Object, WebSocket: PageWebSocket }));
    // From the newest worker, unless another is named.
    const answer = (message, port = ports.at(-1)) => port.onmessage({ data: message });
    return { api: window.SharpMUSH.SharedTerminal, window, posted, answer, sockets, ports };
}

function dotnet() {
    const calls = [];
    return { calls, invokeMethodAsync: (method, ...args) => { calls.push([method, ...args]); return Promise.resolve(); } };
}

test('without a shared worker the page holds a socket for the tab alone, and frames and closing go through it', async () => {
    const { api, sockets } = page({ shared: false });
    const net = dotnet();
    const attaching = api.attach('k', 'ws://game/ws', net, 't');
    sockets[0].open();
    const attached = await attaching;
    assert.deepEqual(plain(attached), { id: attached.id, opened: true, joined: false, token: null, holders: 1, backlog: [], heard: [] });
    api.start(attached.id);
    api.send(attached.id, '{"type":"hello"}');
    sockets[0].receive(token('t1'));
    assert.deepEqual(plain(sockets[0].sent), ['{"type":"hello"}']);
    assert.deepEqual(net.calls, [['Message', token('t1'), false]]);
    sockets[0].close(1006);
    assert.deepEqual(net.calls.at(-1), ['Closed']);
});

test('a send on the page\'s own socket while it is closing fails, so the C# side keeps the line', async () => {
    const { api, sockets } = page({ shared: false });
    const net = dotnet();
    const attaching = api.attach('k', 'ws://game/ws', net, 't');
    sockets[0].open();
    const attached = await attaching;
    api.start(attached.id);
    sockets[0].readyState = 2;
    assert.throws(() => api.send(attached.id, 'look'));
    assert.deepEqual(plain(sockets[0].sent), []);
    assert.deepEqual(net.calls.at(-1), ['Closed']);
});

test('a connection with no key gets a socket of its own even beside a shared worker', async () => {
    const { api, posted, sockets } = page();
    api.attach(null, 'ws://game/ws', dotnet(), 't');
    assert.equal(sockets.length, 1);
    assert.deepEqual(posted.filter(m => m.op === 'attach'), [], 'the worker is not asked');
});

test('a socket of its own given up while it is still opening is closed, so the next one is not held behind it', async () => {
    const { api, sockets } = page({ shared: false });
    const stuck = api.attach('k', 'ws://game/ws', dotnet(), 'first');
    api.abandon('first');
    assert.equal((await stuck).opened, false);
    assert.equal(sockets[0].readyState, 3);
    const next = api.attach('k', 'ws://game/ws', dotnet(), 'second');
    sockets[1].open();
    assert.equal((await next).opened, true);
});

test('live frames wait for start, behind the backlog the C# side queues', async () => {
    const { api, posted, answer } = page();
    const net = dotnet();
    const attaching = api.attach('k', 'ws://game/ws', net);
    const id = posted[0].id;
    answer({ op: 'opened', id, joined: true, token: 't1', holders: 2, backlog: [token('t1')] });
    const attached = await attaching;
    assert.deepEqual(plain(attached), { id, opened: true, joined: true, token: 't1', holders: 2, backlog: [token('t1')], heard: [] });

    answer({ op: 'message', id, text: seq(5, 'five'), heard: true });
    assert.deepEqual(net.calls, [], 'held until start');
    api.start(id);
    assert.deepEqual(net.calls, [['Message', seq(5, 'five'), true]], 'with whether another tab alerts for it');

    answer({ op: 'holders', id, count: 1 });
    answer({ op: 'closed', id });
    assert.deepEqual(net.calls.slice(1), [['Holders', 1], ['Closed']]);
});

test('a socket that could not open is answered as failed and let go', async () => {
    const { api, posted, answer } = page();
    const attaching = api.attach('k', 'ws://game/ws', dotnet());
    answer({ op: 'failed', id: posted[0].id });
    assert.equal((await attaching).opened, false);
    assert.deepEqual(plain(posted.at(-1)), { op: 'detach', id: posted[0].id, linger: false });
});

test('an attach the C# side gave up on fails and lets go, so a socket still opening is not joined', async () => {
    const { api, posted } = page();
    const stuck = api.attach('k', 'ws://game/ws', dotnet(), 'first');
    const other = api.attach('k', 'ws://game/ws', dotnet(), 'second');
    api.abandon('first');
    assert.equal((await stuck).opened, false);
    assert.deepEqual(plain(posted.at(-1)), { op: 'detach', id: posted[0].id, linger: false });
    assert.equal(posted.filter(m => m.op === 'detach').length, 1, 'another socket\'s attach is left alone');
    void other;
});

test('an attach that opened just as the C# side gave up is let go, since no one will start it', async () => {
    const { api, posted, answer } = page();
    const late = api.attach('k', 'ws://game/ws', dotnet(), 'first');
    const id = posted[0].id;
    answer({ op: 'opened', id, joined: false, token: null, holders: 1, backlog: [] });
    assert.equal((await late).opened, true);
    api.abandon('first');
    assert.deepEqual(plain(posted.at(-1)), { op: 'detach', id, linger: false });
});

test('abandoning leaves a started attachment alone', async () => {
    const { api, posted, answer } = page();
    const attaching = api.attach('k', 'ws://game/ws', dotnet(), 'first');
    const id = posted[0].id;
    answer({ op: 'opened', id, joined: false, token: null, holders: 1, backlog: [] });
    await attaching;
    api.start(id);
    api.abandon('first');
    assert.equal(posted.filter(m => m.op === 'detach').length, 0);
});

test('the opener letting go while its socket is still opening closes it, and the next attach opens a new one', async () => {
    const { tab, sockets } = worker();
    const a = tab();
    a.say({ op: 'attach', id: 1, key: 'k', url: 'ws://game/ws' });
    a.say({ op: 'detach', id: 1, linger: false });
    await Promise.resolve();
    assert.equal(sockets[0].readyState, 3);
    a.say({ op: 'attach', id: 2, key: 'k', url: 'ws://game/ws' });
    assert.equal(sockets.length, 2);
});

test('a joined tab says whether it is in front, clears its mark when another holder comes to the front, and knows when one is', async () => {
    const { api, window, posted, answer } = page();
    let cleared = 0;
    window.SharpMUSH.TabBadge = { inFront: () => false, clear: () => { cleared++; } };
    const attaching = api.attach('ann', 'ws://game/ws', dotnet(), 't');
    const id = posted.find(m => m.op === 'attach').id;
    answer({ op: 'opened', id, joined: true, token: 't1', holders: 2, backlog: [] });
    await attaching;

    assert.deepEqual(plain(posted.at(-1)), { op: 'front', id, front: false });
    assert.equal(api.seenElsewhere(), false);

    answer({ op: 'seen', id });
    answer({ op: 'fronts', id, count: 1 });
    assert.equal(cleared, 1);
    assert.equal(api.seenElsewhere(), true);

    api.front(true);
    assert.deepEqual(plain(posted.at(-1)), { op: 'front', id, front: true });

    api.detach(id, false);
    answer({ op: 'seen', id });
    assert.equal(cleared, 1, 'a hold let go of clears nothing');
});

test('a worker answers a ping with a pong', () => {
    const { tab } = worker();
    const a = tab();
    a.say({ op: 'ping' });
    assert.equal(a.last('pong').op, 'pong');
});

test('an attach to a worker that stopped answering is asked again of a new worker', async () => {
    const time = clock();
    const { api, ports, answer } = page({ time });
    const net = dotnet();
    const attaching = api.attach('k', 'ws://game/ws', net, 't');
    const id = ports[0].posted.find(m => m.op === 'attach').id;
    assert.ok(ports[0].posted.some(m => m.op === 'ping'), 'the worker is asked to answer');

    time.advance(2000);
    assert.equal(ports.length, 2, 'a new worker');
    assert.deepEqual(plain(ports[0].posted.filter(m => m.op === 'detach')), [{ op: 'detach', id, linger: false }]);
    assert.deepEqual(plain(ports[1].posted.find(m => m.op === 'attach')), { op: 'attach', id, key: 'k', url: 'ws://game/ws' });

    answer({ op: 'pong' });
    answer({ op: 'opened', id, joined: false, token: null, holders: 1, backlog: [] });
    assert.equal((await attaching).opened, true);
    assert.deepEqual(plain(ports[1].posted.at(-1)), { op: 'front', id, front: false }, 'told to the worker that answered');

    answer({ op: 'message', id, text: 'late' }, ports[0]);
    api.start(id);
    assert.deepEqual(net.calls, [], 'nothing from the worker let go of');
});

test('a worker that answers keeps its attach', async () => {
    const time = clock();
    const { api, ports, answer } = page({ time });
    api.attach('k', 'ws://game/ws', dotnet(), 't');
    answer({ op: 'pong' });
    time.advance(5000);
    assert.equal(ports.length, 1);
});

test('when the new worker does not answer either, the tab opens a socket of its own', async () => {
    const time = clock();
    const { api, ports, sockets } = page({ time });
    const attaching = api.attach('k', 'ws://game/ws', dotnet(), 't');
    time.advance(2000);
    time.advance(2000);
    assert.equal(ports.length, 2);
    assert.equal(sockets.length, 1, 'a socket of the tab\'s own');
    sockets[0].open();
    assert.equal((await attaching).opened, true);

    api.attach('k2', 'ws://game/ws', dotnet(), 'u');
    assert.equal(sockets.length, 2, 'and the next attach keeps to the tab too');
});

test('a started socket on a worker that went is closed for the C# side, which connects again', async () => {
    const time = clock();
    const { api, ports, answer } = page({ time });
    const net = dotnet();
    const first = api.attach('k', 'ws://game/ws', net, 't');
    const id = ports[0].posted.find(m => m.op === 'attach').id;
    answer({ op: 'pong' });
    answer({ op: 'opened', id, joined: false, token: null, holders: 1, backlog: [] });
    await first;
    api.start(id);

    // The browser ended the worker while the page was away: the next attach finds it silent.
    api.attach('k2', 'ws://game/ws', dotnet(), 'u');
    time.advance(2000);
    assert.deepEqual(net.calls, [['Closed']]);
});
