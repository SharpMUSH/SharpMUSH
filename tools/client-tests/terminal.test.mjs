import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

const root = new URL('../../SharpMUSH.Client/wwwroot/', import.meta.url);
function boot({ documentExtra = {}, ...extra } = {}) {
    const listeners = new Map();
    const classes = new Set();
    const box = {
        classList: {
            add: (...names) => names.forEach(n => classes.add(n)),
            remove: (...names) => names.forEach(n => classes.delete(n)),
            toggle: (name, on) => on ? classes.add(name) : classes.delete(name),
            contains: name => classes.has(name)
        }
    };
    const output = {
        scrollTop: 0, scrollHeight: 500, clientHeight: 200, isConnected: true,
        contains: a => a.command !== undefined,
        closest: selector => selector === '.sharp-terminal-container' ? box : null,
        addEventListener: (name, handler) => listeners.set(name, handler),
        removeEventListener: name => listeners.delete(name)
    };
    const windowListeners = [];
    const resized = [];
    class ResizeObserver {
        constructor(callback) { this.callback = callback; }
        observe(target) { resized.push({ target, observer: this, fire: () => this.callback([{ target }]) }); }
        disconnect() { this.disconnected = true; }
    }
    const context = vm.createContext({ ResizeObserver, getComputedStyle: () => ({ lineHeight: '20px' }), ...extra, window: { addEventListener: (name) => windowListeners.push(name) }, document: {
        getElementById: id => id === 'output' ? output : null,
        // Page-wide listeners (hover-card.js) that these tests do not exercise.
        addEventListener: () => {},
        ...documentExtra
    }});
    const html = readFileSync(new URL('index.html', root), 'utf8');
    for (const [, reference] of html.matchAll(/<script src="(js\/[^"]+)"/g)) {
        // The build swaps the #[.{fingerprint}] marker for the file's content hash; the source file on
        // disk carries no hash at all.
        const src = reference.replace('#[.{fingerprint}]', '');
        vm.runInContext(readFileSync(new URL(src, root), 'utf8'), context, { filename: src });
    }
    return { terminal: context.window.SharpMUSH.Terminal, helpers: context.window.SharpMUSH, output, listeners, classes, windowListeners, resized };
}

test('fresh Play page scrolls new output without loading an editor', () => {
    const { terminal, output } = boot();
    assert.ok(terminal, 'terminal helpers must be available at page startup');
    terminal.scrollToBottom('output');
    assert.equal(output.scrollTop, 500);
    output.scrollHeight = 900;
    terminal.scrollToBottom('output');
    assert.equal(output.scrollTop, 900);
});

test('scrolled up to reread, new output leaves the view in place and says so', () => {
    const { terminal, output, listeners, classes } = boot();
    terminal.scrollToBottom('output');
    assert.equal(output.scrollTop, 500);
    listeners.get('wheel')();
    output.scrollTop = 100;
    listeners.get('scroll')();
    assert.ok(classes.has('sharp-terminal--reading'), 'scrolled up is reading');
    output.scrollHeight = 900;
    terminal.scrollToBottom('output');
    assert.equal(output.scrollTop, 100, 'the reader is not dragged to the bottom');
    assert.ok(classes.has('sharp-terminal--new'), 'new output is announced');
    terminal.jumpToLatest('output');
    assert.equal(output.scrollTop, 900);
    assert.ok(!classes.has('sharp-terminal--reading') && !classes.has('sharp-terminal--new'));
    output.scrollHeight = 1200;
    terminal.scrollToBottom('output');
    assert.equal(output.scrollTop, 1200, 'back at the bottom, it follows again');
});

test('a scroll the reader did not make does not stop the terminal following', () => {
    const { terminal, output, listeners, classes } = boot();
    terminal.scrollToBottom('output');
    assert.equal(output.scrollTop, 500);
    // Lines re-rendered under the view: the browser clamps it to the top, then the content grows back.
    output.scrollTop = 0;
    output.scrollHeight = 900;
    listeners.get('scroll')();
    assert.equal(output.scrollTop, 900, 'put back at the bottom');
    assert.ok(!classes.has('sharp-terminal--reading'), 'not reading');
    output.scrollHeight = 1200;
    terminal.scrollToBottom('output');
    assert.equal(output.scrollTop, 1200, 'still following');
});

