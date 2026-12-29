import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// portal-interop.js, the World map's part: measuring the frame to fit a map in it, keeping the middle of the view
// where it was across a zoom, and bringing a room to the middle of the view.
const root = new URL('../../SharpMUSH.Client/wwwroot/', import.meta.url);

// Listeners by event name, on a stand-in for window or an element.
function listening(target = {}) {
    target.listeners = {};
    target.addEventListener = (name, fn, options) => {
        (target.listeners[name] ??= []).push({ fn, once: options?.once });
    };
    target.removeEventListener = (name, fn) => {
        target.listeners[name] = (target.listeners[name] ?? []).filter(entry => entry.fn !== fn);
    };
    target.fire = (name, event) => {
        const entries = [...(target.listeners[name] ?? [])];
        target.listeners[name] = entries.filter(entry => !entry.once);
        for (const entry of entries) entry.fn(event);
    };
    return target;
}

function load(styles = new Map(), reducedMotion = false, playerStill = false, editBar = null) {
    const frames = [];
    const window = listening({
        matchMedia: () => ({ matches: reducedMotion }),
        requestAnimationFrame: fn => frames.push(fn),
        setTimeout: () => {},
        frames,
    });
    const context = vm.createContext({ window, getComputedStyle: el => styles.get(el) ?? {}, CSS: { escape: text => text }, document: { activeElement: null, querySelector: () => editBar, documentElement: { dataset: playerStill ? { reduceMotion: 'on' } : {} }, createElement: () => ({ style: {}, setAttribute() {}, remove() {} }) } });
    vm.runInContext(readFileSync(new URL('js/portal-interop.js', root), 'utf8'), context, { filename: 'js/portal-interop.js' });
    window.SharpMUSH.window = window;
    return window.SharpMUSH;
}

// A frame clientWidth x clientHeight scrolled to (left, top), holding a figure width x height.
function frame({ clientWidth, clientHeight, left = 0, top = 0 }, figure) {
    return {
        clientWidth, clientHeight, clientLeft: 0, clientTop: 0, scrollLeft: left, scrollTop: top,
        scrollHeight: Math.max(clientHeight, figure.height),
        style: { set: {}, setProperty(name, value) { this.set[name] = value; } },
        // A figure smaller than its frame is centred in it.
        firstElementChild: {
            offsetWidth: figure.width, offsetHeight: figure.height,
            getBoundingClientRect() {
                const x = Math.max(0, (clientWidth - this.offsetWidth) / 2), y = Math.max(0, (clientHeight - this.offsetHeight) / 2);
                return { left: x, top: y, right: x + this.offsetWidth, bottom: y + this.offsetHeight };
            },
        },
        getBoundingClientRect: () => ({ left: 0, top: 0 }),
        scrollTo(to) { this.scrolled = to; },
        scrollIntoView(how) { this.intoView = how; },
    };
}

test('a frame has its own size for the drawing, less the room kept below it', () => {
    // The frame's height is fixed, so a fit measures it rather than the drawing it holds.
    const el = frame({ clientWidth: 1200, clientHeight: 700 }, { width: 500, height: 280 });
    const map = load(new Map([[el.firstElementChild, { marginBottom: '28px' }]]));

    assert.deepEqual([...map.mapFrameSize(el)], [1200, 672]);
});

test('zooming in keeps the middle of the view where it was', () => {
    // Drawing 2000 x 1000, view 1000 x 500 at (500, 250): the middle is (1000, 500). Doubled, that is (2000, 1000).
    const el = frame({ clientWidth: 1000, clientHeight: 500, left: 500, top: 250 }, { width: 4000, height: 2000 });
    const map = load();

    map.mapRescale(el, 2);

    assert.equal(el.scrollLeft, 1500);
    assert.equal(el.scrollTop, 750);
});

test('a drawing that was narrower than its frame was centred in it, so its middle is its own', () => {
    // Drawing 600 wide in a 1000-wide frame sat 200 in; its middle (300) doubles to 600 in a 1200-wide drawing.
    const el = frame({ clientWidth: 1000, clientHeight: 500 }, { width: 1200, height: 800 });
    const map = load();

    map.mapRescale(el, 2);

    assert.equal(el.scrollLeft, 100);
});

