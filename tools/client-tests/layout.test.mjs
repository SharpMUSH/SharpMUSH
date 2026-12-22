import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// The command palette's ⌘K / Ctrl+K hook (layout.js). It must not fire while the reader is typing:
// every text field keeps its keys, except the two a player types commands into (the Play composer and
// the terminal's line), where the palette is how they find one.
const root = new URL('../../SharpMUSH.Client/wwwroot/', import.meta.url);

function boot() {
    const listeners = new Map();
    const context = vm.createContext({
        window: { matchMedia: () => ({ matches: false }) },
        document: { addEventListener: (name, handler) => listeners.set(name, handler) },
        HTMLElement: class {}
    });
    vm.runInContext(readFileSync(new URL('js/layout.js', root), 'utf8'), context, { filename: 'js/layout.js' });
    return { layout: context.window.sharpmushLayout, listeners, document: context.document };
}

function key(target, init) {
    let prevented = false;
    return {
        event: { key: 'k', ctrlKey: false, metaKey: false, target, preventDefault: () => { prevented = true; }, ...init },
        prevented: () => prevented
    };
}

const body = { tagName: 'BODY', isContentEditable: false };
const input = { tagName: 'INPUT', isContentEditable: false };
const editor = { tagName: 'DIV', isContentEditable: true };

test('guide insertion refuses a composing, nonempty or detached field', () => {
    const { layout } = boot();
    const events = new Map();
    const field = { value: '', addEventListener: (name, callback) => events.set(name, callback), removeEventListener: name => events.delete(name) };
    assert.equal(layout.formattedInputBusy(field), true);
    layout.formattedInput(field, { invokeMethodAsync: () => Promise.resolve() });
    assert.equal(layout.formattedInputBusy(field), false);
    events.get('compositionstart')();
    assert.equal(layout.formattedInputBusy(field), true);
    events.get('compositionend')();
    field.value = 'draft not yet delivered to Blazor';
    assert.equal(layout.formattedInputBusy(field), true);
    field.value = '';
    assert.equal(layout.formattedInputBusy(field), false);
    layout.unformattedInput(field);
    assert.equal(events.size, 0);
    assert.equal(layout.formattedInputBusy(field), true);
});

test('Ctrl+K and Cmd+K open the palette from the page', () => {
    const { layout, listeners } = boot();
    const calls = [];
    layout.registerPaletteHotkey({ invokeMethodAsync: name => calls.push(name) });

    const ctrl = key(body, { ctrlKey: true });
    listeners.get('keydown')(ctrl.event);
    const meta = key(body, { metaKey: true, key: 'K' });
    listeners.get('keydown')(meta.event);

    assert.deepEqual(calls, ['OpenPaletteFromHotkey', 'OpenPaletteFromHotkey']);
    assert.ok(ctrl.prevented() && meta.prevented(), 'the browser must not act on the chord too');
});

test('a text field or an editor keeps its own K', () => {
    const { layout, listeners } = boot();
    const calls = [];
    layout.registerPaletteHotkey({ invokeMethodAsync: name => calls.push(name) });

    for (const target of [input, editor]) {
        const press = key(target, { ctrlKey: true });
        listeners.get('keydown')(press.event);
        assert.equal(press.prevented(), false);
    }
    listeners.get('keydown')(key(body, {}).event);
    assert.deepEqual(calls, [], 'no chord, or typing: nothing opens');
});

test('the Play composer and the terminal line open the palette', () => {
    const { layout, listeners } = boot();
    const calls = [];
    layout.registerPaletteHotkey({ invokeMethodAsync: name => calls.push(name) });

    const within = selector => ({ closest: wanted => wanted === '.composer-scope, .term-input' ? { selector } : null });
    for (const target of [{ tagName: 'TEXTAREA', isContentEditable: false, ...within('.composer-scope') },
        { tagName: 'INPUT', isContentEditable: false, ...within('.term-input') }]) {
        const press = key(target, { ctrlKey: true });
        listeners.get('keydown')(press.event);
        assert.ok(press.prevented());
    }

    assert.deepEqual(calls, ['OpenPaletteFromHotkey', 'OpenPaletteFromHotkey']);
});

test('registering twice keeps one listener', () => {
    const { layout, listeners } = boot();
    const first = [];
    const second = [];
    layout.registerPaletteHotkey({ invokeMethodAsync: name => first.push(name) });
    layout.registerPaletteHotkey({ invokeMethodAsync: name => second.push(name) });
    listeners.get('keydown')(key(body, { ctrlKey: true }).event);
    assert.equal(first.length + second.length, 1);
    assert.equal(second.length, 1, 'the latest registration answers');
});

test('AltGr+K and Ctrl+Shift+K belong to the keyboard layout and the browser', () => {
    const { layout, listeners } = boot();
    const calls = [];
    layout.registerPaletteHotkey({ invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } });
    for (const init of [{ ctrlKey: true, altKey: true }, { ctrlKey: true, shiftKey: true, key: 'K' }]) {
        const press = key(body, init);
        listeners.get('keydown')(press.event);
        assert.equal(press.prevented(), false);
    }
    assert.deepEqual(calls, []);
});

test('after unregistering, the chord does nothing and is not swallowed', () => {
    const { layout, listeners } = boot();
    const calls = [];
    layout.registerPaletteHotkey({ invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } });
    layout.unregisterPaletteHotkey();
    const press = key(body, { ctrlKey: true });
    listeners.get('keydown')(press.event);
    assert.deepEqual(calls, []);
    assert.equal(press.prevented(), false);
});

test('a disposed .NET object does not surface as an unhandled rejection', async () => {
    const { layout, listeners } = boot();
    let caught = false;
    const rejected = { then: () => rejected, catch: handler => { caught = true; handler(new Error('no tracked object')); return rejected; } };
    layout.registerPaletteHotkey({ invokeMethodAsync: () => rejected });
    listeners.get('keydown')(key(body, { ctrlKey: true }).event);
    assert.ok(caught, 'the invoke must carry a catch');
});

// Play's Story view: a click on a pose's mention opens the character sheet; a new-tab click keeps the link.
function storyElement() {
    const listeners = new Map();
    return {
        listeners,
        addEventListener: (name, handler) => listeners.set(name, handler),
        removeEventListener: (name, handler) => { if (listeners.get(name) === handler) listeners.delete(name); },
        contains: () => true
    };
}

function mentionClick(init) {
    let prevented = false;
    const link = { getAttribute: name => (name === 'data-name' ? 'Tomas Reyes' : null) };
    return {
        event: {
            button: 0, ctrlKey: false, metaKey: false, shiftKey: false, altKey: false,
            target: { closest: selector => (selector.startsWith('a.mention') ? link : null) },
            preventDefault: () => { prevented = true; }, ...init
        },
        prevented: () => prevented
    };
}

test('a plain click on a mention opens the character, a new-tab click follows the link', () => {
    const { layout } = boot();
    const element = storyElement();
    const calls = [];
    layout.delegateMentions(element, { invokeMethodAsync: (name, arg) => { calls.push([name, arg]); return Promise.resolve(); } });

    const plain = mentionClick({});
    element.listeners.get('click')(plain.event);
    const newTab = mentionClick({ ctrlKey: true });
    element.listeners.get('click')(newTab.event);
    const middle = mentionClick({ button: 1 });
    element.listeners.get('click')(middle.event);

    assert.deepEqual(calls, [['OpenMention', 'Tomas Reyes']]);
    assert.ok(plain.prevented());
    assert.equal(newTab.prevented() || middle.prevented(), false);
});

// Play's exit keys (README §5.6): the keycap's letter takes the exit, except while the reader is typing
// or a dialog (the character sheet, the palette) is open. open: true puts one on the page in front; 'behind' puts one
// on a page kept behind it (inside [inert]).
function bootWithDialog(open) {
    const listeners = new Map();
    const context = vm.createContext({
        window: { matchMedia: () => ({ matches: false }) },
        document: {
            addEventListener: (name, handler) => listeners.set(name, handler),
            querySelectorAll: selector => (open && selector.includes('aria-modal')
                ? [{ closest: s => (open === 'behind' && s === '[inert]' ? {} : null) }] : [])
        },
        HTMLElement: class {}
    });
    vm.runInContext(readFileSync(new URL('js/layout.js', root), 'utf8'), context, { filename: 'js/layout.js' });
    return { layout: context.window.sharpmushLayout, listeners };
}