test('hidden under a channel view, a following terminal is back at the bottom when shown', () => {
    const { terminal, output, resized } = boot();
    terminal.scrollToBottom('output');
    assert.equal(output.scrollTop, 500);
    const observed = resized.filter(r => r.target === output);
    assert.equal(observed.length, 1, 'the output is observed once');
    // Hidden: no height, so new output cannot move it. Shown: the browser restores the old offset
    // without a scroll event, above the lines that arrived meanwhile.
    output.scrollHeight = 900;
    output.scrollTop = 500;
    observed[0].fire();
    assert.equal(output.scrollTop, 900);
});

test('a reader scrolled up stays where they were when the terminal is shown again', () => {
    const { terminal, output, listeners, resized } = boot();
    terminal.scrollToBottom('output');
    listeners.get('wheel')();
    output.scrollTop = 100;
    listeners.get('scroll')();
    output.scrollHeight = 900;
    resized[0].fire();
    assert.equal(output.scrollTop, 100);
});

test('shown again, a following terminal stays at the bottom while its lines are laid out again', () => {
    const { terminal, output, resized } = boot();
    terminal.scrollToBottom('output');
    output.clientHeight = 0;
    resized[0].fire();
    // Shown: chunks off screen stand in at a guessed height at first, so the bottom moves after it is first measured.
    output.clientHeight = 200;
    output.scrollHeight = 900;
    resized[0].fire();
    assert.equal(output.scrollTop, 900);
    output.scrollHeight = 1300;
    resized[0].fire();
    assert.equal(output.scrollTop, 1300, 'the lines growing keep a follower on the newest line');
});

test('shown again, a reader is put back on the line they were reading', () => {
    let lineTop = 0;
    const line = { isConnected: true, getBoundingClientRect: () => ({ top: lineTop, bottom: lineTop + 20 }) };
    const chunk = { children: [line], getBoundingClientRect: () => ({ top: lineTop, bottom: lineTop + 20 }) };
    const { terminal, output, listeners, resized } = boot({ requestAnimationFrame: callback => callback() });
    output.getBoundingClientRect = () => ({ top: 0 });
    output.querySelectorAll = () => [chunk];
    terminal.scrollToBottom('output');
    listeners.get('wheel')();
    output.scrollTop = 100;
    lineTop = -5;
    listeners.get('scroll')();
    output.clientHeight = 0;
    resized[0].fire();
    // Shown with the lines above laid out taller than their stand-in: the line is 300px lower than it was.
    output.clientHeight = 200;
    output.scrollHeight = 1200;
    lineTop = 295;
    resized[0].fire();
    assert.equal(output.scrollTop, 400, 'scrolled by as much as the line moved');
});

test('an unmounted terminal is let go of by its resize observer', () => {
    const { terminal, output, resized } = boot();
    terminal.scrollToBottom('output');
    output.isConnected = false;
    resized[0].fire();
    assert.ok(resized[0].observer.disconnected);
});

test('a form the page drew is sent as its id and one answer per field', () => {
    const FormData = class { constructor(f) { this.f = f; } get(name) { return this.f.pairs.has(name) ? this.f.pairs.get(name) : null; } };
    const { terminal, listeners } = boot({ FormData });
    const calls = [];
    terminal.attachCommandLinks('output', { invokeMethodAsync: (...args) => calls.push(args) });
    // The second field is an unticked box: it sends nothing, so its answer is null.
    const form = Object.assign(pageForm('7f3a'), {
        command: '',
        pairs: new Map([['id', '7f3a'], ['f1', 'Wren & co'], ['f3', 'Line one\nline two']]),
        elements: [{ name: 'id' }, { name: 'f1' }, { name: 'f2' }, { name: 'f3' }, { name: '' }],
    });
    let prevented = 0;
    listeners.get('submit')({ target: { closest: s => s === 'form.ms-form' ? form : null }, preventDefault: () => prevented++ });
    assert.equal(prevented, 1, 'the page does not navigate');
    // The answers are made inside the page's own realm, so they are compared as JSON.
    assert.equal(JSON.stringify(calls), JSON.stringify([['SendFormAsync', '7f3a', ['Wren & co', null, 'Line one\nline two']]]));
    listeners.get('submit')({ target: { closest: () => null }, preventDefault: () => prevented++ });
    assert.equal(prevented, 1, 'any other form is left alone');
});