test('a drawing taller than its frame keeps the frame\'s middle still', () => {
    // A 528-tall frame with 28 kept below, scrolled to 100 over a 1000-tall drawing: its middle (264) is at 364,
    // which doubles to 728 and shows from 464.
    const el = frame({ clientWidth: 1000, clientHeight: 528, top: 100 }, { width: 2000, height: 2000 });
    const map = load(new Map([[el.firstElementChild, { marginBottom: '28px' }]]));

    map.mapRescale(el, 2);

    assert.equal(el.scrollTop, 464);
});

test('a drawing that was shorter than its frame was centred in it, so its middle is its own', () => {
    // Drawing 300 tall in a 528-tall frame with 28 kept below sat 100 down; its middle (150) doubles to 300 in a
    // 600-tall drawing, which the frame's middle (250) shows from 50.
    const el = frame({ clientWidth: 1000, clientHeight: 528 }, { width: 2000, height: 600 });
    const map = load(new Map([[el.firstElementChild, { marginBottom: '28px' }]]));

    map.mapRescale(el, 2);

    assert.equal(el.scrollTop, 50);
});

test('a room is brought to the middle of the view, at once for a reader who asked for less motion', () => {
    const el = frame({ clientWidth: 1000, clientHeight: 500 }, { width: 3000, height: 2000 });
    let focused = null;
    const room = {
        getBoundingClientRect: () => ({ left: 1800, top: 900, width: 100, height: 100 }),
        focus(how) { focused = how; },
    };
    const map = load(new Map(), true);

    map.mapCentre(el, room, true);

    assert.equal(el.scrolled.left, 1350);
    assert.equal(el.scrolled.top, 700);
    assert.equal(el.scrolled.behavior, 'auto');
    assert.equal(focused.preventScroll, true);
});

test('a room is brought to the middle at once for a player who turned Reduce motion on', () => {
    const el = frame({ clientWidth: 1000, clientHeight: 500 }, { width: 3000, height: 2000 });
    const room = { getBoundingClientRect: () => ({ left: 1800, top: 900, width: 100, height: 100 }), focus() {} };
    const map = load(new Map(), false, true);

    map.mapCentre(el, room, false);

    assert.equal(el.scrolled.behavior, 'auto');
});

// A frame to pan and zoom, 1000 x 500 at (100, 50) on the page, over a 3000 x 2000 drawing.
function gestureFrame() {
    const el = listening(frame({ clientWidth: 1000, clientHeight: 500, left: 400, top: 300 }, { width: 3000, height: 2000 }));
    el.getBoundingClientRect = () => ({ left: 100, top: 50 });
    el.classList = { add() {}, remove() {} };
    return el;
}

function recorder() {
    const calls = [];
    return { calls, invokeMethodAsync: (name, ...args) => calls.push([name, ...args]) };
}

const event = extra => ({ preventDefault() { this.prevented = true; }, stopPropagation() {}, ...extra });

test('a pinch on a trackpad, which the browser sends as the wheel with Ctrl, zooms about the point under it', () => {
    const map = load();
    const el = gestureFrame();
    const dotNet = recorder();
    map.mapGestures(el, dotNet);

    const wheel = event({ ctrlKey: true, deltaY: -250, clientX: 300, clientY: 150 });
    el.fire('wheel', wheel);
    el.fire("wheel", event({ ctrlKey: true, deltaY: -250, clientX: 300, clientY: 150 }));
    map.window.frames.splice(0).forEach(fn => fn());

    assert.equal(wheel.prevented, true);
    assert.equal(dotNet.calls.length, 1, 'two wheel steps in one frame are one zoom');
    const [name, factor, x, y] = dotNet.calls[0];
    assert.equal(name, 'ZoomAt');
    assert.ok(Math.abs(factor - Math.exp(1)) < 1e-9);
    assert.deepEqual([x, y], [200, 100]);
});

