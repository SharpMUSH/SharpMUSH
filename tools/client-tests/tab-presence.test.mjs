import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// Which characters this browser's other tabs play (tab-presence.js): each tab answers for its own over a
// BroadcastChannel, and a tab asking hears back within a short wait or takes it that no other tab plays it.
const source = readFileSync(new URL('../../SharpMUSH.Client/wwwroot/js/tab-presence.js', import.meta.url), 'utf8');

function browser() {
    const channels = [];
    class FakeChannel {
        constructor(name) { this.name = name; this.onmessage = null; channels.push(this); }
        postMessage(data) {
            for (const other of channels) {
                if (other !== this && other.name === this.name && other.onmessage) queueMicrotask(() => other.onmessage({ data }));
            }
        }
    }
    return () => {
        const window = { BroadcastChannel: FakeChannel, setTimeout, clearTimeout };
        vm.runInContext(source, vm.createContext({ window, Math, Date, Promise }));
        return window.SharpMUSH.TabPresence;
    };
}

test('a tab hears that another tab plays the character', async () => {
    const tab = browser();
    const first = tab();
    const second = tab();
    first.set(['#5:100']);
    assert.equal(await second.elsewhere('#5:100'), true);
});

test('no other tab playing the character is no answer, after the wait', async () => {
    const tab = browser();
    const first = tab();
    const second = tab();
    first.set(['#5:100']);
    assert.equal(await second.elsewhere('#6:200'), false);
});

test('a tab does not answer for itself', async () => {
    const only = browser()();
    only.set(['#5:100']);
    assert.equal(await only.elsewhere('#5:100'), false);
});

test('a tab that stopped playing the character no longer answers', async () => {
    const tab = browser();
    const first = tab();
    const second = tab();
    first.set(['#5:100']);
    first.set([]);
    assert.equal(await second.elsewhere('#5:100'), false);
});

test('without BroadcastChannel no other tab is found', async () => {
    const window = { setTimeout, clearTimeout };
    vm.runInContext(source, vm.createContext({ window, Math, Date, Promise }));
    assert.equal(await window.SharpMUSH.TabPresence.elsewhere('#5:100'), false);
});
