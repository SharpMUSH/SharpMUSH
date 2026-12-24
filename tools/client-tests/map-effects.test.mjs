import { test } from 'node:test';
import assert from 'node:assert/strict';
import { Flock } from '../../SharpMUSH.Client/wwwroot/js/map/flock.js';
import { falls, flashes, laid, stirs } from '../../SharpMUSH.Client/wwwroot/js/map/effects.js';
import { lightning } from '../../SharpMUSH.Client/wwwroot/js/map/lightning.js';
import { strewn } from '../../SharpMUSH.Client/wwwroot/js/map/particles.js';

// js/map/effects.js: where a level's light and fog fall on the map, and how what is in the air moves over it.
const effects = (...parts) => ({ step: [16, 0, 0, -16], effects: parts });
const at = { across: 1, down: 1 };
const lamp = (more, points = [32, -48, 0, 0]) => ({ points, parts: [{ draw: 'glow', settings: { colour: '#ff8000', reach: 2, strength: 50, flicker: 0, ...more } }] });
const fog = (more, places = null) => ({ places, parts: [{ draw: 'haze', settings: { colour: '#ffffff', strength: 100, drift: 30, ...more } }] });
const dark = (more, places = null) => ({ places, parts: [{ draw: 'tint', settings: { colour: '#000000', strength: 50, ...more } }] });
const flight = { cut: { left: 10, top: 20, width: 8, height: 6, frames: 4 }, variants: 2, motion: 'fly', speed: 2, height: 2, count: 3 };
const view = { left: 0, top: 0, right: 40, bottom: 30 };

/** Numbers from 0 to 1 that are the same each time. */
function numbers() {
    let n = 7;
    return () => (n = n * 16807 % 2147483647) / 2147483647;
}

test('lights stand where the game put them, whatever size the pictures are', () => {
    const near = laid(effects(lamp()), at);
    assert.deepEqual([...near.lights.slice(0, 3)], [32, -48, 32]);
    assert.deepEqual(near.box, { left: -34, top: -82, right: 66, bottom: 34 });
    const half = laid(effects(lamp({}, [16, -24])), { across: 2, down: 2 });
    assert.deepEqual([...half.lights.slice(0, 3)], [32, -48, 32]);
});

test('a run of fog covers each of its places, and fog everywhere needs none', () => {
    const made = laid(effects(fog({}, [2, 1, 3]), fog({ colour: '#000000', strength: 40, drift: 0 })), at);
    assert.deepEqual([...made.covers], [32, -16, 0, 48, -16, 0, 64, -16, 0]);
    assert.deepEqual(made.hazes.map(haze => haze.on), [0, -1]);
    assert.deepEqual([...made.uniforms.hazes.slice(4, 8)].map(part => Math.round(part * 100)), [0, 0, 0, 40]);
});

test('what tints the whole level is one colour, and what tints some places lies on them alone', () => {
    const made = laid(effects(dark(), dark({ colour: '#ffffff' }), dark({ strength: 50 }), dark({}, [0, 0, 1])), at);
    assert.deepEqual(made.tint, [0.25, 0.25, 0.25]);
    assert.deepEqual(made.tints, [{ ink: [0, 0, 0, 0.5], on: 0 }]);
    assert.equal(made.coverMany, 1);
});

test('the parts of one effect share the places it lies on', () => {
    const made = laid(effects({ ...fog({}, [0, 0, 2]), parts: [...fog().parts, ...dark().parts] }), at);
    assert.deepEqual([made.hazes[0].on, made.tints[0].on, made.coverMany], [0, 0, 1]);
});

test('only light that flickers and fog that drifts move', () => {
    assert.equal(stirs(laid(effects(lamp(), dark()), at)), false);
    assert.equal(stirs(laid(effects(lamp({ flicker: 30 })), at)), true);
    assert.equal(stirs(laid(effects(fog()), at)), true);
    assert.equal(stirs(null), false);
});

test('a view passes over a way of drawing it does not know', () => {
    const made = laid(effects({ parts: [{ draw: 'aurora', settings: { strength: 100 } }] }), at);
    assert.deepEqual([made.hazes, made.particles, made.flocks, made.box], [[], [], [], null]);
});

test('birds come from outside the view, cross it and are never more than the effect says', () => {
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
    assert.ok(seen.length > 0);
    assert.ok(seen.every(one => one.y >= view.top && one.y <= view.bottom));
});

test('creatures of a picture with other variants are other creatures', () => {
    const before = new Flock([{ ...flight, variants: 3 }], numbers());
    assert.notEqual(Flock.over([{ ...flight, variants: 1 }], before), before);
    assert.equal(Flock.over([{ ...flight, variants: 3 }], before), before);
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

test('particles are as many as their effect is strong, and blow as far as the wind takes them', () => {
    const rain = { draw: 'particles', settings: { shape: 'streak', colour: '#ffffff', strength: 50, count: 900, carry: 10, wind: -20 } }, flash = { draw: 'flash', settings: { strength: 40 } };
    const made = laid(effects({ places: [1, 1, 2], parts: [rain] }, { parts: [flash] }), at);
    assert.deepEqual(made.particles.map(({ count, wind, on }) => [count, wind, on]), [[450, -2, 0]]);
    assert.equal(flashes(made), true);
    assert.equal(flashes(laid(effects({ parts: [rain] }), at)), false);
});

test('smoke rises from each point in puffs, and leans with the wind that is over the whole level', () => {
    const smoke = { points: [32, -48, 0, 0], parts: [{ draw: 'plume', settings: { colour: '#ffffff', strength: 50, size: 0.5, rise: 2, from: 1.5, wind: 20 } }] };
    const wind = (blows, places) => ({ places, parts: [{ draw: 'particles', settings: { shape: 'flake', colour: '#ffffff', strength: 50, count: 9, carry: 1, wind: blows } }] });
    const made = laid(effects(smoke, wind(-40), wind(90, [0, 0, 1])), at), each = 12, puffs = made.plumes.length / each / 2;
    assert.ok(Number.isInteger(puffs) && puffs > 4);
    assert.deepEqual([...made.plumes.slice(0, 4)], [2, -3, 1.5, 2]);
    assert.deepEqual([...made.plumes.slice(puffs * each, puffs * each + 2)], [0, 0]);
    assert.equal(new Set(Array.from({ length: puffs }, (_, i) => made.plumes[i * each + 11])).size, puffs, 'no two set out together');
    assert.equal(made.wind, -0.4);
    assert.equal(falls(laid(effects(smoke), at)), true);
});

test('a weak shaft of light is as many beams, each dimmer', () => {
    const beam = { parts: [{ draw: 'particles', settings: { shape: 'shaft', colour: '#ffffff', strength: 50, count: 40, carry: 0, wind: 0 } }] };
    const [{ count, ink }] = laid(effects(beam), at).particles;
    assert.deepEqual([count, ink], [40, [0.5, 0.5, 0.5]]);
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