function press(k, target = body, init = {}) {
    let prevented = false;
    return {
        event: { key: k, ctrlKey: false, metaKey: false, altKey: false, shiftKey: false, repeat: false, target,
            preventDefault: () => { prevented = true; }, ...init },
        prevented: () => prevented
    };
}

test('an exit key goes, in either case, and is not typed anywhere else', () => {
    const { layout, listeners } = bootWithDialog(false);
    const calls = [];
    layout.registerExitKeys({ invokeMethodAsync: (name, arg) => { calls.push([name, arg]); return Promise.resolve(); } }, ['n', 'w']);
    const n = press('n');
    listeners.get('keydown')(n.event);
    listeners.get('keydown')(press('W').event);
    assert.deepEqual(calls, [['GoByKey', 'n'], ['GoByKey', 'w']]);
    assert.ok(n.prevented());
});

test('exit keys are ignored while typing, with a modifier, held down, unlisted, or under a dialog', () => {
    const { layout, listeners } = bootWithDialog(false);
    const calls = [];
    layout.registerExitKeys({ invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } }, ['n']);
    const commandLine = { tagName: 'INPUT', isContentEditable: false, closest: selector => (selector.includes('.term-input') ? {} : null) };
    const composer = { tagName: 'TEXTAREA', isContentEditable: false, closest: selector => (selector.includes('.composer-scope') ? {} : null) };
    for (const event of [press('n', input), press('n', editor), press('n', { tagName: 'TEXTAREA' }), press('n', { tagName: 'SELECT' }),
        press('n', commandLine), press('n', composer),
        press('n', body, { ctrlKey: true }), press('n', body, { altKey: true }), press('n', body, { metaKey: true }),
        press('n', body, { repeat: true }), press('x')]) {
        listeners.get('keydown')(event.event);
        assert.equal(event.prevented(), false);
    }
    assert.deepEqual(calls, []);

    const dialog = bootWithDialog(true);
    const underDialog = [];
    dialog.layout.registerExitKeys({ invokeMethodAsync: name => { underDialog.push(name); return Promise.resolve(); } }, ['n']);
    dialog.listeners.get('keydown')(press('n').event);
    assert.deepEqual(underDialog, []);

    const behind = bootWithDialog('behind');
    const pastHidden = [];
    behind.layout.registerExitKeys({ invokeMethodAsync: name => { pastHidden.push(name); return Promise.resolve(); } }, ['n']);
    behind.listeners.get('keydown')(press('n').event);
    assert.deepEqual(pastHidden, ['GoByKey'], 'a dialog on a page kept behind the front does not hold the key');
});

test('re-registering replaces the keys, and unregistering stops them', () => {
    const { layout, listeners } = bootWithDialog(false);
    const calls = [];
    const ref = { invokeMethodAsync: (name, arg) => { calls.push(arg); return Promise.resolve(); } };
    layout.registerExitKeys(ref, ['n']);
    layout.registerExitKeys(ref, ['s']);
    listeners.get('keydown')(press('n').event);
    listeners.get('keydown')(press('s').event);
    layout.unregisterExitKeys();
    listeners.get('keydown')(press('s').event);
    assert.deepEqual(calls, ['s']);
});

test('a page letting go of the exit keys leaves them with the page that took them since', () => {
    const { layout, listeners } = bootWithDialog(false);
    const calls = [];
    const behind = { invokeMethodAsync: (name, arg) => { calls.push(['behind', arg]); return Promise.resolve(); } };
    const front = { invokeMethodAsync: (name, arg) => { calls.push(['front', arg]); return Promise.resolve(); } };
    layout.registerExitKeys(behind, ['n'], 'wren');
    layout.registerExitKeys(front, ['n'], 'linnet');
    layout.unregisterExitKeys('wren');
    listeners.get('keydown')(press('n').event);
    layout.unregisterExitKeys('linnet');
    listeners.get('keydown')(press('n').event);
    assert.deepEqual(calls, [['front', 'n']]);
});

// Play's composer: Enter sends, Shift+Enter (and IME composition) keep the textarea's own behaviour.
test('Enter sends from the composer, Shift+Enter and composition keep the newline', () => {
    const { layout } = boot();
    const element = storyElement();
    const calls = [];
    layout.composerEnter(element, { invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } });
    const enter = press('Enter');
    element.listeners.get('keydown')(enter.event);
    const shift = press('Enter', body, { shiftKey: true });
    element.listeners.get('keydown')(shift.event);
    const composing = press('Enter', body, { isComposing: true });
    element.listeners.get('keydown')(composing.event);
    const other = press('a');
    element.listeners.get('keydown')(other.event);
    assert.deepEqual(calls, ['SendFromEnter']);
    assert.ok(enter.prevented());
    assert.equal(shift.prevented() || composing.prevented() || other.prevented(), false);
});

// In Command mode a one-line draft's Up and Down recall the command history (PlayComposer): the key must not
// also move the caret, or Up leaves it at the start of the recalled command.
test('Up and Down in a one-line command draft do not move the caret; elsewhere they do', () => {
    const { layout } = boot();
    const element = storyElement();
    const classes = new Set(['composer-input--command']);
    element.classList = { contains: name => classes.has(name) };
    element.value = 'look';
    const calls = [];
    layout.composerEnter(element, { invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } });
    const fire = (name, init) => { const k = press(name, body, init); element.listeners.get('keydown')(k.event); return k.prevented(); };

    assert.equal(fire('ArrowUp'), true);
    assert.equal(fire('ArrowDown'), true);
    assert.equal(fire('ArrowUp', { shiftKey: true }), false, 'Shift selects');
    assert.equal(fire('ArrowUp', { isComposing: true }), false, 'an input method keeps its keys');
    element.value = 'think\nhard';
    assert.equal(fire('ArrowUp'), false, 'a draft of several lines moves between them');
    element.value = 'look';
    classes.clear();
    assert.equal(fire('ArrowUp'), false, 'say, pose and the rest have no history');
    assert.deepEqual(calls, []);
});

// Safari reports the Enter that commits an IME candidate after compositionend: isComposing is false,
// and keyCode 229 is the only mark that the key belongs to the composition.
test('the Enter that commits an IME candidate in Safari (keyCode 229) does not send', () => {
    const { layout } = boot();
    const element = storyElement();
    const calls = [];
    layout.composerEnter(element, { invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } });
    const commit = press('Enter', body, { isComposing: false, keyCode: 229 });
    element.listeners.get('keydown')(commit.event);
    assert.deepEqual(calls, []);
    assert.equal(commit.prevented(), false);
});

test('exit keys ignore Shift, so a capital letter is typed where it belongs', () => {
    const { layout, listeners } = bootWithDialog(false);
    const calls = [];
    layout.registerExitKeys({ invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } }, ['n']);
    const shifted = press('N', body, { shiftKey: true });
    listeners.get('keydown')(shifted.event);
    assert.deepEqual(calls, []);
    assert.equal(shifted.prevented(), false);
});

test('a click outside a mention does nothing, and undelegating removes the listener', () => {
    const { layout } = boot();
    const element = storyElement();
    const calls = [];
    layout.delegateMentions(element, { invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } });
    element.listeners.get('click')({ button: 0, target: { closest: () => null }, preventDefault: () => assert.fail('not a mention') });
    layout.undelegateMentions(element);
    assert.equal(element.listeners.has('click'), false);
    assert.deepEqual(calls, []);
});

test('the compact-screen watch reports the screen now and on every turn, and stops when unwatched', () => {
    const queries = [];
    const context = vm.createContext({
        window: {
            matchMedia: media => {
                const listeners = new Set();
                const query = {
                    media,
                    matches: true,
                    addEventListener: (name, handler) => { assert.equal(name, 'change'); listeners.add(handler); },
                    removeEventListener: (name, handler) => listeners.delete(handler),
                    fire: matches => listeners.forEach(handler => handler({ matches })),
                    listeners
                };
                queries.push(query);
                return query;
            }
        },
        document: { addEventListener: () => { } },
        HTMLElement: class {}
    });
    vm.runInContext(readFileSync(new URL('js/layout.js', root), 'utf8'), context, { filename: 'js/layout.js' });
    const layout = context.window.sharpmushLayout;
    const calls = [];
    const ref = { invokeMethodAsync: (name, value) => { calls.push([name, value]); return Promise.resolve(); } };

    assert.equal(layout.watchCompactScreen(ref), true);
    assert.equal(queries[0].media, '(orientation: landscape) and (max-height: 32rem), (max-width: 760px)');
    queries[0].fire(false);
    assert.deepEqual(calls, [['OnCompactScreenChanged', false]]);

    // Watching again replaces the first watch rather than adding a second listener.
    layout.watchCompactScreen(ref);
    assert.equal(queries[0].listeners.size, 0);
    layout.unwatchCompactScreen();
    assert.equal(queries[1].listeners.size, 0);
    queries[1].fire(true);
    assert.equal(calls.length, 1);
});