test('the plain wheel is left to scroll the frame', () => {
    const map = load();
    const el = gestureFrame();
    const dotNet = recorder();
    map.mapGestures(el, dotNet);

    const wheel = event({ ctrlKey: false, deltaY: 120, clientX: 300, clientY: 150 });
    el.fire('wheel', wheel);

    assert.equal(wheel.prevented, undefined);
    assert.equal(map.window.frames.length, 0);
});

test('a mouse drag pans the view, and the click that ends it chooses nothing', () => {
    const map = load();
    const el = gestureFrame();
    map.mapGestures(el, recorder());

    el.fire('pointerdown', event({ pointerType: 'mouse', button: 0, clientX: 500, clientY: 300 }));
    map.window.fire('pointermove', event({ clientX: 440, clientY: 280 }));
    map.window.fire('pointerup', event({}));
    const click = event({});
    el.fire('click', click);

    assert.deepEqual([el.scrollLeft, el.scrollTop], [460, 320]);
    assert.equal(click.prevented, true);
});

test('a mouse that barely moves is a click', () => {
    const map = load();
    const el = gestureFrame();
    map.mapGestures(el, recorder());

    el.fire('pointerdown', event({ pointerType: 'mouse', button: 0, clientX: 500, clientY: 300 }));
    map.window.fire('pointermove', event({ clientX: 502, clientY: 301 }));
    map.window.fire('pointerup', event({}));

    assert.deepEqual([el.scrollLeft, el.scrollTop], [400, 300]);
    assert.equal((el.listeners.click ?? []).length, 0);
});

test('two fingers spreading zoom about their middle, and moving together pan', () => {
    const map = load();
    const el = gestureFrame();
    const dotNet = recorder();
    map.mapGestures(el, dotNet);
    const touch = (x, y) => ({ clientX: x, clientY: y });

    el.fire('touchstart', event({ touches: [touch(400, 200), touch(600, 200)] }));
    const move = event({ touches: [touch(380, 210), touch(620, 210)] });
    el.fire('touchmove', move);
    map.window.frames.splice(0).forEach(fn => fn());

    assert.equal(move.prevented, true, 'the page does not zoom or scroll under the pinch');
    assert.deepEqual([el.scrollLeft, el.scrollTop], [400, 290], 'the middle moved 10 down, so the view follows it');
    const [name, factor, x, y] = dotNet.calls[0];
    assert.equal(name, 'ZoomAt');
    assert.ok(Math.abs(factor - 1.2) < 1e-9);
    assert.deepEqual([x, y], [400, 160]);
});

test('one finger is left to scroll the frame', () => {
    const map = load();
    const el = gestureFrame();
    map.mapGestures(el, recorder());

    el.fire('touchstart', event({ touches: [{ clientX: 400, clientY: 200 }] }));
    const move = event({ touches: [{ clientX: 400, clientY: 100 }] });
    el.fire('touchmove', move);

    assert.equal(move.prevented, undefined);
});

test('zooming about a point keeps that point of the drawing under it', () => {
    // At (200, 100) in a view scrolled to (400, 300), the drawing's point is (600, 400); doubled, (1200, 800).
    const el = frame({ clientWidth: 1000, clientHeight: 500, left: 400, top: 300 }, { width: 6000, height: 4000 });
    const map = load();

    map.mapRescale(el, 2, 200, 100);

    assert.deepEqual([el.scrollLeft, el.scrollTop], [1000, 700]);
});

// A window whose timers run when told, and whose ResizeObserver can be fired by hand.
function timed() {
    const timers = new Map();
    let next = 1;
    const observers = [];
    const map = load();
    const window = map.window;
    window.setTimeout = (fn, ms) => { timers.set(next, { fn, ms }); return next++; };
    window.clearTimeout = id => timers.delete(id);
    window.ResizeObserver = class {
        constructor(fn) { this.fn = fn; this.watched = []; observers.push(this); }
        observe(el) { this.watched.push(el); }
        disconnect() { this.watched = []; this.disconnected = true; }
    };
    const run = () => {
        const due = [...timers.values()];
        timers.clear();
        for (const timer of due) timer.fn();
    };
    return { map, timers, observers, run };
}

function asking() {
    const calls = [];
    return { calls, invokeMethodAsync: (name, ...args) => calls.push([name, ...args]) };
}

