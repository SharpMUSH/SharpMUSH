import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// hover-card.js: a hover card opens in the top layer while its host is hovered or focused, stays while the pointer
// crosses into it, closes a moment after both have gone, and Escape closes it until the pointer or focus comes back.
const source = readFileSync(new URL('../../SharpMUSH.Client/wwwroot/js/hover-card.js', import.meta.url), 'utf8');

class El {
    constructor(parent = null, attrs = {}) {
        this.parent = parent;
        this.attrs = { ...attrs };
        this.children = [];
        this.style = { props: {}, setProperty(k, v) { this.props[k] = v; } };
        this.open = false;
        this.hovered = false;
        if (parent) parent.children.push(this);
    }
    has(selector) {
        return selector.startsWith('[') && Object.hasOwn(this.attrs, selector.slice(1, -1));
    }
    matches(selector) {
        if (selector === ':popover-open') return this.open;
        if (selector === ':hover') return this.hovered;
        return this.has(selector);
    }
    closest(selector) {
        for (let el = this; el; el = el.parent) if (el.has(selector)) return el;
        return null;
    }
    contains(other) {
        for (let el = other; el; el = el.parent) if (el === this) return true;
        return false;
    }
    querySelector(selector) {
        for (const child of this.children) {
            if (child.has(selector)) return child;
            const found = child.querySelector(selector);
            if (found) return found;
        }
        return null;
    }
    getAttribute(name) { return Object.hasOwn(this.attrs, name) ? this.attrs[name] : null; }
    getBoundingClientRect() { return this.rect; }
    showPopover() { this.open = true; }
    hidePopover() { this.open = false; }
}

function boot({ anchors = true } = {}) {
    const listeners = {};
    const timers = [];
    const document = {
        activeElement: null,
        addEventListener: (name, handler, capture) => { listeners[capture ? `${name}:capture` : name] = handler; },
    };
    const windowListeners = {};
    const window = {
        addEventListener: (name, handler) => { windowListeners[name] = handler; },
        innerWidth: 1000,
        innerHeight: 800,
        CSS: { supports: () => anchors },
        getComputedStyle: () => ({ getPropertyValue: name => (name === '--delay-hover-leave' ? '0.25s' : '') }),
    };
    vm.runInNewContext(source, {
        window, document,
        setTimeout: (fn, ms) => { timers.push({ fn, ms }); return timers.length; },
        clearTimeout: id => { if (id) timers[id - 1] = null; },
    });
    const page = new El();
    const host = new El(page, { 'data-hover-host': '' });
    const button = new El(host);
    const card = new El(host, { 'data-hover-card': 'start', popover: 'manual' });
    const go = new El(card);
    const outside = new El(page);
    document.querySelectorAll = selector => selector === '[data-hover-card]:popover-open' && card.open ? [card] : [];
    const fire = (name, event) => listeners[name](Object.assign(event, {
        pointerType: event.pointerType ?? 'mouse',
        stopPropagation() { this.stopped = true; },
        preventDefault() { this.prevented = true; },
    }));
    const flush = () => { const due = timers.splice(0).filter(Boolean); due.forEach(t => t.fn()); return due.map(t => t.ms); };
    return { window, windowListeners, document, host, button, card, go, outside, fire, flush, api: window.SharpMUSH.HoverCard };
}

test('hovering the host opens its card, anchored to the host by a name of its own', () => {
    const { host, button, card, fire } = boot();
    fire('pointerover', { target: button });
    assert.equal(card.open, true);
    assert.match(host.style.props['anchor-name'], /^--hover-host-\d+$/);
    assert.equal(card.style.props['position-anchor'], host.style.props['anchor-name']);
});

test('crossing from the host into its card keeps it open; leaving both closes it after the delay', () => {
    const { button, card, go, outside, fire, flush } = boot();
    fire('pointerover', { target: button });
    fire('pointerout', { target: button, relatedTarget: go });
    assert.deepEqual(flush(), [], 'the pointer never left the host');
    fire('pointerout', { target: go, relatedTarget: outside });
    assert.equal(card.open, true, 'not at once: a path that grazes the edge does not close it');
    assert.deepEqual(flush(), [250]);
    assert.equal(card.open, false);
});