test('the short-screen watch is the landscape half of the compact one, and is a watch of its own', () => {
    const queries = [];
    const context = vm.createContext({
        window: {
            matchMedia: media => {
                const listeners = new Set();
                const query = {
                    media,
                    matches: false,
                    addEventListener: (name, handler) => listeners.add(handler),
                    removeEventListener: (name, handler) => listeners.delete(handler),
                    fire: matches => listeners.forEach(handler => handler({ matches })),
                    listeners
                };
                queries.push(query);
                return query;
            }
        },
        document: { addEventListener: () => { } },
        HTMLElement: class {}
    });
    vm.runInContext(readFileSync(new URL('js/layout.js', root), 'utf8'), context, { filename: 'js/layout.js' });
    const layout = context.window.sharpmushLayout;
    const calls = [];
    const ref = { invokeMethodAsync: (name, value) => { calls.push([name, value]); return Promise.resolve(); } };

    layout.watchCompactScreen(ref);
    assert.equal(layout.watchShortScreen(ref), false);
    const [compact, short] = queries;
    assert.equal(short.media, '(orientation: landscape) and (max-height: 32rem)');
    assert.ok(compact.media.startsWith(short.media + ','), 'the short screen is the compact screen held sideways');

    short.fire(true);
    compact.fire(true);
    assert.deepEqual(calls, [['OnShortScreenChanged', true], ['OnCompactScreenChanged', true]]);

    // Unwatching one leaves the other listening.
    layout.unwatchShortScreen();
    assert.equal(short.listeners.size, 0);
    assert.equal(compact.listeners.size, 1);
    layout.unwatchCompactScreen();
    assert.equal(compact.listeners.size, 0);
});

test('nested modals hand focus back in turn: the inner to the outer, the outer to what opened it', () => {
    const { layout, document } = boot();
    const focused = [];
    const control = name => ({ isConnected: true, focus() { focused.push(name); } });

    document.activeElement = control('row');
    layout.rememberFocus();
    document.activeElement = control('sheet');
    layout.rememberFocus();

    layout.restoreFocus();
    layout.restoreFocus();
    assert.deepEqual(focused, ['sheet', 'row']);
});

test('a control gone from the page gets no focus back', () => {
    const { layout, document } = boot();
    let focused = false;
    document.activeElement = { isConnected: false, focus() { focused = true; } };
    layout.rememberFocus();
    layout.restoreFocus();
    assert.equal(focused, false);
});

// The account panel: Up, Down, Home and End move between its controls, skipping an inert level.
function panel(document, names, inertNames = []) {
    const listeners = {};
    const items = names.map(name => ({
        name,
        focus() { document.activeElement = this; },
        closest: selector => (selector === '[inert]' && inertNames.includes(name) ? {} : null)
    }));
    return {
        items,
        container: {
            addEventListener: (type, handler) => { listeners[type] = handler; },
            querySelectorAll: () => items
        },
        press(keyName) {
            let prevented = false;
            listeners.keydown({ key: keyName, preventDefault: () => { prevented = true; } });
            return prevented;
        }
    };
}

test('arrow keys move through the panel and wrap, Home and End go to the ends', () => {
    const { layout, document } = boot();
    const p = panel(document, ['switch', 'account', 'theme', 'logout'], ['back']);
    layout.arrowFocus(p.container);

    assert.equal(p.press('ArrowDown'), true, 'the page must not scroll');
    assert.equal(document.activeElement.name, 'switch', 'from the panel itself, the first control');
    p.press('ArrowUp');
    assert.equal(document.activeElement.name, 'logout', 'Up from the first wraps to the last');
    p.press('ArrowDown');
    assert.equal(document.activeElement.name, 'switch');
    p.press('End');
    assert.equal(document.activeElement.name, 'logout');
    p.press('Home');
    assert.equal(document.activeElement.name, 'switch');
    assert.equal(p.press('Tab'), false, 'Tab is left to the browser');
});

test('an inert level is skipped, and focusFirst lands on the visible one', () => {
    const { layout, document } = boot();
    const p = panel(document, ['switch', 'logout', 'back', 'alpha'], ['switch', 'logout']);
    layout.arrowFocus(p.container);
    layout.arrowFocus(p.container);

    layout.focusFirst(p.container);
    assert.equal(document.activeElement.name, 'back');
    p.press('ArrowDown');
    assert.equal(document.activeElement.name, 'alpha');
    p.press('ArrowDown');
    assert.equal(document.activeElement.name, 'back');
});

// Touch chrome's drawer: focus in, the rest of the shell inert, Escape closes, focus back to the opener.
function shellWith(document, touch) {
    const focused = [];
    const control = name => ({ name, isConnected: true, focus() { focused.push(name); document.activeElement = this; }, closest: () => null });
    const first = control('first link');
    const drawer = { querySelectorAll: () => [first], contains: node => node === drawer || node === first };
    const heading = { name: 'h1', attributes: {}, hasAttribute(n) { return n in this.attributes; }, setAttribute(n, v) { this.attributes[n] = v; }, focus() { focused.push('h1'); document.activeElement = this; } };
    const content = { inert: false, contains: () => false, classList: { contains: () => false } };
    const backdrop = { inert: false, contains: () => false, classList: { contains: name => name === 'phosphor-nav-backdrop' } };
    const drawerHost = { inert: false, contains: node => node === drawer, classList: { contains: () => false } };
    const shell = { children: [backdrop, drawerHost, content] };
    drawer.closest = selector => (selector === '.phosphor-shell' ? shell : null);
    document.querySelector = selector => (selector.includes('h1') ? heading : drawer);
    const keys = new Set();
    document.addEventListener = (name, handler) => { if (name === 'keydown') keys.add(handler); };
    document.removeEventListener = (name, handler) => { keys.delete(handler); };
    return { focused, control, content, backdrop, drawerHost, keys, touch, heading };
}

function bootTouch(touch) {
    const listeners = new Map();
    const context = vm.createContext({
        window: { matchMedia: () => ({ matches: touch }) },
        document: { addEventListener: (name, handler) => listeners.set(name, handler) },
        HTMLElement: class {}
    });
    vm.runInContext(readFileSync(new URL('js/layout.js', root), 'utf8'), context, { filename: 'js/layout.js' });
    return { layout: context.window.sharpmushLayout, document: context.document };
}

test('an open drawer takes focus, makes the page inert, closes on Escape and hands focus back', () => {
    const { layout, document } = bootTouch(true);
    const s = shellWith(document, true);
    const calls = [];
    document.activeElement = s.control('menu button');

    layout.openPanel('.phosphor-sidebar', { invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } });
    assert.deepEqual(s.focused, ['first link']);
    assert.equal(s.content.inert, true);
    assert.equal(s.backdrop.inert, false, 'tapping the backdrop still closes it');
    assert.equal(s.drawerHost.inert, false);

    let prevented = false;
    [...s.keys][0]({ key: 'Escape', preventDefault: () => { prevented = true; } });
    assert.deepEqual(calls, ['CloseMobilePanelsFromKey']);
    assert.ok(prevented);

    layout.closePanel(true);
    assert.equal(s.content.inert, false);
    assert.equal(s.keys.size, 0);
    assert.deepEqual(s.focused, ['first link', 'menu button']);
});

test('a drawer whose layout goes away lets go of the page, and the next drawer still hands focus back', () => {
    const { layout, document } = bootTouch(true);
    const s = shellWith(document, true);
    const ref = { invokeMethodAsync: () => Promise.resolve() };
    document.activeElement = s.control('menu button');
    layout.openPanel('.phosphor-sidebar', ref);

    layout.dropPanel();
    assert.equal(s.content.inert, false);
    assert.equal(s.keys.size, 0, 'Escape is not swallowed on the next layout');
    assert.deepEqual(s.focused, ['first link'], 'focus is left to the new page');

    document.activeElement = s.control('menu button');
    layout.openPanel('.phosphor-sidebar', ref);
    layout.closePanel(true);
    assert.deepEqual(s.focused, ['first link', 'first link', 'menu button']);
});