test('the view is reported once scrolling settles, as the part of the drawing in the frame', () => {
    const { map, timers, run } = timed();
    const el = listening(frame({ clientWidth: 800, clientHeight: 400, left: 300, top: 200 }, { width: 4000, height: 3000 }));
    const dotNet = asking();

    map.mapViewport(el, dotNet);
    run();
    assert.deepEqual(dotNet.calls, [['ViewAt', 300, 200, 800, 400]]);

    el.scrollLeft = 500;
    el.fire('scroll');
    el.fire('scroll');
    assert.equal(timers.size, 1, 'a burst of scrolling waits for one report');
    assert.equal([...timers.values()][0].ms, 150);
    run();
    assert.deepEqual(dotNet.calls[1], ['ViewAt', 500, 200, 800, 400]);
});

test('a drawing narrower than its frame is in view from its own edge, and no wider than itself', () => {
    const { map, run } = timed();
    const el = listening(frame({ clientWidth: 1000, clientHeight: 600 }, { width: 400, height: 300 }));
    const dotNet = asking();

    map.mapViewport(el, dotNet);
    run();

    assert.deepEqual(dotNet.calls, [['ViewAt', 0, 0, 400, 300]]);
    assert.deepEqual({ ...el.style.set }, { '--map-free-left': '300px', '--map-free-right': '300px', '--map-free-top': '150px', '--map-free-bottom': '150px' },
        'and the frame says how far the sheet to draw on reaches past it');
});

test('a resize of the frame or the drawing reports the view, and disposing stops it all', () => {
    const { map, timers, observers, run } = timed();
    const el = listening(frame({ clientWidth: 800, clientHeight: 400 }, { width: 4000, height: 3000 }));
    const dotNet = asking();

    const watch = map.mapViewport(el, dotNet);
    run();
    assert.deepEqual(observers[0].watched, [el, el.firstElementChild]);
    el.firstElementChild.offsetWidth = 8000;
    el.clientWidth = 900;
    observers[0].fn();
    run();
    assert.deepEqual(dotNet.calls[1], ['ViewAt', 0, 0, 900, 400]);

    el.fire('scroll');
    watch.dispose();
    assert.equal(timers.size, 0);
    assert.equal(observers[0].disconnected, true);
    assert.deepEqual(el.listeners.scroll, []);
});

test('a frame that changes size says so, so a map the reader has not zoomed is fitted to it', () => {
    const { map, observers, run } = timed();
    const el = listening(frame({ clientWidth: 800, clientHeight: 400 }, { width: 800, height: 300 }));
    el.offsetWidth = 800;
    const dotNet = asking();
    const resized = () => dotNet.calls.filter(([name]) => name === 'FrameResized').length;

    map.mapViewport(el, dotNet);
    run();
    assert.equal(resized(), 0);

    el.offsetWidth = 500;
    observers[0].fn();
    run();
    assert.equal(resized(), 1);

    el.offsetHeight = 300;
    observers[0].fn();
    run();
    assert.equal(resized(), 2, 'its height counts as well');

    el.clientWidth = 485;
    observers[0].fn();
    run();
    assert.equal(resized(), 2, 'a scroll bar that appears is not another width');
});