/** A page form as the tests need it: its attributes, a class list, and whether the browser's checks pass. */
function pageForm(id) {
    const attributes = new Map([['data-form', id]]);
    const classList = Object.assign([], {
        add(name) { if (!this.includes(name)) this.push(name); },
        remove(name) { const at = this.indexOf(name); if (at >= 0) this.splice(at, 1); },
        has(name) { return this.includes(name); },
    });
    return {
        valid: false,
        classList,
        getAttribute: name => attributes.has(name) ? attributes.get(name) : null,
        setAttribute: (name, value) => attributes.set(name, String(value)),
        removeAttribute: name => attributes.delete(name),
        checkValidity() { return this.valid; },
    };
}

test('a page form is marked incomplete, ready, sending, then what the game says', () => {
    const FormData = class { constructor() { } get(name) { return name === 'id' ? '9c1d' : null; } };
    const { terminal, listeners, output } = boot({ FormData });
    const form = Object.assign(pageForm('9c1d'), { elements: [{ name: 'id' }, { name: 'f1' }] });
    const other = pageForm('0000');
    output.contains = () => true;
    output.querySelectorAll = selector => selector === 'form.ms-form' ? [form, other] : [];
    const handle = terminal.attachCommandLinks('output', { invokeMethodAsync: () => { } });
    const at = { target: { closest: s => s === 'form.ms-form' ? form : null }, preventDefault: () => { } };

    listeners.get('input')(at);
    assert.equal(form.getAttribute('data-form-status'), 'incomplete');
    assert.ok(form.classList.has('ms-form-status-incomplete'));
    form.valid = true;
    listeners.get('input')(at);
    assert.equal(form.getAttribute('data-form-status'), 'ready');
    assert.ok(!form.classList.has('ms-form-status-incomplete'), 'one status class at a time');
    listeners.get('submit')(at);
    assert.equal(form.getAttribute('data-form-status'), 'sending');
    listeners.get('input')(at);
    assert.equal(form.getAttribute('data-form-status'), 'sending', 'typing while it is on its way changes nothing');

    handle.status('9c1d', 'sent');
    assert.equal(form.getAttribute('data-form-status'), 'sent');
    listeners.get('focusin')({ ...at, type: 'focusin' });
    assert.equal(form.getAttribute('data-form-status'), 'sent', 'moving into a sent form keeps what the game said');
    assert.equal(other.getAttribute('data-form-status'), null, 'another form keeps its own status');
    handle.status('9c1d', 'Completed!');
    assert.ok(form.classList.has('ms-form-status-completed'));
    listeners.get('input')(at);
    assert.equal(form.getAttribute('data-form-status'), 'completed', 'a status the game gave stays');
});

test('earlier lines put in above keep the view on the lines being read', () => {
    const { terminal, output, classes } = boot();
    output.scrollHeight = 900;
    output.scrollTop = 0;
    terminal.holdPlace('output');
    output.scrollHeight = 1500;
    terminal.restorePlace('output');
    assert.equal(output.scrollTop, 600, 'the same distance from the bottom as before');
    assert.ok(classes.has('sharp-terminal--reading'), 'left above the bottom, it is reading');
});

test('following a terminal adds nothing to window, so an unmounted terminal is not kept alive', () => {
    const { terminal, windowListeners } = boot();
    const before = windowListeners.length;
    terminal.scrollToBottom('output');
    assert.equal(windowListeners.length, before, 'the pointer-release listeners are shared and installed once');
});

test('fresh Play page command links support clicks, keyboard, and disposal', () => {
    const { terminal, listeners } = boot();
    assert.ok(terminal, 'terminal helpers must be available at page startup');
    const calls = [];
    const handle = terminal.attachCommandLinks('output', {
        invokeMethodAsync: (...args) => calls.push(args)
    });
    const anchor = { command: 'help newbie', getAttribute: () => 'help newbie' };
    let prevented = 0;
    const event = { target: { closest: s => s === 'a[xch_cmd]' ? anchor : null }, preventDefault: () => prevented++ };
    listeners.get('click')(event);
    listeners.get('keydown')({ ...event, key: 'Enter' });
    listeners.get('keydown')({ ...event, key: ' ' });
    assert.deepEqual(calls, Array.from({ length: 3 }, () => ['RunCommandLinkAsync', 'help newbie']));
    assert.equal(prevented, 3);
    listeners.get('click')({ ...event, target: { closest: () => null } });
    assert.equal(prevented, 3, 'ordinary URL links retain browser navigation');
    handle.dispose();
    assert.equal(listeners.size, 0);
});

