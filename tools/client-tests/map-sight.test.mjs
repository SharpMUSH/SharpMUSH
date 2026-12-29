import { test } from 'node:test';
import assert from 'node:assert/strict';
import { laid, reaches, sighted } from '../../SharpMUSH.Client/wwwroot/js/map/effects.js';
import { sight } from '../../SharpMUSH.Client/wwwroot/js/map/sight.js';
import { seeing } from '../../SharpMUSH.Plugins.Map3D/js/geometry.js';

// js/map/sight.js and sighted() in effects.js: a map is drawn only while someone can see it, and moves only for what is in view.
const made = (...effects) => laid({ step: [16, 0, 0, 16], effects }, { across: 1, down: 1 });
const glow = (points, flicker) => ({ points, parts: [{ draw: 'glow', settings: { colour: '#ff8000', reach: 2, strength: 50, flicker } }] });
const fog = (drift, places = null) => ({ places, parts: [{ draw: 'haze', settings: { colour: '#ffffff', strength: 100, drift } }] });
const rain = (places = null) => ({ places, parts: [{ draw: 'particles', settings: { shape: 'streak', colour: '#aaccff', strength: 100, count: 600, size: 1, length: 12, fall: 14, sway: 0, wind: 0, carry: 1, height: 12, splash: false } }] });
const smoke = points => ({ points, parts: [{ draw: 'plume', settings: { colour: '#cccccc', strength: 80, from: 1, rise: 3, size: 1, wind: 0 } }] });

/** A flat view of 20 by 20 tiles from the map's corner, height drawn as a way north. */
const flat = (x, y, around, up) => x + around > 0 && x - around < 320 && y + around > 0 && y - around - up < 320;
const see = (...effects) => sighted(made(...effects), flat);

test('a torch flickers only while its light reaches the view', () => {
    assert.equal(see(glow([100, 100], 50)).stirs, true);
    assert.equal(see(glow([1000, 100], 50)).stirs, false);
    assert.equal(see(glow([345, 100], 50)).stirs, true, 'it stands outside, and lights the edge');
    assert.equal(see(glow([100, 100], 0), glow([1000, 100], 50)).stirs, false, 'a steady light in view does not move for one outside');
});

test('fog drifts only while some of it is in view, and fog everywhere always is', () => {
    assert.equal(see(fog(30, [5, 5, 3])).stirs, true);
    assert.equal(see(fog(30, [60, 5, 3])).stirs, false);
    assert.equal(see(fog(0, [5, 5, 3])).stirs, false);
    assert.equal(see(fog(30)).stirs, true);
});

test('rain over some places falls only while they are in view, and each effect is told apart', () => {
    assert.deepEqual(see(rain([60, 5, 3]), rain([5, 5, 3]), rain()).particles, [false, true, true]);
    const out = see(rain([60, 5, 3]));
    assert.deepEqual([out.falls, out.stirs], [false, false]);
});

test('smoke rises into view from a chimney south of it, not from one north', () => {
    assert.equal(see(smoke([100, 370])).plumes, true);
    assert.equal(see(smoke([100, 600])).plumes, false);
    assert.equal(see(smoke([100, -200])).falls, false);
});

test('a level reaches as far as the smoke and rain over it', () => {
    const { around, up } = reaches(made(smoke([100, 370])));
    // It starts a tile over the ground and rises three more.
    assert.ok(up > 64 && around > 48, `${around}, ${up}`);
    assert.equal(reaches(made(rain()), 2).up, 2 * reaches(made(rain())).up);
    assert.deepEqual(reaches(null), { around: 0, up: 0 });
});

test('a plugin\'s script always runs, and a level without effects has nothing', () => {
    assert.equal(see({ places: [60, 5, 1], parts: [{ draw: 'script', settings: {}, script: '/a.js' }] }).falls, true);
    assert.deepEqual(sighted(null, flat), { stirs: false, falls: false, particles: [], plumes: false });
});

test('a box is in view until all of it is past one side of the view', () => {
    // Straight down on 10 cells from the middle, y up.
    const sees = seeing([0.1, 0, 0, 0, 0, 0.1, 0, 0, 0, 0, 0, 0, 0, 0, 0, 1]);
    assert.equal(sees(0, 0, 0, 1), true);
    assert.equal(sees(10.5, 0, 0, 1), true);
    assert.equal(sees(12, 0, 0, 1), false);
    assert.equal(sees(0, -12, 0, 1), false);
    assert.equal(sees(0, -12, 0, 1, 1, 3), true, 'it is tall enough to reach the view');
    assert.equal(sees(0, 12, 0, 1, 1, 3), false);
});

test('a drawing is in sight while some of it is in view on a tab that is in front', context => {
    const listeners = new Set(), page = { visibilityState: 'visible', addEventListener: (_, act) => listeners.add(act), removeEventListener: (_, act) => listeners.delete(act) };
    const before = [globalThis.document, globalThis.IntersectionObserver];
    context.after(() => { [globalThis.document, globalThis.IntersectionObserver] = before; });
    let report, watched = false, changes = 0;
    Object.assign(globalThis, { document: page, IntersectionObserver: class { constructor(act) { report = shown => act([{ isIntersecting: shown }]); } observe() { watched = true; } disconnect() { watched = false; } } });
    const front = shown => { page.visibilityState = shown ? 'visible' : 'hidden'; for (const act of listeners) act(); };

    const watch = sight({}, () => changes++);
    assert.deepEqual([watch.seen, watched], [false, true], 'the browser has not looked yet');
    report(true);
    assert.deepEqual([watch.seen, changes], [true, 1]);
    report(true);
    assert.equal(changes, 1);
    front(false);
    assert.equal(watch.seen, false);
    report(false);
    front(true);
    assert.deepEqual([watch.seen, changes], [false, 2], 'it was folded away meanwhile');
    report(true);
    assert.equal(watch.seen, true);
    watch.end();
    assert.deepEqual([watched, listeners.size], [false, 0]);
});