// The rooms of a map frame for mapEdit: buttons at (left, top) in the figure, `width` x `height`, with their data
// attributes, inside a figure carrying the drag's snap, picture and origin.
function editFrame(rooms, figureData = {}) {
    const figure = { attrs: { 'data-origin': '0,0,1', ...figureData }, getAttribute(name) { return this.attrs[name] ?? null; }, appendChild() {} };
    figure.closest = () => figure;
    const els = rooms.map(room => {
        const attrs = { 'data-room-id': room.id, 'aria-pressed': room.chosen ? 'true' : 'false', style: 'left: 1%;', ...room.attrs };
        const el = {
            attrs, offsetLeft: room.left, offsetTop: room.top, offsetWidth: room.width, offsetHeight: room.height, offsetParent: figure,
            style: {}, focused: false,
            classList: { add() {}, remove() {} },
            getAttribute: name => attrs[name] ?? null,
            hasAttribute: name => name in attrs,
            setAttribute(name, value) { attrs[name] = value; this.style = {}; },
            removeAttribute(name) { delete attrs[name]; },
            getBoundingClientRect: () => ({ left: room.left, top: room.top, width: room.width, height: room.height }),
            focus() { el.focused = true; },
            scrollIntoView() {},
        };
        el.closest = selector => selector.includes('map-figure') ? figure
            : selector.includes('data-map-handle') ? null
            : selector.includes('data-map-drag') ? ('data-map-drag' in attrs ? el : null)
            : el;
        return el;
    });
    const el = listening({ classList: { add() {}, remove() {} } });
    el.contains = () => true;
    el.querySelectorAll = selector => selector.includes('map-room--selected') ? els.filter(room => room.attrs['aria-pressed'] === 'true' && 'data-map-drag' in room.attrs) : els;
    el.querySelector = selector => els.find(room => selector.includes(`"${room.attrs['data-room-id']}"`) && selector.startsWith('[data-room-id')) ?? null;
    return { el, els };
}

function asyncRecorder() {
    const calls = [];
    return { calls, invokeMethodAsync: (name, ...args) => { calls.push([name, ...args]); return Promise.resolve(); } };
}

test('an arrow key on a room goes to the nearest room that way, preferring one straight ahead', () => {
    const map = load();
    const { el, els } = editFrame([
        { id: '#1', left: 0, top: 0, width: 80, height: 80 },
        { id: '#2', left: 200, top: 120, width: 80, height: 80 },
        { id: '#3', left: 300, top: 0, width: 80, height: 80 },
    ]);
    map.mapEdit(el, asyncRecorder());

    const key = event({ key: 'ArrowRight', target: els[0] });
    el.fire('keydown', key);

    assert.equal(els[2].focused, true, 'the room straight east, though the other is nearer');
    assert.equal(key.prevented, true);
});

test('an arrow key on the chosen room a builder may move asks to move it, and Ctrl+Shift to resize it', () => {
    const map = load();
    const dotNet = asyncRecorder();
    const { el, els } = editFrame([{ id: '#1', left: 0, top: 0, width: 80, height: 80, chosen: true, attrs: { 'data-map-drag': 'box' } }]);
    map.mapEdit(el, dotNet);

    el.fire('keydown', event({ key: 'ArrowUp', target: els[0], shiftKey: true }));
    el.fire('keydown', event({ key: 'ArrowRight', target: els[0], shiftKey: true, ctrlKey: true }));
    el.fire('keydown', event({ key: 'ArrowLeft', target: els[0], altKey: true }));

    assert.deepEqual(dotNet.calls, [['Nudged', '#1', 0, -1, true, false], ['Nudged', '#1', 1, 0, false, true]],
        'Alt+arrow is the browser\'s Back and is left alone');
});

test('a dragged room stays inside the picture and lands where it was let go', () => {
    const map = load();
    const dotNet = asyncRecorder();
    const { el, els } = editFrame([{ id: '#1', left: 100, top: 100, width: 80, height: 60, attrs: { 'data-map-drag': 'box' } }],
        { 'data-snap': '0', 'data-picture': '24,24,400,300' });
    map.mapEdit(el, dotNet);

    el.fire('pointerdown', event({ button: 0, pointerId: 1, clientX: 120, clientY: 120, target: els[0] }));
    map.window.fire('pointermove', event({ pointerId: 1, clientX: 900, clientY: 150 }));
    map.window.fire('pointerup', event({ pointerId: 1 }));

    assert.deepEqual(dotNet.calls, [['Dragged', '#1', 244, 30]], 'its east edge stops at the picture\'s, 24 + 400');
    assert.equal(els[0].attrs.style, 'left: 1%;', 'the page draws it where it lands; the drag leaves no style of its own');
});