test('a command menu opens its choices, and a menu of one choice runs it', () => {
    const appended = [];
    const docListeners = new Map();
    function element(tag) {
        const children = [];
        const own = new Map();
        return {
            tag, children, style: {}, attributes: {},
            setAttribute(name, value) { this.attributes[name] = value; },
            appendChild(child) { children.push(child); },
            addEventListener(name, handler) { own.set(name, handler); },
            fire(name, e) { own.get(name)?.(e); },
            querySelector: () => children[0] ?? null,
            querySelectorAll: () => children,
            getBoundingClientRect: () => ({ width: 80, height: 40 }),
            contains: () => false,
            remove() { this.removed = true; },
            focus() {},
        };
    }
    const { terminal, listeners } = boot({
        documentExtra: {
            createElement: element,
            body: { appendChild: child => appended.push(child) },
            addEventListener: (name, h) => docListeners.set(name, h),
            removeEventListener: name => docListeners.delete(name),
        },
    });
    const calls = [];
    terminal.attachCommandLinks('output', { invokeMethodAsync: (...args) => calls.push(args) });
    const menu = (commands) => ({
        command: '', classList: { contains: () => false },
        getAttribute: name => name === 'data-commands' ? JSON.stringify(commands) : null,
        getBoundingClientRect: () => ({ left: 5, bottom: 9 }),
    });
    const target = m => ({ closest: s => s === '.ms-menu' ? m : null });
    const two = menu([{ label: 'Look', command: 'look Wren' }, { label: 'Page', command: 'page Wren=' }]);
    let prevented = 0;
    listeners.get('click')({ button: 0, clientX: 1, clientY: 2, target: target(two), preventDefault: () => prevented++ });
    assert.equal(prevented, 1);
    assert.deepEqual(calls, [], 'a menu of several choices runs nothing until one is chosen');
    assert.equal(appended.length, 1);
    const popup = appended[0];
    assert.deepEqual(popup.children.map(b => b.textContent), ['Look', 'Page']);
    popup.children[1].fire('click', { preventDefault() {} });
    assert.deepEqual(calls, [['RunCommandLinkAsync', 'page Wren=']]);
    assert.equal(popup.removed, true, 'choosing closes the menu');
    const one = menu([{ label: 'Look', command: 'look' }]);
    listeners.get('keydown')({ key: 'Enter', target: target(one), preventDefault: () => prevented++ });
    assert.deepEqual(calls[1], ['RunCommandLinkAsync', 'look']);
    assert.equal(appended.length, 1, 'no popup for one choice');
    listeners.get('click')({ button: 0, clientX: 1, clientY: 2, target: target(two), preventDefault: () => prevented++ });
    const open = appended[1];
    listeners.get('keydown')({ key: 'Enter', target: target(one), preventDefault: () => prevented++ });
    assert.equal(open.removed, true, 'a menu of one choice closes the one that was open');
    assert.deepEqual(calls[2], ['RunCommandLinkAsync', 'look']);
});