test('a pointer that comes back before the delay keeps the card', () => {
    const { host, button, card, outside, fire, flush } = boot();
    fire('pointerover', { target: button });
    fire('pointerout', { target: button, relatedTarget: outside });
    host.hovered = true;
    flush();
    assert.equal(card.open, true);
});

test('focus inside the host opens the card and keeps it while it moves to the card', () => {
    const { document, button, card, go, outside, fire, flush } = boot();
    fire('focusin', { target: button });
    assert.equal(card.open, true);
    fire('focusout', { target: button, relatedTarget: go });
    assert.deepEqual(flush(), []);
    fire('focusout', { target: go, relatedTarget: outside });
    document.activeElement = outside;
    flush();
    assert.equal(card.open, false);
});

test('Escape closes the open card, stops there, and the card stays shut until the pointer comes back', () => {
    const { document, host, button, card, go, outside, fire, flush } = boot();
    fire('focusin', { target: button });
    document.activeElement = button;
    const esc = { key: 'Escape', target: button };
    fire('keydown:capture', esc);
    assert.equal(card.open, false);
    assert.equal(esc.stopped, true, 'the sheet behind keeps its own Escape for the next press');
    assert.equal(esc.prevented, true, 'nor does the browser take it as a request to close the menu the card is in');
    fire('pointerover', { target: button, relatedTarget: go });
    assert.equal(card.open, false, 'moving between the host\'s parts does not bring it back');
    fire('focusout', { target: button, relatedTarget: outside });
    document.activeElement = outside;
    flush();
    fire('pointerover', { target: button });
    assert.equal(card.open, true);

    const again = { key: 'Escape', target: outside };
    host.hovered = false;
    card.open = false;
    fire('keydown:capture', again);
    assert.equal(again.stopped, undefined, 'with no card open, Escape is left to the page');
    assert.equal(again.prevented, undefined);
});

test('a touch opens nothing, by hover or by the focus a tap gives; a key press brings focus back to opening it', () => {
    const { button, card, fire } = boot();
    fire('pointerover', { target: button, pointerType: 'touch' });
    assert.equal(card.open, false);
    fire('pointerdown:capture', { target: button, pointerType: 'touch' });
    fire('focusin', { target: button });
    assert.equal(card.open, false);
    fire('keydown:capture', { key: 'Tab', target: button });
    fire('focusin', { target: button });
    assert.equal(card.open, true);
});

test('a card Escape closed opens again when the pointer comes back while focus stays in the host', () => {
    const { document, button, card, outside, fire } = boot();
    fire('focusin', { target: button });
    document.activeElement = button;
    fire('keydown:capture', { key: 'Escape', target: button });
    assert.equal(card.open, false);
    fire('pointerover', { target: button, relatedTarget: outside });
    assert.equal(card.open, true);
});

test('Escape closes a card its button opened (a tap on popovertarget), and only that card', () => {
    const { card, outside, fire } = boot();
    card.showPopover();
    const esc = { key: 'Escape', target: outside };
    fire('keydown:capture', esc);
    assert.equal(card.open, false);
    assert.equal(esc.stopped, true, 'the menu the card sits in keeps its own Escape for the next press');
    assert.equal(esc.prevented, true);
});

test('a card its button opened is placed beside its host too', () => {
    const anchored = boot();
    anchored.fire('beforetoggle:capture', { target: anchored.card, newState: 'open' });
    assert.equal(anchored.card.style.props['position-anchor'], anchored.host.style.props['anchor-name']);
    assert.ok(anchored.host.style.props['anchor-name']);

    const placed = boot({ anchors: false });
    placed.host.rect = { left: 500, right: 540, top: 100, bottom: 130 };
    placed.card.rect = { width: 200, height: 80 };
    placed.card.showPopover();
    placed.fire('toggle:capture', { target: placed.card, newState: 'open' });
    assert.equal(placed.card.style.left, '300px');
    assert.equal(placed.card.style.top, '100px');
});