test('a drag on a square map snaps to whole cells, and Escape puts the room back', () => {
    const map = load();
    const dotNet = asyncRecorder();
    const { el, els } = editFrame([{ id: '#1', left: 0, top: 0, width: 96, height: 96, attrs: { 'data-map-drag': 'box' } }], { 'data-snap': '96' });
    map.mapEdit(el, dotNet);

    el.fire('pointerdown', event({ button: 0, pointerId: 1, clientX: 10, clientY: 10, target: els[0] }));
    map.window.fire('pointermove', event({ pointerId: 1, clientX: 160, clientY: 20 }));
    map.window.fire('pointerup', event({ pointerId: 1 }));
    el.fire('pointerdown', event({ button: 0, pointerId: 2, clientX: 10, clientY: 10, target: els[0] }));
    map.window.fire('pointermove', event({ pointerId: 2, clientX: 400, clientY: 10 }));
    map.window.fire('keydown', event({ key: 'Escape' }));
    map.window.fire('pointerup', event({ pointerId: 2 }));

    assert.deepEqual(dotNet.calls, [['Dragged', '#1', 192, 0]]);
});

test('the other chosen rooms go along with a chosen room that is dragged', () => {
    const map = load();
    const dotNet = asyncRecorder();
    const { el, els } = editFrame([
        { id: '#1', left: 0, top: 0, width: 96, height: 96, chosen: true, attrs: { 'data-map-drag': 'box' } },
        { id: '#2', left: 96, top: 0, width: 96, height: 96, chosen: true, attrs: { 'data-map-drag': 'box' } },
        { id: '#3', left: 192, top: 0, width: 96, height: 96, attrs: { 'data-map-drag': 'box' } },
    ], { 'data-snap': '96' });
    map.mapEdit(el, dotNet);

    el.fire('pointerdown', event({ button: 0, pointerId: 1, clientX: 10, clientY: 10, target: els[0] }));
    map.window.fire('pointermove', event({ pointerId: 1, clientX: 10, clientY: 110 }));
    assert.equal(els[1].style.transform, 'translate(0px,96px)');
    assert.equal(els[2].style.transform, undefined, 'a room not chosen stays');
    map.window.fire('pointerup', event({ pointerId: 1 }));

    assert.equal(els[1].style.transform, '');
    assert.deepEqual(dotNet.calls, [['Dragged', '#1', 0, 96]]);
});

test('rooms dragged together stop together at the edge of the picture', () => {
    const map = load();
    const dotNet = asyncRecorder();
    const { el, els } = editFrame([
        { id: '#1', left: 100, top: 100, width: 80, height: 60, chosen: true, attrs: { 'data-map-drag': 'box' } },
        { id: '#2', left: 400, top: 100, width: 80, height: 60, chosen: true, attrs: { 'data-map-drag': 'box' } },
        { id: '#3', left: 0, top: 600, width: 80, height: 60, chosen: true, attrs: { 'data-map-drag': 'box', 'data-map-unplaced': 'true' } },
    ], { 'data-snap': '0', 'data-picture': '0,0,500,300' });
    map.mapEdit(el, dotNet);

    el.fire('pointerdown', event({ button: 0, pointerId: 1, clientX: 120, clientY: 120, target: els[0] }));
    map.window.fire('pointermove', event({ pointerId: 1, clientX: 220, clientY: 90 }));
    assert.equal(els[0].style.left, '120px', 'the second room has 20 pixels left');
    assert.equal(els[1].style.transform, 'translate(20px,-30px)');
    assert.equal(els[2].style.transform, undefined, 'a room with no place does not move');
    map.window.fire('pointerup', event({ pointerId: 1 }));

    assert.deepEqual(dotNet.calls, [['Dragged', '#1', 20, -30]]);
});

test('a second finger during a drag is a pinch: the room goes back and nothing is planned', () => {
    const map = load();
    const dotNet = asyncRecorder();
    const { el, els } = editFrame([{ id: '#1', left: 0, top: 0, width: 96, height: 96, attrs: { 'data-map-drag': 'box' } }], { 'data-snap': '96' });
    map.mapEdit(el, dotNet);

    el.fire('pointerdown', event({ button: 0, pointerId: 1, clientX: 10, clientY: 10, target: els[0] }));
    map.window.fire('pointermove', event({ pointerId: 1, clientX: 160, clientY: 20 }));
    el.fire('pointerdown', event({ button: 0, pointerId: 2, clientX: 300, clientY: 300, target: els[0] }));
    map.window.fire('pointermove', event({ pointerId: 1, clientX: 400, clientY: 20 }));
    map.window.fire('pointerup', event({ pointerId: 1 }));

    assert.deepEqual(dotNet.calls, []);
    assert.equal(els[0].attrs.style, 'left: 1%;');
});