test('a right-click on a command menu opens it in place of the browser menu', () => {
    const appended = [];
    function element(tag) {
        const children = [];
        const own = new Map();
        return {
            tag, children, style: {}, attributes: {},
            setAttribute(name, value) { this.attributes[name] = value; },
            appendChild(child) { children.push(child); },
            addEventListener(name, handler) { own.set(name, handler); },
            fire(name, e) { own.get(name)?.(e); },
            querySelector: () => children[0] ?? null,
            querySelectorAll: () => children,
            getBoundingClientRect: () => ({ width: 80, height: 40 }),
            contains: () => false,
            remove() { this.removed = true; },
            focus() {},
        };
    }
    const { terminal, listeners } = boot({
        documentExtra: {
            createElement: element,
            body: { appendChild: child => appended.push(child) },
            addEventListener: () => {},
            removeEventListener: () => {},
        },
    });
    const calls = [];
    const handle = terminal.attachCommandLinks('output', { invokeMethodAsync: (...args) => calls.push(args) });
    const menu = (commands, expired = false) => ({
        command: '', classList: { contains: name => expired && name === 'ms-expired' },
        getAttribute: name => name === 'data-commands' ? JSON.stringify(commands) : null,
        getBoundingClientRect: () => ({ left: 5, bottom: 9 }),
    });
    const target = m => ({ closest: s => s === '.ms-menu' ? m : null });
    const rightClick = m => {
        let prevented = false;
        listeners.get('contextmenu')({ clientX: 1, clientY: 2, target: target(m), preventDefault: () => { prevented = true; } });
        return prevented;
    };
    const mail = menu([{ label: 'Read', command: '@mail 1' }, { label: 'Clear', command: '@mail/clear 1' }]);
    assert.equal(rightClick(mail), true, 'the browser menu is not shown');
    assert.equal(appended.length, 1);
    assert.deepEqual(appended[0].children.map(b => b.textContent), ['Read', 'Clear']);
    assert.deepEqual(calls, [], 'nothing runs until a choice is made');
    assert.equal(rightClick(mail), true, 'a contextmenu on the menu already open keeps it open');
    assert.equal(appended.length, 1);
    const one = menu([{ label: 'Look', command: 'look' }]);
    assert.equal(rightClick(one), true);
    assert.equal(appended.length, 2, 'a menu of one choice is listed, not run');
    assert.deepEqual(calls, []);
    listeners.get('keydown')({ key: 'ContextMenu', target: target(one), preventDefault() {} });
    assert.equal(appended.length, 3, 'the menu key lists one choice too');
    assert.deepEqual(calls, []);
    assert.equal(rightClick(menu([{ label: 'Read', command: '@mail 1' }], true)), false, 'an expired menu keeps the browser menu');
    assert.equal(listeners.get('contextmenu')({ target: { closest: () => null }, preventDefault() { throw new Error('prevented'); } }), undefined,
        'the browser menu stays everywhere else, plain command links included');
    handle.dispose();
    assert.equal(listeners.size, 0);
});

test('Page Up and Page Down in the input line page the output as the reader', () => {
    const { terminal, output, classes } = boot();
    terminal.scrollToBottom('output');
    const inputListeners = new Map();
    const input = { addEventListener: (name, handler) => inputListeners.set(name, handler) };
    terminal.attachInputKeys(input, 'output');
    terminal.attachInputKeys(input, 'output');
    assert.equal(inputListeners.size, 1, 'attached once');
    const key = (key, init = {}) => {
        let prevented = false;
        inputListeners.get('keydown')({ key, ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, isComposing: false,
            preventDefault: () => { prevented = true; }, ...init });
        return prevented;
    };
    output.scrollTop = 300;
    assert.equal(key('PageUp'), true);
    assert.equal(output.scrollTop, 120, 'a page is the view less a line');
    assert.ok(Date.now() - output._sharpmushUserAt < 1000, 'counted as the reader scrolling, so it is not followed back down');
    assert.equal(classes.has('sharp-terminal--reading'), true, 'reading at once, before the scroll event, so a render does not pull it down');
    terminal.scrollToBottom('output');
    assert.equal(output.scrollTop, 120, 'a render straight after leaves the view where the key put it');
    assert.equal(key('PageDown'), true);
    assert.equal(output.scrollTop, 300);
    assert.equal(classes.has('sharp-terminal--reading'), false, 'back at the bottom, following again');
    for (const [name, init] of [['a', {}], ['PageUp', { shiftKey: true }], ['PageUp', { ctrlKey: true }]]) {
        assert.equal(key(name, init), false, `${name} stays with the input`);
    }
    assert.equal(output.scrollTop, 300);
});

