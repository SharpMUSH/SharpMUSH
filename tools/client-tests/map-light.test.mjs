import { test } from 'node:test';
import assert from 'node:assert/strict';
import { drifts, lightBetween, lightOf, seen } from '../../SharpMUSH.Client/wwwroot/js/map/air.js';

// js/map/air.js: a palette's light, as the shaders take it.
const grey = { colours: '000000' + '808080' };

test('each part of the light runs from 0 to 1, and one with none has none', () => {
    const light = lightOf({ ...grey, light: { glow: 60, clouds: 250, mist: -5, blur: 0 } });
    assert.deepEqual([light.glow, light.clouds, light.mist, light.blur], [0.6, 1, 0, 0]);
    assert.equal(drifts(light), true);
    assert.equal(drifts(lightOf(grey)), false);
});

test('at night less has to shine for it to glow, and mist is darker', () => {
    const [day, night] = [lightOf({ colours: '000000' + 'b0c890' }), lightOf({ colours: '000000' + '203040' })];
    assert.ok(night.bright < day.bright);
    assert.ok(night.haze.every((part, i) => part < day.haze[i]));
});

test('see-through number 0 does not count as dark land', () => {
    assert.equal(lightOf({ colours: '000000' + 'ffffff' }).haze[2], 1);
});

test('light fades evenly from one palette to the next', () => {
    const [none, full] = [lightOf(grey), lightOf({ ...grey, light: { glow: 100, clouds: 50 } })];
    const half = lightBetween(none, full, 0.5);
    assert.deepEqual([half.glow, half.clouds, half.haze], [0.5, 0.25, none.haze]);
});

test('a reader who asks for more contrast sees the palette without night and without light', t => {
    const day = { ...grey, light: { clouds: 10 } }, night = { colours: '000000' + '202020', light: { glow: 40 }, day };
    assert.equal(seen(night), night);
    const before = globalThis.matchMedia;
    t.after(() => { globalThis.matchMedia = before; });
    globalThis.matchMedia = query => ({ matches: query.includes('contrast') });
    assert.deepEqual(seen(night), { ...day, light: null });
    assert.deepEqual(seen(day), { ...day, light: null });
});
