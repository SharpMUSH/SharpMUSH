import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// app-traffic.js: which applications this browser logs (localStorage), and how an entry reaches the console, with
// private values masked.
const source = readFileSync(new URL('../../SharpMUSH.Client/wwwroot/js/app-traffic.js', import.meta.url), 'utf8');

function load({ storageThrows = false } = {}) {
    const items = new Map();
    const localStorage = {
        getItem: key => { if (storageThrows) throw new Error('blocked'); return items.has(key) ? items.get(key) : null; },
        setItem: (key, value) => { if (storageThrows) throw new Error('blocked'); items.set(key, String(value)); },
        removeItem: key => items.delete(key)
    };
    const window = { localStorage, addEventListener() { } };
    vm.runInNewContext(source, { window, JSON, Object, Array, String });
    return { traffic: window.SharpMUSH.appTraffic, items };
}

function recorder() {
    const lines = [];
    let depth = 0;
    return {
        lines,
        groupCollapsed: (...args) => { lines.push({ depth, group: args }); depth++; },
        groupEnd: () => { depth--; },
        log: (...args) => lines.push({ depth, log: args })
    };
}

test('nothing is logged until it is turned on, and then only what was turned on', () => {
    const { traffic } = load();
    assert.equal(traffic.isOn('chargen'), false);
    traffic.on('Chargen');
    assert.equal(traffic.isOn('chargen'), true);
    assert.equal(traffic.isOn('jobs'), false);
    assert.deepEqual([...traffic.list()], ['chargen']);
    traffic.off('chargen');
    assert.equal(traffic.isOn('chargen'), false);
});

test('on() with no name logs every application, and off() with no name stops them all', () => {
    const { traffic, items } = load();
    traffic.on('jobs');
    traffic.on();
    assert.equal(traffic.isOn('anything'), true);
    traffic.off();
    assert.equal(traffic.isOn('jobs'), false);
    assert.equal(items.size, 0);
});

test('while every application is logged, turning one off stops that one only, and turning it on again resumes it', () => {
    const { traffic } = load();
    traffic.on();
    traffic.off('hall');
    assert.equal(traffic.isOn('hall'), false);
    assert.equal(traffic.isOn('jobs'), true);
    assert.deepEqual([...traffic.list()], ['*', '-hall']);
    traffic.on('hall');
    assert.equal(traffic.isOn('hall'), true);
    assert.deepEqual([...traffic.list()], ['*']);
});

test('a list a private field holds is masked value by value in the trace', () => {
    const { traffic } = load();
    const out = recorder();
    traffic.log({
        app: 'hall', channel: 'http', direction: 'out', title: 'POST /http/hall/submit · 200 · 3 ms',
        sent: '{"colours":["rose","violet"]}', privateKeys: ['colours'],
        trace: ['#8! json_query(%<body>,get,colours) => ["rose","violet"]']
    }, out);

    const traces = out.lines.filter(line => line.depth === 2).map(line => line.log[0]);
    assert.equal(traces[0], '#8! json_query(%<body>,get,colours) => ["•••• (private)","•••• (private)"]');
});

test('a heading carries no console directive or ANSI colour from what it names', () => {
    const { traffic } = load();
    const out = recorder();
    traffic.log({ app: 'dice', channel: 'bridge', direction: 'out', title: '%c\u001b[31mred%s' }, out);
    assert.equal(out.lines[0].group[0], '%cdice%c bridge → %%c[31mred%%s');
});

test('a browser that refuses storage logs nothing and does not throw', () => {
    const { traffic } = load({ storageThrows: true });
    traffic.on('chargen');
    assert.equal(traffic.isOn('chargen'), false);
    assert.deepEqual([...traffic.list()], []);
});

test('private values are masked wherever they appear', () => {
    const { traffic } = load();
    const masked = traffic.mask({
        passphrase: 'hunter2',
        name: 'Tamsin',
        fields: { passphrase: { value: 'hunter2', visible: true }, name: { value: 'Tamsin' } },
        pages: [{ elements: [{ kind: 'field', key: 'pin', private: true, default: '1234' }] }]
    }, ['passphrase']);
    assert.equal(masked.passphrase, '•••• (private)');
    assert.equal(masked.name, 'Tamsin');
    assert.equal(masked.fields.passphrase.value, '•••• (private)');
    assert.equal(masked.fields.passphrase.visible, true);
    assert.equal(masked.fields.name.value, 'Tamsin');
    assert.equal(masked.pages[0].elements[0].default, '•••• (private)');
    assert.equal(masked.pages[0].elements[0].key, 'pin');
});

test('an entry is one collapsed group: its note, what was sent and received as objects, and its trace', () => {
    const { traffic } = load();
    const out = recorder();
    traffic.log({
        app: 'chargen', channel: 'http', direction: 'out', title: 'POST /http/chargen/roll · 200 · 12 ms',
        sent: '{"passphrase":"x","strength":3}', received: 'not json', note: 'A note.',
        trace: ['#5! [add(1,2)] => 3', '#5] think 3'], traceTruncated: false, privateKeys: ['passphrase']
    }, out);

    assert.match(out.lines[0].group[0], /^%cchargen%c http → POST \/http\/chargen\/roll · 200 · 12 ms$/);
    assert.deepEqual(out.lines[1].log, ['A note.']);
    assert.equal(out.lines[2].log[0], 'Sent');
    assert.equal(out.lines[2].log[1].passphrase, '•••• (private)');
    assert.equal(out.lines[2].log[1].strength, 3);
    assert.deepEqual(out.lines[3].log, ['Received', 'not json']);
    assert.match(out.lines[4].group[0], /^Softcode trace \(2 lines\)$/);
    assert.deepEqual(out.lines[5].log, ['#5! [add(1,2)] => 3\n#5] think 3']);
    assert.equal(out.lines[5].depth, 2);
});

test('a failed exchange is marked in red', () => {
    const { traffic } = load();
    const out = recorder();
    traffic.log({ app: 'map', channel: 'bridge', direction: 'drop', title: 'topology', problem: true }, out);
    assert.match(out.lines[0].group[0], /bridge ✕ topology$/);
    assert.match(out.lines[0].group[2], /c62828/);
});

test('a trace line that repeats a private value shows it masked, in that exchange and the ones after', () => {
    const { traffic } = load();
    const out = recorder();
    traffic.log({
        app: 'hall', channel: 'http', direction: 'out', title: 'POST /http/hall/submit · 200 · 3 ms',
        sent: '{"name":"Ilsa","passphrase":"open \\"sesame\\""}',
        trace: ['#8! %<body> => {"name":"Ilsa","passphrase":"open \\"sesame\\""}'], privateKeys: ['passphrase']
    }, out);
    traffic.log({
        app: 'hall', channel: 'http', direction: 'out', title: 'GET /http/hall/data · 200 · 2 ms',
        trace: ['#8! setq(p,open "sesame") => '], privateKeys: ['passphrase']
    }, out);
    traffic.log({
        app: 'other', channel: 'http', direction: 'out', title: 'GET /http/other · 200 · 2 ms',
        trace: ['#9! open "sesame"'], privateKeys: []
    }, out);

    const traces = out.lines.filter(line => line.depth === 2).map(line => line.log[0]);
    assert.equal(traces[0], '#8! %<body> => {"name":"Ilsa","passphrase":"•••• (private)"}');
    assert.equal(traces[1], '#8! setq(p,•••• (private)) => ');
    assert.equal(traces[2], '#9! open "sesame"');
});