test('Enter sends and Shift+Enter makes a new line in the input box', () => {
    const { terminal } = boot();
    const listeners = new Map();
    const input = { value: '', addEventListener: (name, handler) => listeners.set(name, handler) };
    terminal.attachInputKeys(input, 'output');
    const key = (key, init = {}) => {
        const seen = { prevented: false, stopped: false };
        listeners.get('keydown')({ key, ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, isComposing: false,
            preventDefault: () => { seen.prevented = true; }, stopPropagation: () => { seen.stopped = true; }, ...init });
        return seen;
    };
    assert.deepEqual({ ...key('Enter') }, { prevented: true, stopped: false }, 'no new line: .NET sends');
    assert.deepEqual({ ...key('Enter', { shiftKey: true }) }, { prevented: false, stopped: false }, 'the box takes the new line');
    assert.deepEqual({ ...key('Enter', { isComposing: true }) }, { prevented: false, stopped: false }, 'an input method finishing a word');
});

test('Up and Down move between the lines of a taller box until the caret reaches its start or end', () => {
    const listeners = new Map();
    // One line is 21px tall, with 9px of padding (getComputedStyle below).
    const input = { value: '', scrollHeight: 30, selectionStart: 0, selectionEnd: 0,
        addEventListener: (name, handler) => listeners.set(name, handler) };
    const context = { getComputedStyle: () => ({ lineHeight: '21px', paddingTop: '4.5px', paddingBottom: '4.5px' }) };
    const { terminal: t } = boot(context);
    t.attachInputKeys(input, 'output');
    const reachesDotNet = (key, init = {}) => {
        let stopped = false;
        listeners.get('keydown')({ key, ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, isComposing: false,
            preventDefault: () => { }, stopPropagation: () => { stopped = true; }, ...init });
        return !stopped;
    };
    const at = (value, caret, scrollHeight = 30) => Object.assign(input, { value, scrollHeight, selectionStart: caret, selectionEnd: caret });

    at('say hi', 3);
    assert.equal(reachesDotNet('ArrowUp'), true, 'one line: history at once, wherever the caret is');
    assert.equal(reachesDotNet('ArrowDown'), true);

    at('say hi\npose waves', 10, 51);
    assert.equal(reachesDotNet('ArrowUp'), false, 'on the second line: up a line');
    assert.equal(reachesDotNet('ArrowDown'), false, 'not at the end: down within the box');
    at('say hi\npose waves', 0, 51);
    assert.equal(reachesDotNet('ArrowUp'), true, 'at the start: the older command');
    at('say hi\npose waves', 17, 51);
    assert.equal(reachesDotNet('ArrowDown'), true, 'at the end: the newer command');

    at('a long pose that wraps onto a second row', 20, 51);
    assert.equal(reachesDotNet('ArrowUp'), false, 'one line wrapped onto two rows counts as two');
    assert.equal(reachesDotNet('ArrowUp', { shiftKey: true }), true, 'Shift selects: left to the box and .NET ignores it');
});

test('a key that walks the history leaves the caret where the recalled command puts it, at its end', () => {
    const listeners = new Map();
    const input = { value: '', scrollHeight: 30, selectionStart: 0, selectionEnd: 0,
        addEventListener: (name, handler) => listeners.set(name, handler) };
    const context = { getComputedStyle: () => ({ lineHeight: '21px', paddingTop: '4.5px', paddingBottom: '4.5px' }) };
    const { terminal: t } = boot(context);
    t.attachInputKeys(input, 'output');
    const prevented = (key, init = {}) => {
        let seen = false;
        listeners.get('keydown')({ key, ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, isComposing: false,
            preventDefault: () => { seen = true; }, stopPropagation: () => { }, ...init });
        return seen;
    };
    const at = (value, caret, scrollHeight = 30) => Object.assign(input, { value, scrollHeight, selectionStart: caret, selectionEnd: caret });

    at('say hi', 6);
    assert.equal(prevented('ArrowUp'), true, 'Up recalls the older command, and does not also send the caret to its start');
    assert.equal(prevented('ArrowDown'), true);

    at('say hi\npose waves', 10, 51);
    assert.equal(prevented('ArrowUp'), false, 'moving between the lines of a taller box is the browser\'s');
    assert.equal(prevented('ArrowUp', { shiftKey: true }), false, 'Shift selects');
    assert.equal(prevented('ArrowUp', { isComposing: true }), false, 'an input method keeps its keys');
});

