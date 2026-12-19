import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// The unread mark on the tab (tab-badge.js): lines heard while the tab is out of sight put a dot on its icon and a
// count in its title, and set the installed app's badge; coming back to the tab clears all three.
const root = new URL('../../SharpMUSH.Client/wwwroot/', import.meta.url);

// The SVG the icon link points at while marked.
function drawing(link) {
    assert.ok(link.href.startsWith('data:image/svg+xml,'), link.href);
    return decodeURIComponent(link.href.slice('data:image/svg+xml,'.length));
}

function boot({ visible = 'hidden', focused = false, title = 'Play', loads = () => true, appBadge = true, elsewhere = false } = {}) {
    const listeners = {};
    const observers = [];
    const badges = [];
    const loaded = [];
    const attributes = { type: 'image/png' };
    const link = {
        href: 'https://game.example/api/server-info/favicon',
        getAttribute: name => attributes[name] ?? null,
        setAttribute: (name, value) => { attributes[name] = value; },
        removeAttribute: name => { delete attributes[name]; }
    };
    const document = {
        visibilityState: visible,
        hasFocus: () => focused,
        baseURI: 'https://game.example/',
        head: {},
        documentElement: {},
        querySelector: q => (q === "link[rel~='icon']" ? link : null),
        addEventListener: (name, fn) => { (listeners[name] ??= []).push(fn); },
    };
    let titleValue = title;
    Object.defineProperty(document, 'title', {
        get: () => titleValue,
        set: v => { titleValue = v; for (const o of observers) o(); }
    });
    // The icon's bytes: 'PIC' for a picture that may be read, a refusal (another site's) otherwise.
    const fetch = url => {
        loaded.push(url);
        return loads(url)
            ? Promise.resolve({
                ok: true,
                headers: { get: () => (url.endsWith('.svg') ? 'image/svg+xml' : 'image/png') },
                arrayBuffer: () => Promise.resolve(new TextEncoder().encode('PIC').buffer)
            })
            : Promise.reject(new TypeError('blocked'));
    };
    class FakeMutationObserver {
        constructor(fn) { this.fn = fn; }
        observe() { observers.push(() => this.fn([])); }
    }
    const navigator = appBadge
        ? { setAppBadge: n => { badges.push(n === undefined ? 'flag' : n); return Promise.resolve(); }, clearAppBadge: () => { badges.push('clear'); return Promise.resolve(); } }
        : {};
    const fronts = [];
    const window = {
        addEventListener: (name, fn) => { (listeners[name] ??= []).push(fn); },
        // The shared connection: another tab showing the character may be in front.
        SharpMUSH: { SharedTerminal: { seenElsewhere: () => elsewhere, front: f => fronts.push(f) } }
    };
    const context = vm.createContext({
        window, document, navigator, fetch, btoa, Uint8Array, MutationObserver: FakeMutationObserver, URL, Promise,
        getComputedStyle: () => ({ getPropertyValue: () => ' #ff8a8a ' })
    });
    vm.runInContext(readFileSync(new URL('js/tab-badge.js', root), 'utf8'), context);
    const fire = name => { for (const fn of listeners[name] ?? []) fn(); };
    // The page sets its own title, as Blazor's PageTitle does.
    const pageSets = v => { titleValue = v; for (const o of observers) o(); };
    const pageSetsQuietly = v => { titleValue = v; };
    const settle = () => new Promise(r => setTimeout(r, 0));
    return { badge: window.SharpMUSH.TabBadge, document, link, attributes, fronts, badges, loaded, fire, pageSets, pageSetsQuietly, settle };
}

test('a counted line out of sight counts in the title, dots the icon and badges the app', async () => {
    const { badge, document, link, attributes, badges, settle } = boot();

    assert.equal(badge.note(true), true);
    assert.equal(badge.note(true), true);
    await settle();

    assert.equal(document.title, '(2) Play');
    const svg = drawing(link);
    assert.match(svg, /<image href="data:image\/png;base64,UElD"[^>]* mask="url\(#cut\)"\/>/);
    assert.match(svg, /<circle cx="48\.92" cy="48\.92" r="14\.08" fill="#ff8a8a"\/><\/svg>$/);
    assert.equal(attributes.type, 'image/svg+xml');
    assert.deepEqual(badges, [1, 2]);
});

test('a line that does not count shows only the dot', async () => {
    const { badge, document, badges, settle } = boot();

    badge.note(false);
    await settle();

    assert.equal(document.title, '\u2022 Play');
    assert.deepEqual(badges, ['flag']);
    assert.deepEqual(JSON.parse(JSON.stringify(badge.state())), { marked: true, count: 0 });
});