test('without anchor positioning a scroll closes a card its button opened, each time it is opened', () => {
    const { card, fire, windowListeners } = boot({ anchors: false });
    card.parent.rect = { left: 500, right: 540, top: 100, bottom: 130 };
    card.rect = { width: 200, height: 80 };
    for (let i = 0; i < 2; i++) {
        card.showPopover();
        fire('toggle:capture', { target: card, newState: 'open' });
        windowListeners.scroll();
        assert.equal(card.open, false);
        fire('toggle:capture', { target: card, newState: 'closed' });
    }
});

test('Escape closes a hovered card while focus is somewhere else', () => {
    const { document, button, card, outside, fire } = boot();
    document.activeElement = outside;
    fire('pointerover', { target: button });
    const esc = { key: 'Escape', target: outside };
    fire('keydown:capture', esc);
    assert.equal(card.open, false);
    assert.equal(esc.stopped, true);
});

test('without anchor positioning a scroll or a resize closes a placed card; with it the card follows its host', () => {
    const placed = boot({ anchors: false });
    placed.host.rect = { left: 900, right: 1000, top: 300, bottom: 360 };
    placed.card.rect = { width: 312, height: 200 };
    placed.fire('pointerover', { target: placed.button });
    placed.windowListeners.scroll();
    assert.equal(placed.card.open, false);

    const anchored = boot();
    anchored.fire('pointerover', { target: anchored.button });
    anchored.windowListeners.scroll();
    anchored.windowListeners.resize();
    assert.equal(anchored.card.open, true);
});

test('without anchor positioning the card is placed from the host box', () => {
    const { host, button, card, fire } = boot({ anchors: false });
    host.rect = { left: 900, right: 1000, top: 300, bottom: 360 };
    card.rect = { width: 312, height: 200 };
    fire('pointerover', { target: button });
    assert.equal(card.style.left, '588px');
    assert.equal(card.style.top, '300px');
});

test('place keeps a card on the screen', () => {
    const { api } = boot();
    const view = { width: 1000, height: 800 };
    const card = { width: 312, height: 200 };
    assert.deepEqual({ ...api.place('start', { left: 900, right: 1000, top: 700, bottom: 760 }, card, view) }, { left: 588, top: 600 });
    assert.deepEqual({ ...api.place('start', { left: 100, right: 200, top: 10, bottom: 70 }, card, view) }, { left: 0, top: 10 });
    assert.deepEqual({ ...api.place('below', { left: 50, right: 90, top: 10, bottom: 40 }, card, view) }, { left: 50, top: 40 });
    assert.deepEqual({ ...api.place('below-end', { left: 900, right: 990, top: 700, bottom: 740 }, card, view) }, { left: 678, top: 500 });
});

test('the leave delay is read as CSS writes it', () => {
    const { api } = boot();
    assert.equal(api.parseDelay('0.25s'), 250);
    assert.equal(api.parseDelay(' 120ms '), 120);
    assert.equal(api.parseDelay(''), 250);
    assert.equal(api.parseDelay('soon'), 250);
});

function second(page) {
    const host = new El(page, { 'data-hover-host': '' });
    const button = new El(host);
    const card = new El(host, { 'data-hover-card': 'start', popover: 'manual' });
    return { host, button, card, go: new El(card) };
}

test('moving to another host closes the first card at once, without waiting for the delay', () => {
    const { host, button, card, fire, flush } = boot();
    const next = second(host.parent);
    fire('pointerover', { target: button });
    fire('pointerout', { target: button, relatedTarget: next.button });
    fire('pointerover', { target: next.button, relatedTarget: button });
    assert.equal(card.open, false);
    assert.equal(next.card.open, true);
    assert.deepEqual(flush(), [], 'nothing is left waiting to close');
    assert.equal(next.card.open, true);
});

test('a card the keyboard is in stays open when the pointer opens another', () => {
    const { document, host, button, card, go, fire } = boot();
    const next = second(host.parent);
    fire('focusin', { target: button });
    document.activeElement = go;
    fire('pointerover', { target: next.button });
    assert.equal(card.open, true, 'closing it would drop the focus');
    assert.equal(next.card.open, true);
});

test('a card inside another host opens without closing the one around it', () => {
    const { button, card, fire } = boot();
    const inner = second(card);
    fire('pointerover', { target: button });
    fire('pointerover', { target: inner.button, relatedTarget: button });
    assert.equal(card.open, true);
    assert.equal(inner.card.open, true);
});