test('the input box is measured again whenever its text changes, .NET setting it included', () => {
    const observed = [];
    class ResizeObserver {
        constructor(callback) { this.callback = callback; }
        observe(target) { observed.push(this); }
    }
    const container = { style: { vars: {}, setProperty(name, value) { this.vars[name] = value; } } };
    class Box {
        constructor() { this.raw = ''; this.style = {}; this.clientWidth = 300; this.listeners = new Map(); }
        get scrollHeight() { return 30 + 21 * (this.raw.split('\n').length - 1); }
        get offsetHeight() { return parseFloat(this.style.height) || 30; }
        addEventListener(name, handler) { this.listeners.set(name, handler); }
        closest(selector) { return selector === '.sharp-terminal-container' ? container : null; }
    }
    Object.defineProperty(Box.prototype, 'value', {
        configurable: true,
        get() { return this.raw; },
        set(text) { this.raw = text; }
    });
    const { terminal } = boot({ ResizeObserver, getComputedStyle: () => ({ minHeight: '30px', lineHeight: '20px' }) });
    const input = new Box();
    terminal.fitInput(input);
    terminal.fitInput(input);
    assert.equal(input.listeners.size, 1, 'installed once');
    assert.equal(input.style.height, '30px');
    assert.equal(container.style.vars['--term-input-grown'], '0px');

    input.raw = 'one\ntwo';
    input.listeners.get('input')();
    assert.equal(input.style.height, '51px', 'typed: a line taller');
    assert.equal(container.style.vars['--term-input-grown'], '21px', 'the jump button rises with it');

    input.value = 'one\ntwo\nthree';
    assert.equal(input.style.height, '72px', 'set from .NET (a history entry): measured too');
    assert.equal(input.value, 'one\ntwo\nthree');
    input.value = '';
    assert.equal(input.style.height, '30px', 'cleared after sending: one line again');
    assert.equal(observed.length, 1, 'a change of width measures it again');

    // Input lines raised: CSS lets the box show more, and only its height changes.
    input.value = 'one\ntwo';
    observed[0].callback([]);
    assert.equal(input.style.height, '51px', 'first seen: measured');
    input.style.height = '80px';
    observed[0].callback([]);
    assert.equal(input.style.height, '80px', 'a height-only change is not measured again');
    assert.equal(container.style.vars['--term-input-grown'], '50px', 'but the jump button moves above it');
});

test('help and wiki helpers are available before an editor opens', () => {
    const { helpers } = boot();
    assert.equal(typeof helpers.Help?.registerLinkInterceptor, 'function');
    assert.equal(typeof helpers.Wiki?.wrap, 'function');
});

test('a terminal disposed before the fonts load is not measured for afterwards', async () => {
    let fontsLoaded;
    const output = { style: {}, clientWidth: 600, clientHeight: 400 };
    const context = vm.createContext({
        window: {},
        document: {
            getElementById: id => id === 'output' ? output : null,
            fonts: { ready: new Promise(resolve => { fontsLoaded = resolve; }) }
        },
        ResizeObserver: class { observe() { } disconnect() { } },
        setTimeout, clearTimeout
    });
    vm.runInContext(readFileSync(new URL('js/terminalMetrics.js', root), 'utf8'), context, { filename: 'terminalMetrics.js' });
    const calls = [];
    const handle = context.window.SharpMUSH.Metrics.observe('output', { invokeMethodAsync: (...args) => calls.push(args) }, 78);

    // Mounted and gone at once (/register redirecting to /login): .NET has already let go of the reference.
    handle.dispose();
    fontsLoaded();
    await new Promise(resolve => setImmediate(resolve));

    assert.deepEqual(calls, [], 'no call through a released reference');
});

test('a form the terminal could not send goes back to ready', async () => {
    const FormData = class { constructor() { } get(name) { return name === 'id' ? '9c1d' : null; } };
    const { terminal, listeners, output } = boot({ FormData });
    const form = Object.assign(pageForm('9c1d'), { elements: [{ name: 'id' }], valid: true });
    output.contains = () => true;
    terminal.attachCommandLinks('output', { invokeMethodAsync: () => Promise.resolve(false) });
    listeners.get('submit')({ target: { closest: s => s === 'form.ms-form' ? form : null }, preventDefault: () => { } });
    assert.equal(form.getAttribute('data-form-status'), 'sending');
    await new Promise(resolve => setTimeout(resolve, 0));
    assert.equal(form.getAttribute('data-form-status'), 'ready');
});