test('a drawer closed by a page change puts focus on the new page\'s heading, and a desktop is left alone', () => {
    const touch = bootTouch(true);
    const s = shellWith(touch.document, true);
    touch.document.activeElement = s.control('menu button');
    touch.layout.openPanel('.phosphor-sidebar', { invokeMethodAsync: () => Promise.resolve() });
    touch.layout.closePanel(false);
    assert.deepEqual(s.focused, ['first link', 'h1'], 'FocusOnNavigate could not reach the inert page, so the heading is focused here');
    assert.equal(s.heading.attributes.tabindex, '-1');
    assert.equal(touch.layout._focusReturns.length, 0, 'the opener is dropped, not left for the next modal');

    const desktop = bootTouch(false);
    const d = shellWith(desktop.document, false);
    desktop.layout.openPanel('.phosphor-sidebar', { invokeMethodAsync: () => Promise.resolve() });
    assert.deepEqual(d.focused, []);
    assert.equal(d.content.inert, false);
});

// Screen reader mode's review keys: Alt and a number in the command box reads a recent line again.
function reviewBox(on) {
    const listeners = {};
    return {
        dataset: on ? { reviewKeys: 'on' } : {},
        addEventListener: (type, handler) => { listeners[type] = handler; },
        press(init) {
            let prevented = false;
            listeners.keydown({ altKey: false, ctrlKey: false, metaKey: false, repeat: false, code: '', preventDefault: () => { prevented = true; }, ...init });
            return prevented;
        }
    };
}

test('Alt and a number reads that line back, 0 the tenth, and is not typed', () => {
    const { layout } = boot();
    const box = reviewBox(true);
    const asked = [];
    layout.reviewKeys(box, { invokeMethodAsync: (name, n) => { asked.push([name, n]); return Promise.resolve(); } });

    assert.equal(box.press({ altKey: true, code: 'Digit1' }), true, 'macOS would otherwise type a symbol');
    box.press({ altKey: true, code: 'Digit0' });
    assert.deepEqual(asked, [['ReviewLine', 1], ['ReviewLine', 10]]);
});

test('review keys are left alone with the mode off, with Ctrl or Cmd, held down, or on other keys', () => {
    const { layout } = boot();
    const asked = [];
    const ref = { invokeMethodAsync: name => { asked.push(name); return Promise.resolve(); } };

    const off = reviewBox(false);
    layout.reviewKeys(off, ref);
    assert.equal(off.press({ altKey: true, code: 'Digit1' }), false);

    const on = reviewBox(true);
    layout.reviewKeys(on, ref);
    for (const init of [{ altKey: true, ctrlKey: true, code: 'Digit1' }, { altKey: true, metaKey: true, code: 'Digit2' },
        { altKey: true, repeat: true, code: 'Digit3' }, { altKey: true, code: 'KeyA' }, { code: 'Digit4' }]) {
        assert.equal(on.press(init), false);
    }
    assert.deepEqual(asked, []);
});

// A small stand-in for the parsed markup spokenText walks: text nodes, and elements with attributes.
const text = data => ({ nodeType: 3, data });
function el(tagName, attributes, ...childNodes) {
    return { nodeType: 1, tagName, childNodes, getAttribute: name => attributes[name] ?? null };
}

test('a line is heard as its words: a separator\'s title, a picture\'s description, nothing hidden', () => {
    const { layout } = boot();
    const said = node => layout.withoutDrawing(layout._spoken(node));

    assert.equal(said(el('DIV', { role: 'separator', class: 'ms-rule' }, el('SPAN', {}, text('God posed')))), 'God posed.');
    assert.equal(said(el('SPAN', {}, text('Look: '), el('IMG', { alt: 'The logo', src: '/assets/logo.png' }))), 'Look: The logo');
    assert.equal(said(el('SPAN', {}, el('SPAN', { 'aria-hidden': 'true' }, text('*')), text('Mira'))), 'Mira');
    assert.equal(said(el('SPAN', { role: 'img', 'aria-label': 'A map of the pier' }, text('/\\_/\\'))), 'A map of the pier');
    assert.equal(said(el('SPAN', {}, text('one'), el('BR', {}), text('two'))), 'one two');
    assert.equal(said(el('SPAN', {}, el('SPAN', {}, text('Health')), el('METER', { value: '3' }), el('SPAN', {}, text('30%')))), 'Health 30%');
});

test('a table is heard cell by cell, a full stop after each row, field and list item', () => {
    const { layout } = boot();
    const row = (...cells) => el('TR', {}, ...cells.map(c => el('TD', {}, text(c))));
    const table = el('TABLE', {}, el('TBODY', {}, row('Name', 'Idle'), row('Mira', '3m'), row('Done!')));

    assert.equal(layout.withoutDrawing(layout._spoken(table)), 'Name Idle. Mira 3m. Done!');

    const box = el('FIELDSET', {}, el('LEGEND', {}, text('Kit')),
        el('DL', {}, el('DIV', {}, el('DT', {}, text('Sex:')), el('DD', {}, text('Male')))),
        el('UL', {}, el('LI', {}, text('Sword')), el('LI', {}, text('Shield'))));
    assert.equal(layout.withoutDrawing(layout._spoken(box)), 'Kit. Sex: Male. Sword. Shield.');
});

test('drawing is dropped from plain words, punctuation in a sentence is not', () => {
    const { layout } = boot();

    assert.equal(layout.withoutDrawing('═╡ God posed ╞════════'), 'God posed');
    assert.equal(layout.withoutDrawing('----------------------------------'), '');
    assert.equal(layout.withoutDrawing('Mail: 3 new ===== read with @mail'), 'Mail: 3 new read with @mail');
    assert.equal(layout.withoutDrawing('Wait... what?! -- no.'), 'Wait... what?! -- no.');
});

test('a tab list claims only the keys that move between its tabs', () => {
    const { layout } = boot();
    let handler;
    const list = { addEventListener: (name, h) => { handler = h; } };
    layout.tabKeys(list);
    layout.tabKeys(list);
    const press = key => { let prevented = false; handler({ key, preventDefault: () => { prevented = true; } }); return prevented; };

    for (const key of ['ArrowDown', 'ArrowUp', 'Home', 'End']) assert.equal(press(key), true, key);
    assert.equal(press('Tab'), false);
    assert.equal(press('a'), false);
});

test('the scene compose watch pins the page to the visible area while the keyboard is up, and lets go on dispose', async () => {
    const target = () => {
        const listeners = new Map();
        return {
            listeners,
            addEventListener: (name, handler) => listeners.set(name, handler),
            removeEventListener: (name, handler) => { if (listeners.get(name) === handler) listeners.delete(name); }
        };
    };
    const viewport = Object.assign(target(), { height: 800, offsetTop: 0 });
    const doc = Object.assign(target(), { activeElement: null, visibilityState: 'visible' });
    const win = Object.assign(target(), { innerHeight: 800, visualViewport: viewport });
    const context = vm.createContext({ window: win, document: doc, HTMLElement: class {}, setTimeout });
    vm.runInContext(readFileSync(new URL('js/layout.js', root), 'utf8'), context, { filename: 'js/layout.js' });
    const layout = context.window.sharpmushLayout;

    const classes = new Set();
    const style = new Map();
    const field = { tagName: 'TEXTAREA' };
    const page = Object.assign(target(), {
        contains: element => element === field,
        classList: { toggle: (name, on) => on ? classes.add(name) : classes.delete(name), remove: name => classes.delete(name) },
        style: { setProperty: (name, value) => style.set(name, value), removeProperty: name => style.delete(name) }
    });
    const calls = [];
    const watch = layout.watchSceneCompose(page, { invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } });

    // Focus lands in the compose field; the keyboard then takes the lower part of the screen.
    doc.activeElement = field;
    page.listeners.get('focusin')();
    await new Promise(resolve => setTimeout(resolve, 0));
    assert.equal(classes.has('scene-live-page--keyboard'), false);
    viewport.height = 420;
    viewport.offsetTop = 30;
    viewport.listeners.get('resize')();
    assert.equal(classes.has('scene-live-page--keyboard'), true);
    assert.equal(style.get('--vv-top'), '30px');
    assert.equal(style.get('--vv-height'), '420px');

    // A field outside the page leaves it alone.
    doc.activeElement = { tagName: 'INPUT' };
    viewport.listeners.get('scroll')();
    assert.equal(classes.has('scene-live-page--keyboard'), false);
    assert.equal(style.has('--vv-top'), false);

    // Coming back to the tab asks the page to read the draft again.
    doc.listeners.get('visibilitychange')();
    win.listeners.get('focus')();
    assert.deepEqual(calls, ['OnPageShown', 'OnPageShown']);

    doc.activeElement = field;
    viewport.listeners.get('resize')();
    watch.dispose();
    assert.equal(classes.has('scene-live-page--keyboard'), false);
    assert.equal(viewport.listeners.size, 0);
    assert.equal(page.listeners.size, 0);
    assert.equal(doc.listeners.size, 0);
    assert.equal(win.listeners.size, 0);
});