test('the tab in front is never marked', async () => {
    const { badge, document, link, badges, settle } = boot({ visible: 'visible', focused: true });

    assert.equal(badge.note(true), false);
    await settle();

    assert.equal(document.title, 'Play');
    assert.equal(link.href, 'https://game.example/api/server-info/favicon');
    assert.deepEqual(badges, []);
});

test('coming back to the tab clears the mark', async () => {
    const { badge, document, link, badges, fire, settle } = boot();
    badge.note(true);
    await settle();

    document.visibilityState = 'visible';
    document.hasFocus = () => true;
    fire('visibilitychange');

    assert.equal(document.title, 'Play');
    assert.equal(link.href, 'https://game.example/api/server-info/favicon');
    assert.equal(badges.at(-1), 'clear');
    assert.deepEqual(JSON.parse(JSON.stringify(badge.state())), { marked: false, count: 0 });
});

test('a tab shown but behind another window stays marked until it has focus', async () => {
    const { badge, document, fire, settle } = boot();
    badge.note(true);
    await settle();

    document.visibilityState = 'visible';
    fire('visibilitychange');
    assert.equal(document.title, '(1) Play');

    document.hasFocus = () => true;
    fire('focus');
    assert.equal(document.title, 'Play');
});

test('a title the page sets while marked keeps the mark in front of it', async () => {
    const { badge, document, pageSets, settle } = boot();
    badge.note(true);
    await settle();

    pageSets('Scenes');

    assert.equal(document.title, '(1) Scenes');
});

test('the count stops at 99+', () => {
    const { badge, document } = boot();
    for (let i = 0; i < 120; i++) badge.note(true);

    assert.equal(document.title, '(99+) Play');
});

test('an icon that cannot be drawn falls back to the SharpMUSH logo', async () => {
    const { badge, link, loaded, settle } = boot({ loads: url => url.endsWith('Logo.svg') });

    badge.note(false);
    await settle();

    assert.deepEqual(loaded, ['https://game.example/api/server-info/favicon', 'https://game.example/assets/Logo.svg']);
    assert.match(drawing(link), /<image href="data:image\/svg\+xml;base64,UElD"/);
});

test('with no picture to draw the dot stands alone', async () => {
    const { badge, link, settle } = boot({ loads: () => false });

    badge.note(false);
    await settle();

    const svg = drawing(link);
    assert.doesNotMatch(svg, /<image/);
    assert.match(svg, /<circle [^>]*fill="#ff8a8a"\/>/);
});

test('a browser with no app badge still marks the tab', async () => {
    const { badge, document, settle } = boot({ appBadge: false });

    badge.note(true);
    await settle();

    assert.equal(document.title, '(1) Play');
});

test('clear takes the mark away at once', async () => {
    const { badge, document, link, attributes, settle } = boot();
    badge.note(true);
    await settle();

    badge.clear();

    assert.equal(document.title, 'Play');
    assert.equal(link.href, 'https://game.example/api/server-info/favicon');
    assert.equal(attributes.type, 'image/png');
});

test('clear takes away an app badge a page before this one left, with nothing marked here', async () => {
    const { badge, badges, settle } = boot();

    badge.clear();
    await settle();

    assert.deepEqual(badges, ['clear']);
});

test('a title the page set just before a line is the one the mark goes in front of', () => {
    const { badge, document, pageSetsQuietly } = boot();
    badge.note(true);

    // The observer has not run yet: a browser tells it later.
    pageSetsQuietly('Scenes');
    badge.note(true);

    assert.equal(document.title, '(2) Scenes');
});

test('coming back clears an app badge a page before this one left', async () => {
    const { document, badges, fire, settle } = boot();

    document.visibilityState = 'visible';
    document.hasFocus = () => true;
    fire('pageshow');
    await settle();

    assert.deepEqual(badges, ['clear']);
});

test('a rise in a count adds that many to the title', async () => {
    const { badge, document, badges, settle } = boot();

    assert.equal(badge.note(true, 3), true);
    assert.equal(badge.note(true), true);
    await settle();

    assert.equal(document.title, '(4) Play');
    assert.deepEqual(badges, [3, 4]);
});

test('a line seen in another tab showing the same character marks nothing here', async () => {
    const { badge, document, badges, settle } = boot({ elsewhere: true });

    assert.equal(badge.note(true), false);
    await settle();

    assert.equal(document.title, 'Play');
    assert.deepEqual(badges, []);
});

test('the tab tells the shared connection when it comes to the front and when it leaves', () => {
    const { document, fronts, fire } = boot();

    document.visibilityState = 'visible';
    document.hasFocus = () => true;
    fire('focus');
    document.hasFocus = () => false;
    fire('blur');

    assert.deepEqual(fronts, [true, false]);
});
