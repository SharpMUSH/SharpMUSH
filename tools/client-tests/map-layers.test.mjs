import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Flock, flashes, laid, stirs } from '../../SharpMUSH.Client/wwwroot/js/map-layers.js';
import { lightning, strewn } from '../../SharpMUSH.Client/wwwroot/js/map-weather.js';

// map-layers.js: where a level's light and fog fall on the map, and how what is in the air moves over it.
const layers = more => ({ step: [16, 0, 0, -16], dark: null, lights: [], fogs: [], sky: [], sheet: null, ...more });
const lamp = { colour: 'ff8000', reach: 2, strength: 50, flicker: 0, points: [32, -48, 0, 0] };
const flight = { cut: { left: 10, top: 20, width: 8, height: 6, frames: 4 }, variants: 2, motion: 'fly', speed: 2, height: 2, count: 3 };
const view = { left: 0, top: 0, right: 40, bottom: 30 };

/** Numbers from 0 to 1 that are the same each time. */
function numbers() {
    let n = 7;
    return () => (n = n * 16807 % 2147483647) / 2147483647;
}

test('lights stand where the game put them, whatever size the pictures are', () => {
    const near = laid(layers({ lights: [lamp] }), { across: 1, down: 1 });
    assert.deepEqual([...near.lights.slice(0, 3)], [32, -48, 32]);
    assert.deepEqual(near.box, { left: -34, top: -82, right: 66, bottom: 34 });
    const half = laid(layers({ lights: [{ ...lamp, points: [16, -24] }] }), { across: 2, down: 2 });
    assert.deepEqual([...half.lights.slice(0, 3)], [32, -48, 32]);
});

test('a run of fog covers each of its places, and fog everywhere needs none', () => {
    const made = laid(layers({ fogs: [{ colour: 'ffffff', strength: 100, drift: 30, places: [2, 1, 3] }, { colour: '000000', strength: 40, drift: 0, places: null }] }), { across: 1, down: 1 });
    assert.deepEqual([...made.fogs], [32, -16, 0, 48, -16, 0, 64, -16, 0]);
    assert.deepEqual(made.everywhere, [0, 1, 0, 0]);
    assert.deepEqual(made.inks.slice(4, 8), [0, 0, 0, 0.4]);
});

test('only light that flickers and fog that drifts move', () => {
    const at = { across: 1, down: 1 };
    assert.equal(stirs(laid(layers({ lights: [lamp], dark: { colour: '000000', strength: 50 } }), at)), false);
    assert.equal(stirs(laid(layers({ lights: [{ ...lamp, flicker: 30 }] }), at)), true);
    assert.equal(stirs(laid(layers({ fogs: [{ colour: 'ffffff', strength: 50, drift: 10, places: null }] }), at)), true);
    assert.equal(stirs(null), false);
});

test('birds come from outside the view, cross it and are never more than the layer says', () => {
    const flock = new Flock([flight], numbers());
    let most = 0, crossed = false;
    for (let now = 0; now < 120000; now += 100) {
        const seen = flock.step(now, view);
        most = Math.max(most, seen.length);
        for (const one of seen) {
            crossed ||= one.x > 15 && one.x < 25;
            assert.ok(one.cut[0] === 10 || one.cut[0] === 18);
            assert.ok(one.cut[1] >= 20 && one.cut[1] < 20 + 4 * 6);
        }
    }
    assert.equal(most, 3);
    assert.equal(crossed, true);
});

test('snow is falling when the map opens, comes down and casts no shadow', () => {
    const flock = new Flock([{ ...flight, motion: 'fall', count: 20, variants: 1 }], numbers());
    const first = flock.step(0, view);
    assert.ok(first.length >= 10);
    assert.ok(first.every(one => one.height <= 2 && !one.shadow));
    const [one] = first, later = flock.step(100, view)[0];
    assert.ok(later.height < one.height);
});

test('snow in 3D comes down over the land and not beside it', () => {
    const flock = new Flock([{ ...flight, motion: 'fall', count: 60, height: 6 }], numbers());
    const seen = Array.from({ length: 200 }, (_, i) => flock.step(i * 100, { ...view, upright: true })).flat();
    assert.ok(seen.every(one => one.y >= view.top && one.y <= view.bottom));
});

test('a tab that was left goes on from where it was', () => {
    const flock = new Flock([{ ...flight, motion: 'fall', count: 20 }], numbers());
    const before = flock.step(0, view)[0], after = flock.step(3600000, view).find(one => Math.abs(one.y - before.y) < 0.001);
    assert.ok(Math.abs(after.x - before.x) < 1.5);
});

test('the same creatures stay in the air when their pictures change size, and others start anew', () => {
    const flock = new Flock([flight], numbers());
    assert.equal(Flock.over([{ ...flight, cut: { ...flight.cut, width: 16 } }], flock), flock);
    assert.notEqual(Flock.over([{ ...flight, count: 5 }], flock), flock);
    assert.notEqual(Flock.over([flight, flight], flock), flock);
});

const rain = {
    shape: 'streak', colour: 'ffffff', strength: 50, places: [1, 1, 2], size: 1, length: 9, fall: 15, height: 9, sway: 0, wind: 2, count: 900, splash: true, lightning: 0,
    veil: { colour: '000000', strength: 40 },
};

test('weather lies on its places, and tints the land as far as it is strong', () => {
    const made = laid(layers({ weathers: [rain, { ...rain, places: null, lightning: 80, veil: null }] }), { across: 1, down: 1 });
    assert.deepEqual([...made.wets], [16, -16, 0, 32, -16, 0]);
    assert.deepEqual(made.weathers.map(weather => [weather.everywhere, weather.veil[3], weather.bright]), [[0, 0.2, 0], [1, 0, 0.4]]);
    assert.equal(flashes(made), true);
    assert.equal(flashes(laid(layers({ weathers: [rain] }), { across: 1, down: 1 })), false);
});

test('lightning comes and goes once, softly, and seconds apart', () => {
    let last = -Infinity, before = 0;
    for (let now = 0; now < 300000; now += 10) {
        const { bright, next } = lightning(now);
        assert.ok(bright >= 0 && bright <= 1 && next > now);
        assert.ok(Math.abs(bright - before) < 0.12, `it leaps at ${now}`);
        if (bright > 0 && before === 0) {
            assert.ok(now - last > 4000);
            last = now;
        }
        before = bright;
    }
    assert.ok(last > 0);
});

test('drops are as large on the screen however far the map is', () => {
    assert.deepEqual([5, 46, 47, 184, 400].map(strewn), [0.5, 1, 2, 4, 16]);
});