test('configuration focus finds a declared key, highlights its row and focuses its control', () => {
    const { layout, document } = boot();
    let focused = false, scrolled = false;
    const control = { disabled: false, getAttribute: () => null, focus: () => { focused = true; } };
    const row = { dataset: { configOption: 'Net.Port' }, setAttribute: () => {}, removeAttribute: () => {},
        querySelectorAll: () => [control], closest: () => null, scrollIntoView: () => { scrolled = true; } };
    document.querySelectorAll = selector => selector === '[data-config-option]' ? [row] : [];
    assert.equal(layout.focusConfigurationOption('Net.Port'), true);
    assert.equal(focused, true);
    assert.equal(scrolled, true);
    assert.equal(layout.focusConfigurationOption('missing'), false);
});

test('configuration focus treats an option key as data rather than a selector', () => {
    const { layout, document } = boot();
    document.querySelectorAll = selector => { assert.ok(['[data-config-option]', '[data-config-selected]'].includes(selector)); return []; };
    assert.equal(layout.focusConfigurationOption('x\"] button, input'), false);
});

test('terminal guide insertion refuses composition and a draft not yet delivered to Blazor', () => {
    const { layout } = boot();
    const events = new Map();
    const field = { value: '', dataset: {}, addEventListener: (name, handler) => events.set(name, handler) };
    assert.equal(layout.terminalInputBusy(null), true);
    assert.equal(layout.terminalInputBusy(field), true);
    layout.reviewKeys(field, { invokeMethodAsync: () => Promise.resolve() });
    assert.equal(layout.terminalInputBusy(field), false);
    events.get('compositionstart')();
    assert.equal(layout.terminalInputBusy(field), true);
    events.get('compositionend')();
    field.value = 'unfinished';
    assert.equal(layout.terminalInputBusy(field), true);
    field.value = '';
    assert.equal(layout.terminalInputBusy(field), false);
});

// The rail's groups scroll; the current page's button is scrolled into view, and only as far as it takes.
function railList(top, bottom, scrollTop, current) {
    return {
        scrollTop,
        getBoundingClientRect: () => ({ top, bottom }),
        querySelector: () => current === null ? null : { getBoundingClientRect: () => current },
    };
}

test('the rail scrolls the current page\'s button into view, with room beside it', () => {
    const { layout } = boot();
    const below = railList(100, 400, 0, { top: 420, bottom: 464 });
    layout.revealRailCurrent(below);
    assert.equal(below.scrollTop, 84);
    const above = railList(100, 400, 200, { top: 60, bottom: 104 });
    layout.revealRailCurrent(above);
    assert.equal(above.scrollTop, 140);
});

test('the rail leaves its groups where they are when the button shows or there is none', () => {
    const { layout } = boot();
    const shown = railList(100, 400, 30, { top: 200, bottom: 244 });
    layout.revealRailCurrent(shown);
    assert.equal(shown.scrollTop, 30);
    const none = railList(100, 400, 30, null);
    layout.revealRailCurrent(none);
    assert.equal(none.scrollTop, 30);
    layout.revealRailCurrent(null);
});

test('an open pop-out stays while its button shows, and closes once the rail scrolls it out of sight', () => {
    const { layout, document } = boot();
    const handlers = new Map();
    const list = {
        getBoundingClientRect: () => ({ top: 100, bottom: 400 }),
        addEventListener: (name, handler) => handlers.set(name, handler),
        removeEventListener: (name, handler) => { if (handlers.get(name) === handler) handlers.delete(name); },
    };
    let at = { top: 200, bottom: 244 };
    let focused = null;
    const button = { closest: () => list, getBoundingClientRect: () => at, focus: options => { focused = options; } };
    const link = {};
    document.activeElement = link;
    document.getElementById = id => id === 'rail-flyout-community' ? { contains: element => element === link } : null;
    const calls = [];
    const ref = { invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } };

    layout.closeOnRailScroll(button, 'rail-flyout-community', ref);
    handlers.get('scroll')();
    assert.deepEqual(calls, []);
    at = { top: 380, bottom: 424 };
    handlers.get('scroll')();
    assert.deepEqual(calls, ['OnRailScrolled']);
    assert.equal(focused?.preventScroll, true);
    assert.equal(handlers.has('scroll'), false);

    const watch = layout.closeOnRailScroll(button, 'rail-flyout-community', ref);
    watch.dispose();
    assert.equal(handlers.has('scroll'), false);
    layout.closeOnRailScroll({ closest: () => null }, 'x', ref).dispose();
});

// PopoverMenu (layout.js, menuOpen): the panel opens as a popover hung from its button. Escape is taken on the window
// before anything else, so it closes the menu on top wherever focus is, and nothing under it; a press on an open
// menu's button closes it and the click after it is stopped, so the button does not open it again.
function bootPopovers() {
    const windowListeners = [];
    const context = vm.createContext({
        window: {
            matchMedia: () => ({ matches: false }),
            innerWidth: 1000,
            innerHeight: 800,
            CSS: { supports: () => true },
            addEventListener: (name, handler, capture) => windowListeners.push({ name, handler, capture }),
            removeEventListener: (name, handler) => {
                const at = windowListeners.findIndex(entry => entry.name === name && entry.handler === handler);
                if (at >= 0) windowListeners.splice(at, 1);
            }
        },
        document: { addEventListener: () => { }, activeElement: null },
        HTMLElement: class {}
    });
    vm.runInContext(readFileSync(new URL('js/layout.js', root), 'utf8'), context, { filename: 'js/layout.js' });
    const fire = (name, init) => {
        let prevented = false, stopped = false;
        const event = {
            isComposing: false, defaultPrevented: false, ...init,
            preventDefault: () => { prevented = true; }, stopPropagation: () => { stopped = true; }
        };
        windowListeners.filter(entry => entry.name === name).forEach(entry => entry.handler(event));
        return { prevented, stopped };
    };
    const press = (target, init = {}) => fire('keydown', { key: 'Escape', target, ...init });
    return { layout: context.window.sharpmushLayout, windowListeners, press, fire, document: context.document };
}

function element(inside = [], dialog = false) {
    const node = {
        isConnected: true,
        open: false,
        toggles: [],
        dataset: {},
        style: { props: {}, setProperty(name, value) { this.props[name] = value; }, removeProperty(name) { delete this.props[name]; } },
        querySelector: () => null,
        querySelectorAll: () => inside.filter(child => child.tagName === 'BUTTON'),
        contains: other => other === node || inside.some(child => child === other || (child.contains && child !== node && child.contains(other))),
        closest: selector => dialog && selector.includes('dialog') ? {} : null,
        matches: selector => selector === ':popover-open' && node.open,
        addEventListener: (name, handler) => { if (name === 'beforetoggle') node.toggles.push(handler); },
        showPopover: () => { node.open = true; node.toggles.forEach(handler => handler({ newState: 'open' })); },
        hidePopover: () => { node.toggles.forEach(handler => handler({ newState: 'closed' })); node.open = false; },
        focus: () => { }
    };
    return node;
}

function button() {
    const node = element();
    node.tagName = 'BUTTON';
    node.getBoundingClientRect = () => ({ top: 100, left: 600, width: 40, height: 30, bottom: 130, right: 640 });
    return node;
}

// A menu's wrapper: its button, then its panel.
function wrapped() {
    const activator = button();
    const panel = element();
    const wrap = element([activator, panel]);
    return { wrap, panel, activator };
}

function menu() {
    const calls = [];
    return { calls, dotnetRef: { invokeMethodAsync: name => { calls.push(name); return Promise.resolve(); } } };
}

test('a menu opens as a popover hung from its button by the sides its Origin pair names', () => {
    const { layout } = bootPopovers();
    const { wrap, panel, activator } = wrapped();
    panel.dataset.anchorOrigin = 'bottom-right';
    panel.dataset.transformOrigin = 'top-right';
    layout.menuOpen(wrap, panel, menu().dotnetRef);

    assert.equal(panel.open, true);
    assert.match(activator.style.props['anchor-name'], /^--kit-menu-\d+$/);
    assert.equal(panel.style.props['position-anchor'], activator.style.props['anchor-name']);
    assert.equal(panel.style.props.top, 'anchor(bottom)');
    assert.equal(panel.style.props.right, 'anchor(right)');
    assert.equal(panel.style.props.translate, undefined);
    assert.equal(panel.style.props['position-try-fallbacks'], 'flip-block, flip-inline, flip-block flip-inline');
});

