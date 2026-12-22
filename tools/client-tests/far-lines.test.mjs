import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// Heavy terminal lines emptied far from the view and filled near it (far-lines.js).
const source = readFileSync(new URL('../../SharpMUSH.Client/wwwroot/js/far-lines.js', import.meta.url), 'utf8');

function line(name, { emptied = false, height = 660, images = [] } = {}) {
    const attributes = { 'data-heavy': name, ...(emptied ? { 'data-emptied': '' } : {}) };
    return {
        nodeType: 1, isConnected: true,
        hasAttribute: (a) => a in attributes, getAttribute: (a) => attributes[a] ?? null,
        contains: () => false, closest: () => null,
        querySelectorAll: (q) => q === 'img' ? images : [],
        getBoundingClientRect: () => ({ height }),
    };
}

function page(lines, selection = null) {
    const calls = [];
    const output = { nodeType: 1, clientHeight: 700, hasAttribute: () => false, closest: () => null, querySelectorAll: () => lines };
    const watched = new Set();
    let cross, drawn;
    const context = {
        window: { getSelection: () => selection },
        document: { activeElement: null, getElementById: () => output },
        IntersectionObserver: class {
            constructor(callback, options) { cross = callback; this.options = options; assert.equal(options.root, output); }
            observe(l) { watched.add(l); }
            unobserve(l) { watched.delete(l); }
            disconnect() { watched.clear(); }
        },
        MutationObserver: class { constructor(callback) { drawn = callback; } observe() { } disconnect() { } },
    };
    vm.runInNewContext(source, context);
    const handle = context.window.SharpMUSH.FarLines.watch('out', { invokeMethodAsync: (name, changes) => calls.push([name, JSON.parse(JSON.stringify(changes))]) });
    return { calls, output, watched, handle, drawn: (r) => drawn(r), cross: (...entries) => cross(entries.map(([target, isIntersecting]) => ({ target, isIntersecting }))) };
}

test('lines that crossed go to .NET in one call, with the height an emptied one keeps', () => {
    const far = line('1:0'), back = line('1:2', { emptied: true });
    const p = page([far, back]);
    p.cross([far, false], [back, true]);
    assert.deepEqual(p.calls, [['MoveFarLines', [{ line: '1:0', height: 660 }, { line: '1:2', height: 0 }]]]);
});

test('a line already as it should be is left alone', () => {
    const near = line('1:0'), far = line('1:1', { emptied: true });
    const p = page([near, far]);
    p.cross([near, true], [far, false]);
    assert.deepEqual(p.calls, []);
});

test('nothing is emptied while the output is hidden', () => {
    const far = line('1:0');
    const p = page([far]);
    p.output.clientHeight = 0;
    p.cross([far, false]);
    assert.deepEqual(p.calls, []);
});

test('a line with the selection in it, or a picture whose size is not known yet, stays', () => {
    const selected = line('1:0');
    const p = page([selected], { isCollapsed: false, containsNode: (n) => n === selected });
    p.cross([selected, false]);
    const loading = line('1:1', { images: [{ complete: false, hasAttribute: () => false }] });
    const q = page([loading]);
    q.cross([loading, false]);
    assert.deepEqual([...p.calls, ...q.calls], []);
});

test('a line drawn later is watched, one taken away is not, and disposing lets go of all', () => {
    const first = line('1:0'), next = line('1:0', { emptied: true });
    const p = page([first]);
    p.drawn([{ removedNodes: [first], addedNodes: [next, { nodeType: 3 }] }]);
    assert.deepEqual([...p.watched], [next]);
    p.handle.dispose();
    assert.equal(p.watched.size, 0);
});
