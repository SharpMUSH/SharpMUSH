import { test } from 'node:test';
import assert from 'node:assert/strict';
import { between, coloured, paletteRows } from '../../SharpMUSH.Client/wwwroot/js/map/palette.js';
import { cover, overlaps, placed } from '../../SharpMUSH.Client/wwwroot/js/map/pictures.js';

// js/map/pictures.js and palette.js: where the World map's pictures fall, and the colours their palette numbers get.
const state = { side: 512, scaleX: 4.5, scaleY: 4.5, zoom: 0.5, originX: 36, originY: -36, left: 0, top: -3096 };

test('the canvas covers what the frame shows and a margin, inside the figure', () => {
    const { view, box } = cover({ clientWidth: 1000, clientHeight: 600, scrollLeft: 1500, scrollTop: 0 }, { offsetWidth: 4000, offsetHeight: 700 }, 200);
    assert.deepEqual(view, { left: 1500, top: 0, right: 2500, bottom: 600 });
    assert.deepEqual(box, { left: 1300, top: 0, right: 2700, bottom: 700 });
});

test('a figure narrower than its frame is covered whole', () => {
    const { box } = cover({ clientWidth: 1000, clientHeight: 600, scrollLeft: 0, scrollTop: 0 }, { offsetWidth: 400, offsetHeight: 300 }, 200);
    assert.deepEqual(box, { left: 0, top: 0, right: 400, bottom: 300 });
});

test('neighbouring pictures meet, either side of place 0, 0', () => {
    const [west, east] = [placed(state, { x: -1, y: -1 }), placed(state, { x: 0, y: -1 })];
    assert.equal(west.left + west.width, east.left);
    assert.equal(east.left, 18);
    const below = placed(state, { x: 0, y: 0 });
    assert.equal(east.top + east.height, below.top);
    assert.equal(below.top, (-36 + 3096) / 2);
});

test('a picture that only touches the edge of the view is not in it', () => {
    const box = { left: 0, top: 0, right: 100, bottom: 100 };
    assert.equal(overlaps({ left: 100, top: 0, width: 50, height: 50 }, box), false);
    assert.equal(overlaps({ left: 99, top: 0, width: 50, height: 50 }, box), true);
});

test('number 0 of a palette is see-through, and one without lit colours keeps its own by a lamp', () => {
    const rows = paletteRows({ colours: '000000' + '102030' + 'ff8000' });
    assert.deepEqual([...rows.slice(0, 12)], [0, 0, 0, 0, 16, 32, 48, 255, 255, 128, 0, 255]);
    assert.deepEqual([...rows.slice(256 * 4, 256 * 4 + 12)], [...rows.slice(0, 12)]);
});

test('a fade goes evenly from one palette to the other', () => {
    const [day, night] = [paletteRows({ colours: '000000ffffff' }), paletteRows({ colours: '000000000064' })];
    assert.deepEqual([...between(day, night, 0)], [...day]);
    assert.deepEqual([...between(day, night, 1)], [...night]);
    assert.deepEqual([...between(day, night, 0.5).slice(4, 8)], [128, 128, 178, 255]);
});

test('without WebGL the first frame is coloured, lamp light and all', () => {
    const rows = paletteRows({ colours: '000000000000', lit: '000000c86400' });
    // Two frames of 2 by 2 side by side: only the left one is read.
    const sheet = new Uint8ClampedArray([1, 0, 0, 255, 1, 2, 0, 255, 9, 9, 9, 255, 9, 9, 9, 255, 0, 0, 0, 255, 1, 4, 0, 255, 9, 9, 9, 255, 9, 9, 9, 255]);
    assert.deepEqual([...coloured(sheet, 4, 2, rows)], [0, 0, 0, 255, 100, 50, 0, 255, 0, 0, 0, 0, 200, 100, 0, 255]);
});