test('a centred side shifts the panel by half its size', () => {
    const { layout } = bootPopovers();
    const { wrap, panel } = wrapped();
    panel.dataset.anchorOrigin = 'center-right';
    panel.dataset.transformOrigin = 'center-left';
    layout.menuOpen(wrap, panel, menu().dotnetRef);

    assert.equal(panel.style.props.top, 'anchor(center)');
    assert.equal(panel.style.props.left, 'anchor(right)');
    assert.equal(panel.style.props.translate, '0px -50%');
    assert.equal(panel.style.props['position-try-fallbacks'], 'flip-inline');
});

test('a panel that fits on neither side of its button is moved just enough to be on the screen', () => {
    const { layout } = bootPopovers();
    const { wrap, panel } = wrapped();
    panel.dataset.anchorOrigin = 'center-right';
    panel.dataset.transformOrigin = 'center-left';
    panel.getBoundingClientRect = () => ({ top: 550, bottom: 1025, left: 62, right: 222 });
    layout.menuOpen(wrap, panel, menu().dotnetRef);

    assert.equal(panel.style.props.translate, 'calc(0px + 0px) calc(-50% + -233px)');
});

test('when its button moves, an open panel is moved onto the screen again from where the browser hangs it', () => {
    const { layout, fire } = bootPopovers();
    const { wrap, panel } = wrapped();
    panel.dataset.anchorOrigin = 'center-right';
    panel.dataset.transformOrigin = 'center-left';
    panel.getBoundingClientRect = () => ({ top: 550, bottom: 1025, left: 62, right: 222 });
    layout.menuOpen(wrap, panel, menu().dotnetRef);
    assert.equal(panel.style.props.translate, 'calc(0px + 0px) calc(-50% + -233px)');

    // The page scrolls: the button is higher, and the panel hung from it fits as it is.
    panel.getBoundingClientRect = () => ({ top: 63, bottom: 538, left: 62, right: 222 });
    fire('scroll', { target: {} });
    assert.equal(panel.style.props.translate, '0px -50%');
});

test('without anchor positioning the panel is placed from the button, and turned over where the screen runs out', () => {
    const { layout } = bootPopovers();
    const view = { width: 1000, height: 800 };
    const at = { top: 100, left: 600, width: 40, height: 30 };
    const below = layout.menuSpot('bottom', 'right', 'top', 'right', at, { width: 200, height: 300 }, view);
    assert.equal(below.top, 130);
    assert.equal(below.left, 440);

    const low = { top: 700, left: 600, width: 40, height: 30 };
    const above = layout.menuSpot('bottom', 'right', 'top', 'right', low, { width: 200, height: 300 }, view);
    assert.equal(above.top, 400);

    const edge = { top: 100, left: 10, width: 40, height: 30 };
    const kept = layout.menuSpot('bottom', 'right', 'top', 'right', edge, { width: 200, height: 300 }, view);
    assert.equal(kept.left, 10);
});

test('the browser closing the panel (a click outside) tells the menu, and closing it ourselves does not', () => {
    const { layout } = bootPopovers();
    const { wrap, panel } = wrapped();
    const open = menu();
    layout.menuOpen(wrap, panel, open.dotnetRef);
    panel.hidePopover();
    assert.deepEqual(open.calls, ['CloseFromBrowser']);

    layout.menuOpen(wrap, panel, open.dotnetRef);
    layout.menuClose(wrap, panel);
    assert.equal(panel.open, false);
    assert.deepEqual(open.calls, ['CloseFromBrowser']);
});

test('a press on an open menu\'s button closes it, and the click after it is not passed on', () => {
    const { layout, fire } = bootPopovers();
    const { wrap, panel, activator } = wrapped();
    const open = menu();
    layout.menuOpen(wrap, panel, open.dotnetRef);

    fire('pointerdown', { target: activator });
    assert.equal(panel.open, false);
    assert.deepEqual(open.calls, ['CloseFromBrowser']);
    const click = fire('click', { target: activator });
    assert.equal(click.prevented, true);
    assert.equal(click.stopped, true);

    assert.equal(fire('click', { target: activator }).stopped, false);
    assert.equal(fire('pointerdown', { target: element() }).stopped, false);
});

test('Escape with focus left in a field closes the open menu, and the field never sees the key', () => {
    const { layout, press } = bootPopovers();
    const { wrap, panel } = wrapped();
    const format = menu();
    layout.menuOpen(wrap, panel, format.dotnetRef);

    const result = press(element());

    assert.deepEqual(format.calls, ['CloseFromBrowser']);
    assert.equal(panel.open, false);
    assert.equal(result.prevented, true);
    assert.equal(result.stopped, true);
});

test('with one menu over another, Escape closes only the one on top', () => {
    const { layout, press } = bootPopovers();
    const outerMenu = wrapped(), innerMenu = wrapped();
    const outer = menu(), inner = menu();
    layout.menuOpen(outerMenu.wrap, outerMenu.panel, outer.dotnetRef);
    layout.menuOpen(innerMenu.wrap, innerMenu.panel, inner.dotnetRef);

    press(element());
    assert.deepEqual(inner.calls, ['CloseFromBrowser']);
    assert.deepEqual(outer.calls, []);

    press(element());
    assert.deepEqual(outer.calls, ['CloseFromBrowser']);
});

test('focus in the top panel, a dialog, a composition or another handler keeps its own Escape', () => {
    const { layout, press } = bootPopovers();
    const field = element();
    const activator = button();
    const panel = element([field]);
    const wrap = element([activator, panel]);
    const open = menu();
    layout.menuOpen(wrap, panel, open.dotnetRef);

    assert.equal(press(field).stopped, false);
    assert.equal(press(element([], true)).stopped, false);
    assert.equal(press(element(), { isComposing: true }).stopped, false);
    assert.equal(press(element(), { defaultPrevented: true }).stopped, false);
    assert.equal(press(element(), { key: 'Enter' }).stopped, false);
    assert.deepEqual(open.calls, []);
});

test('with every menu closed or gone, Escape is left alone and its listener goes', () => {
    const { layout, windowListeners, press } = bootPopovers();
    const kept = wrapped(), gone = wrapped();
    const open = menu(), removed = menu();
    layout.menuOpen(kept.wrap, kept.panel, open.dotnetRef);
    layout.menuOpen(gone.wrap, gone.panel, removed.dotnetRef);
    gone.panel.isConnected = false;

    press(element());
    assert.deepEqual(removed.calls, []);
    assert.deepEqual(open.calls, ['CloseFromBrowser']);

    layout.menuClose(null, kept.panel);
    assert.equal(windowListeners.some(entry => entry.name === 'keydown'), false);
    assert.equal(press(element()).stopped, false);
});

// Play's settings menu (data-fit-play-settings) fits above the on-screen keyboard: it scrolls inside the space still
// visible, and on an iPad in landscape, where Safari pans the page but the menu stays put, it moves up into that space.
function bootFit({ iPad, viewport, innerHeight = 800 }) {
    const listeners = new Set();
    const on = name => (event, handler) => listeners.add(`${name}:${event}`);
    const off = name => (event) => listeners.delete(`${name}:${event}`);
    const visualViewport = { ...viewport, addEventListener: on('viewport'), removeEventListener: off('viewport') };
    const context = vm.createContext({
        window: { innerHeight, visualViewport, matchMedia: () => ({ matches: false }), addEventListener: on('window'), removeEventListener: off('window') },
        document: { addEventListener: () => { }, activeElement: null },
        navigator: { userAgent: iPad ? 'Mozilla/5.0 (iPad; CPU OS 26_0 like Mac OS X)' : 'Mozilla/5.0 (Linux; Android 15)', platform: '', maxTouchPoints: 5 },
        matchMedia: () => ({ matches: true }),
        requestAnimationFrame: callback => { callback(); return 1; },
        cancelAnimationFrame: () => { },
        ResizeObserver: class { observe() { listeners.add('resize'); } disconnect() { listeners.delete('resize'); } },
        HTMLElement: class {}
    });
    vm.runInContext(readFileSync(new URL('js/layout.js', root), 'utf8'), context, { filename: 'js/layout.js' });
    const properties = new Map();
    const body = {
        isConnected: true,
        style: { translate: '', setProperty: (name, value) => properties.set(name, value), removeProperty: name => properties.delete(name) },
        getBoundingClientRect: () => ({ top: 350 + (Number.parseFloat(body.style.translate.split(' ')[1]) || 0) })
    };
    const panel = {
        isConnected: true, contains: () => false, open: false, dataset: {},
        style: { setProperty: () => { }, removeProperty: () => { } },
        matches: selector => selector === ':popover-open' && panel.open,
        showPopover: () => { panel.open = true; },
        hidePopover: () => { panel.open = false; },
        querySelector: selector => selector === '[data-fit-play-settings]' ? body : null,
        querySelectorAll: () => [],
        // The menu's own toggle listener stays with the panel for its life; the fitting ones are what is counted.
        addEventListener: (event, handler) => { if (event !== 'beforetoggle') on('panel')(event, handler); },
        removeEventListener: off('panel')
    };
    return { layout: context.window.sharpmushLayout, panel, body, properties, listeners };
}