test('choosing a room shows the top of the builder panel below the map, and no more', () => {
    const scroller = { scrollHeight: 3000, clientHeight: 900, parentElement: null, getBoundingClientRect: () => ({ top: 0, bottom: 900 }), scrollBy(to) { this.scrolled = to; } };
    const panel = { parentElement: scroller, getBoundingClientRect: () => ({ top: 1400 }) };
    const map = load(new Map([[scroller, { overflowY: 'auto' }]]));

    map.mapPanelIntoView(panel);

    assert.deepEqual([scroller.scrolled.top, scroller.scrolled.behavior], [740, 'smooth'], 'its top 240 pixels into view; the map above stays');
});

test('a builder panel scrolled past its start is brought back to it, under the bar on top', () => {
    const scroller = { scrollHeight: 3000, clientHeight: 900, parentElement: null, getBoundingClientRect: () => ({ top: 0, bottom: 900 }), scrollBy(to) { this.scrolled = to; } };
    const panel = { parentElement: scroller, getBoundingClientRect: () => ({ top: -401 }) };
    const map = load(new Map([[scroller, { overflowY: 'auto' }]]), false, false, { offsetHeight: 48 });

    map.mapPanelIntoView(panel);

    assert.equal(scroller.scrolled.top, -461);
});

test('a builder panel already in view does not move the page', () => {
    const scroller = { scrollHeight: 3000, clientHeight: 900, parentElement: null, getBoundingClientRect: () => ({ top: 0, bottom: 900 }), scrollBy(to) { this.scrolled = to; } };
    const panel = { parentElement: scroller, getBoundingClientRect: () => ({ top: 500 }) };
    const map = load(new Map([[scroller, { overflowY: 'auto' }]]));

    map.mapPanelIntoView(panel);

    assert.equal(scroller.scrolled, undefined);
});

// A small map's frame, 200 x 260 with half of that empty on every side of its drawing.
function miniFrame(figure = { width: 1000, height: 1000 }, at = {}) {
    const el = listening(frame({ clientWidth: 200, clientHeight: 260, ...at }, figure));
    el.dataset = { mini: '' };
    el.classList = { add() {}, remove() {} };
    return el;
}

test('a small map is zoomed by the plain wheel, about its middle, and still scrolled sideways', () => {
    const map = load();
    const el = miniFrame();
    const dotNet = recorder();
    map.mapGestures(el, dotNet);

    const up = event({ ctrlKey: false, deltaX: 0, deltaY: -100, clientX: 20, clientY: 30 });
    el.fire('wheel', up);
    map.window.frames.splice(0).forEach(fn => fn());
    const shifted = event({ ctrlKey: false, shiftKey: true, deltaX: 0, deltaY: 100, clientX: 20, clientY: 30 });
    el.fire('wheel', shifted);
    const sideways = event({ ctrlKey: false, deltaX: 90, deltaY: 10, clientX: 20, clientY: 30 });
    el.fire('wheel', sideways);

    assert.equal(up.prevented, true, 'the page does not scroll');
    assert.equal(dotNet.calls.length, 1);
    const [name, factor, x, y] = dotNet.calls[0];
    assert.equal(name, 'ZoomAt');
    assert.ok(factor > 1, 'the wheel turned up zooms in');
    assert.deepEqual([x, y], [100, 130]);
    assert.equal(shifted.prevented, undefined);
    assert.equal(sideways.prevented, undefined);
});

test('zooming a small map keeps its middle, also where the drawing ends', () => {
    // The point in the middle is (10, 20) of a drawing 1000 wide: with 100 and 130 empty before it, the scroll is (10, 20). Doubled it is (20, 40).
    const el = miniFrame({ width: 2000, height: 2000 }, { left: 10, top: 20 });

    load().mapRescale(el, 2);

    assert.deepEqual([el.scrollLeft, el.scrollTop], [20, 40]);
});