test('with the keyboard up, the settings menu scrolls within what is still visible below it', () => {
    const { layout, panel, body, properties } = bootFit({ iPad: false, viewport: { height: 400, offsetTop: 300, scale: 1 } });
    layout.menuOpen({ contains: () => false, querySelectorAll: () => [] }, panel, menu().dotnetRef);

    assert.equal(body.style.translate, '');
    assert.equal(properties.get('--play-settings-height'), '338px');
});

test('on an iPad in landscape the settings menu moves up above the keyboard, and closing puts it back', () => {
    const { layout, panel, body, properties, listeners } = bootFit({ iPad: true, viewport: { height: 400, offsetTop: 300, scale: 1 } });
    layout.menuOpen({ contains: () => false, querySelectorAll: () => [] }, panel, menu().dotnetRef);

    assert.equal(body.style.translate, '0px -102px');
    assert.equal(properties.get('--play-settings-height'), '84px');

    layout.menuClose(null, panel);
    assert.equal(body.style.translate, '');
    assert.equal(properties.size, 0);
    // Only the page-long press and click listeners are left (_menuPress).
    assert.deepEqual([...listeners].sort(), ['window:click', 'window:pointerdown']);
});

// Right-click menus (layout.js, contextMenus): a contextmenu over an element marked data-context-menu presses the menu
// button inside it and hangs the menu from the pointer, except where the browser's menu is more use.
function node(tag, attrs = {}, children = []) {
    const self = {
        tagName: tag.toUpperCase(),
        attrs,
        children,
        parent: null,
        isConnected: true,
        disabled: !!attrs.disabled,
        clicks: 0,
        focused: 0,
        style: { props: {}, setProperty(name, value) { this.props[name] = value; }, removeProperty(name) { delete this.props[name]; } },
        dataset: {},
        hasAttribute: name => name in attrs,
        getAttribute: name => attrs[name] ?? null,
        setAttribute: (name, value) => { attrs[name] = value; },
        matches(selector) {
            return selector.split(',').map(part => part.trim()).some(part => {
                if (part.endsWith(':not([disabled])')) {
                    if (self.disabled) return false;
                    part = part.slice(0, -':not([disabled])'.length);
                }
                const found = /^([a-z]*)(?:\[([a-z-]+)(?:="([^"]*)")?\])?$/.exec(part);
                if (!found) return false;
                const [, name, attr, value] = found;
                if (name && name.toUpperCase() !== self.tagName) return false;
                if (attr && !(attr in attrs)) return false;
                if (attr && value !== undefined && attrs[attr] !== value) return false;
                return true;
            });
        },
        closest(selector) {
            for (let at = self; at; at = at.parent) if (at.matches(selector)) return at;
            return null;
        },
        contains(other) {
            for (let at = other; at; at = at.parent) if (at === self) return true;
            return false;
        },
        querySelector(selector) {
            for (const child of self.children) {
                if (child.matches(selector)) return child;
                const deeper = child.querySelector(selector);
                if (deeper) return deeper;
            }
            return null;
        },
        querySelectorAll(selector) {
            const all = [];
            const walk = at => at.children.forEach(child => { if (child.matches(selector)) all.push(child); walk(child); });
            walk(self);
            return all;
        },
        getBoundingClientRect: () => ({ top: 200, left: 40, width: 180, height: 32, bottom: 232, right: 220 }),
        click() { self.clicks++; if (self.onClick) self.onClick(); },
        focus() { self.focused++; context.document.activeElement = self; },
        appendChild(child) { child.parent = self; self.children.push(child); }
    };
    let context;
    self.bind = ctx => { context = ctx; children.forEach(child => child.bind(ctx)); return self; };
    children.forEach(child => { child.parent = self; });
    return self;
}

function bootContext() {
    const listeners = new Map();
    const windowListeners = [];
    const body = node('body');
    const document = {
        body,
        activeElement: body,
        addEventListener: (name, handler) => listeners.set(name, handler),
        createElement: tag => node(tag).bind(context)
    };
    const context = vm.createContext({
        window: {
            matchMedia: () => ({ matches: false }),
            innerWidth: 1000,
            innerHeight: 800,
            CSS: { supports: () => true },
            getSelection: () => context.selection,
            addEventListener: (name, handler, capture) => windowListeners.push({ name, handler, capture }),
            removeEventListener: (name, handler) => {
                const at = windowListeners.findIndex(entry => entry.name === name && entry.handler === handler);
                if (at >= 0) windowListeners.splice(at, 1);
            }
        },
        document,
        selection: null,
        HTMLElement: class {}
    });
    body.bind(context);
    vm.runInContext(readFileSync(new URL('js/layout.js', root), 'utf8'), context, { filename: 'js/layout.js' });
    const layout = context.window.sharpmushLayout;
    layout.contextMenus();
    layout.contextMenus();
    const contextmenu = (target, init = {}) => {
        let prevented = false;
        listeners.get('contextmenu')({
            target, clientX: 300, clientY: 400, button: 2, pointerType: 'mouse', shiftKey: false, defaultPrevented: false,
            ...init, preventDefault: () => { prevented = true; }
        });
        return prevented;
    };
    const fire = (name, init) => windowListeners.filter(entry => entry.name === name).forEach(entry => entry.handler({ ...init }));
    const keydown = init => listeners.get('keydown')({ ...init });
    return { layout, context, document, contextmenu, fire, keydown };
}

// A row whose click does something else, with a hidden menu button beside it, and a word and a link inside the row.
function contextRow(ctx) {
    const word = node('span');
    const link = node('a', { href: '/wiki/x' });
    const field = node('input');
    const skipped = node('span');
    const skip = node('div', { 'data-context-skip': '' }, [skipped]);
    const row = node('button', {}, [word, link, field, skip]);
    const trigger = node('button', { 'data-context-trigger': '', tabindex: '-1' });
    const item = node('button');
    const panel = node('div', {}, [item]);
    panel.open = false;
    panel.toggles = [];
    panel.matches = selector => (selector === ':popover-open' ? panel.open : false);
    panel.addEventListener = (name, handler) => { if (name === 'beforetoggle') panel.toggles.push(handler); };
    panel.showPopover = () => { panel.open = true; };
    panel.hidePopover = () => { panel.toggles.forEach(handler => handler({ newState: 'closed' })); panel.open = false; };
    const wrap = node('div', {}, [trigger, panel]);
    const host = node('div', { 'data-context-menu': '' }, [row, wrap]).bind(ctx.context);
    ctx.document.body.appendChild(host);
    trigger.onClick = () => ctx.layout.menuOpen(wrap, panel, menu().dotnetRef);
    return { host, row, word, link, field, skipped, trigger, wrap, panel, item };
}

test('a right-click on a marked row opens its menu at the pointer instead of the browser menu', () => {
    const ctx = bootContext();
    const { word, trigger, panel } = contextRow(ctx);
    assert.equal(ctx.contextmenu(word), true);
    assert.equal(trigger.clicks, 1);
    assert.equal(panel.open, true);
    const point = ctx.document.body.children.find(child => child.className === 'kit-context-point');
    assert.ok(point, 'a point is placed at the pointer');
    assert.equal(point.style.left, '300px');
    assert.equal(point.style.top, '400px');
    assert.equal(panel.style.props['position-anchor'], point.style.props['anchor-name']);
    assert.equal(panel.style.props.top, 'anchor(top)');
    assert.equal(panel.style.props.left, 'anchor(left)');
});

test('the browser menu stays with Shift, selected text, a field, a link, a skipped region, or one already taken', () => {
    const ctx = bootContext();
    const { word, link, field, skipped, trigger } = contextRow(ctx);
    assert.equal(ctx.contextmenu(word, { shiftKey: true }), false);
    assert.equal(ctx.contextmenu(link), false);
    assert.equal(ctx.contextmenu(field), false);
    assert.equal(ctx.contextmenu(skipped), false);
    assert.equal(ctx.contextmenu(word, { defaultPrevented: true }), false);
    ctx.context.selection = { isCollapsed: false, toString: () => 'some words' };
    assert.equal(ctx.contextmenu(word), false);
    ctx.context.selection = { isCollapsed: true, toString: () => '' };
    assert.equal(ctx.contextmenu(word), true);
    assert.equal(trigger.clicks, 1);
});

test('outside a marked element, or with its menu disabled, the browser menu stays', () => {
    const ctx = bootContext();
    const loose = node('span').bind(ctx.context);
    ctx.document.body.appendChild(loose);
    assert.equal(ctx.contextmenu(loose), false);
    const { word, trigger } = contextRow(ctx);
    trigger.disabled = true;
    assert.equal(ctx.contextmenu(word), false);
    assert.equal(trigger.clicks, 0);
});

test('the menu key opens the menu below the focused row, moves focus into it, and gives focus back on close', () => {
    const ctx = bootContext();
    const { row, trigger, panel, item, wrap } = contextRow(ctx);
    row.focus();
    assert.equal(ctx.contextmenu(row, { clientX: 0, clientY: 0, button: 0, pointerType: '' }), true);
    assert.equal(trigger.clicks, 1);
    const point = ctx.document.body.children.find(child => child.className === 'kit-context-point');
    assert.equal(point.style.left, '40px');
    assert.equal(point.style.top, '232px');
    assert.equal(ctx.document.activeElement, item);
    ctx.layout.menuClose(wrap, panel);
    assert.equal(ctx.document.activeElement, row);
    assert.equal(trigger.focused, 0, 'the hidden button never takes focus');
});

test('a second right-click moves an open menu to the pointer rather than closing it', () => {
    const ctx = bootContext();
    const { word, trigger, panel } = contextRow(ctx);
    ctx.contextmenu(word);
    assert.equal(ctx.contextmenu(word, { clientX: 500, clientY: 120 }), true);
    assert.equal(trigger.clicks, 1);
    assert.equal(panel.open, true);
    const point = ctx.document.body.children.find(child => child.className === 'kit-context-point');
    assert.equal(point.style.left, '500px');
    assert.equal(point.style.top, '120px');
});

test('the menu key on an open menu moves focus into it', () => {
    const ctx = bootContext();
    const { word, row, item } = contextRow(ctx);
    ctx.contextmenu(word);
    row.focus();
    ctx.keydown({ key: 'ContextMenu' });
    assert.equal(ctx.contextmenu(row, { clientX: 0, clientY: 0, button: 0 }), true);
    assert.equal(ctx.document.activeElement, item);
});

test('a key the browser kept for a field is not taken for the next right-click', () => {
    const ctx = bootContext();
    const { field, word } = contextRow(ctx);
    ctx.keydown({ key: 'ContextMenu' });
    assert.equal(ctx.contextmenu(field), false);
    ctx.contextmenu(word);
    const point = ctx.document.body.children.find(child => child.className === 'kit-context-point');
    assert.equal(point.style.left, '300px');
    assert.equal(point.style.top, '400px');
});

test('a menu opened from its own button keeps hanging from the button, and a scroll leaves a pointer menu open', () => {
    const ctx = bootContext();
    const { trigger, panel, word } = contextRow(ctx);
    trigger.click();
    assert.equal(panel.style.props['position-anchor'], trigger.style.props['anchor-name']);
    ctx.layout.menuClose(null, panel);
    // New output scrolling Play's panes under it does not close it.
    ctx.contextmenu(word);
    ctx.fire('scroll', { target: {} });
    assert.equal(panel.open, true);
});

test('closed after a choice, a menu opened on the words of a row gives focus to the row, not to the hidden button', () => {
    const ctx = bootContext();
    const { word, row, trigger, panel, wrap, item } = contextRow(ctx);
    trigger.attrs['aria-hidden'] = 'true';
    ctx.contextmenu(word);
    item.focus();
    ctx.layout.menuClose(wrap, panel);
    assert.equal(ctx.document.activeElement, row);
    assert.equal(trigger.focused, 0);
});

test('a right-click its menu did not open from is forgotten, so a later click opens the menu by its button', () => {
    const ctx = bootContext();
    const timers = [];
    ctx.context.window.setTimeout = callback => timers.push(callback);
    const { word, trigger, panel } = contextRow(ctx);
    trigger.onClick = () => { };
    ctx.contextmenu(word);
    timers.forEach(callback => callback());
    trigger.onClick = null;
    ctx.layout.menuOpen(trigger.parent, panel, menu().dotnetRef);
    assert.equal(panel.style.props['position-anchor'], trigger.style.props['anchor-name']);
});

test('Shift+F10 is the keyboard even when the browser sends a position and a mouse button with it', () => {
    const ctx = bootContext();
    const { row, panel, item, wrap } = contextRow(ctx);
    row.focus();
    ctx.keydown({ key: 'F10', shiftKey: true });
    assert.equal(ctx.contextmenu(row, { clientX: 130, clientY: 216, button: 0, pointerType: 'mouse', shiftKey: true }), true);
    const point = ctx.document.body.children.find(child => child.className === 'kit-context-point');
    assert.equal(point.style.top, '232px');
    assert.equal(ctx.document.activeElement, item);
    ctx.layout.menuClose(wrap, panel);
    assert.equal(ctx.document.activeElement, row);
});

test('an open hover preview in the element gives way to the menu and stays dismissed', () => {
    const ctx = bootContext();
    const { host, word } = contextRow(ctx);
    const card = node('div', { 'data-hover-card': 'start' });
    let hidden = 0;
    card.matches = selector => selector === ':popover-open' || selector === '[data-hover-card]';
    card.hidePopover = () => { hidden++; };
    const hover = node('div', { 'data-hover-host': '' }, [card]).bind(ctx.context);
    host.appendChild(hover);
    ctx.contextmenu(word);
    assert.equal(hidden, 1);
    assert.equal(hover.__hoverDismissed, true);
});

test('the theme painted while loading goes once the page has its own', () => {
    const { layout, document } = boot();
    const attributes = { 'data-texture': 'galaxy' };
    let painted = { remove: () => { painted = null; } };
    document.documentElement = { setAttribute: (name, value) => { attributes[name] = value; } };
    document.getElementById = id => id === 'sharp-theme-boot' ? painted : null;

    layout.applyThemeParts({ texture: 'grain', scheme: 'dark' });
    assert.deepEqual(attributes, { 'data-texture': 'grain', 'data-scheme': 'dark' });
    assert.equal(painted, null);

    layout.applyThemeParts({ texture: 'none' });
    assert.equal(attributes['data-texture'], 'none');
});

// index.html's boot script, run against the two stores a tab reads.
function paintBoot({ tab = {}, browser = {}, light = false }) {
    const html = readFileSync(new URL('index.html', root), 'utf8');
    const start = html.lastIndexOf('<script>', html.indexOf('sharp-theme-boot')) + '<script>'.length;
    const script = html.slice(start, html.indexOf('</script>', start));
    const store = values => ({ getItem: key => key in values ? JSON.stringify({ Css: values[key], Parts: {} }) : null });
    const styles = [];
    vm.runInNewContext(script, {
        window: { matchMedia: () => ({ matches: light }) },
        sessionStorage: store(tab),
        localStorage: store(browser),
        document: { createElement: () => ({}), head: { appendChild: style => styles.push(style) }, documentElement: { setAttribute() {} } }
    });
    return styles.find(style => style.id === 'sharp-theme-boot')?.textContent;
}

test('a reloaded tab paints its own theme, and a new tab the one the browser used last', () => {
    const browser = { 'sharp-theme': 'other tab', 'sharp-theme-light': 'other tab, light' };
    assert.equal(paintBoot({ tab: { 'sharp-theme': 'mine' }, browser }), 'mine');
    assert.equal(paintBoot({ tab: { 'sharp-theme': 'mine' }, browser, light: true }), 'mine');
    assert.equal(paintBoot({ tab: { 'sharp-theme': 'mine', 'sharp-theme-light': 'mine, light' }, browser, light: true }), 'mine, light');
    assert.equal(paintBoot({ browser }), 'other tab');
    assert.equal(paintBoot({ browser, light: true }), 'other tab, light');
});