test('a drawing that grows while the view glides to a room does not stop it short, until the player takes over', () => {
    const map = load();
    const el = miniFrame();
    map.mapGestures(el, recorder());
    const room = { isConnected: true, getBoundingClientRect: () => ({ left: 500, top: 500, width: 20, height: 20 }), focus() {} };
    map.mapCentre(el, room, false, true, false);
    assert.equal(el.scrolled.behavior, 'smooth');

    el.scrolled = null;
    map.mapShift(el, 50, 60);
    assert.equal(el.scrolled.left, 50 + 510 - 100, 'it goes on to the room from where the shift left it');

    el.scrolled = null;
    el.fire('pointerdown', event({ pointerType: 'mouse', button: 0, clientX: 5, clientY: 5 }));
    map.mapShift(el, 50, 60);
    assert.equal(el.scrolled, null);
});

test('a map that just opened shows the room at once', () => {
    const map = load();
    const el = miniFrame();

    map.mapCentre(el, { getBoundingClientRect: () => ({ left: 500, top: 500, width: 20, height: 20 }) }, false, true, true);

    assert.equal(el.scrolled.behavior, 'auto');
    assert.equal(el.intoView, undefined, 'the page stays where it is');
});

// The tab's session storage; with `room`, the most characters it holds.
function storing(map, room = Infinity) {
    const held = new Map();
    map.window.sessionStorage = {
        getItem: key => held.get(key) ?? null,
        setItem(key, value) {
            if ([...held].reduce((sum, [name, text]) => sum + (name === key ? 0 : text.length), value.length) > room) throw new Error('QuotaExceededError');
            held.set(key, value);
        },
        removeItem: key => held.delete(key),
    };
    return held;
}

test('what a character read is kept for that character only', () => {
    const map = load();
    const held = storing(map);

    map.mapKeep('build/#5:1', 'api/maps/27', 'land');
    assert.equal(map.mapKept('build/#5:1', 'api/maps/27'), 'land');
    assert.equal(map.mapKept('build/#6:1', 'api/maps/27'), null);
    assert.equal(map.mapKept('build/#5:1', 'api/maps/28'), null);

    map.mapKeep('build/#6:1', 'api/maps/here', 'camp');
    assert.equal(map.mapKept('build/#5:1', 'api/maps/27'), null);
    assert.ok(![...held.values()].includes('land'), 'the first character\'s map is out of the storage');

    map.mapKeep('build/#6:1', 'api/maps/here', null);
    assert.equal(map.mapKept('build/#6:1', 'api/maps/here'), null);

    map.mapKeep('build/#6:1', 'api/maps/here', 'camp');
    map.mapForget();
    assert.equal(held.size, 0);
});

test('when too much is kept, the oldest window of a map goes before the map itself', () => {
    const map = load();
    storing(map);
    map.mapKeep('a', 'api/maps/27', 'map');
    map.mapKeep('a', 'api/maps/27/cells?left=0', 'x'.repeat(900000));
    map.mapKeep('a', 'api/maps/27/cells?left=50', 'y'.repeat(900000));

    assert.equal(map.mapKept('a', 'api/maps/27'), 'map');
    assert.equal(map.mapKept('a', 'api/maps/27/cells?left=0'), null);
    assert.equal(map.mapKept('a', 'api/maps/27/cells?left=50').length, 900000);

    map.mapKeep('a', 'api/maps/27/cells?left=90', 'z'.repeat(2000000));
    assert.equal(map.mapKept('a', 'api/maps/27/cells?left=90'), null, 'one text over the limit is not kept');
    assert.equal(map.mapKept('a', 'api/maps/27'), 'map');
});

test('a browser with no storage, or no room in it, keeps nothing and does not throw', () => {
    const map = load();
    map.mapKeep('a', 'api/maps/27', 'map');
    assert.equal(map.mapKept('a', 'api/maps/27'), null);
    map.mapForget();

    const held = storing(map, 200);
    map.mapKeep('a', 'api/maps/27', 'map');
    map.mapKeep('a', 'api/maps/27/cells?left=0', 'x'.repeat(500));
    assert.equal(held.size, 0);
});
