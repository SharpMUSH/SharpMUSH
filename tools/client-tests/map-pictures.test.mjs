import { test } from 'node:test';
import assert from 'node:assert/strict';
import { alike, between, coloured, paletteRows, stacked } from '../../SharpMUSH.Client/wwwroot/js/map/palette.js';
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

test('a small map has half a frame of empty space before its figure', () => {
    const frame = { dataset: { mini: '' }, clientWidth: 200, clientHeight: 260, scrollLeft: 1500, scrollTop: 40 };
    const { view } = cover(frame, { offsetWidth: 4000, offsetHeight: 4000 }, 200);
    assert.deepEqual(view, { left: 1400, top: 0, right: 1600, bottom: 260 });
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

test('what a place has from another set has its colours on a page of their own', () => {
    const rows = paletteRows({ colours: '000000102030', pages: [{ page: 2, colours: '000000ff8000', lit: '000000ffffff' }] });
    const row = at => [...rows.slice(at * 256 * 4 + 4, at * 256 * 4 + 8)];
    assert.equal(rows.length, 3 * 2 * 256 * 4);
    assert.deepEqual([row(0), row(2), row(4), row(5)], [[16, 32, 48, 255], [0, 0, 0, 0], [255, 128, 0, 255], [255, 255, 255, 255]]);
    // One pixel of the set's own and one of the other set's, a lamp full on it.
    const sheet = new Uint8ClampedArray([1, 0, 0, 255, 1, 4, 2, 255, 0, 0, 0, 255, 0, 0, 0, 255]);
    assert.deepEqual([...coloured(sheet, 2, 2, rows)].slice(0, 8), [16, 32, 48, 255, 255, 255, 255, 255]);
});

test('a page that only one of two palettes has keeps its colours all through a fade', () => {
    const [plain, more] = [paletteRows({ colours: '000000000000' }), paletteRows({ colours: '000000646464', pages: [{ page: 1, colours: '000000ff8000' }] })];
    const at = 2 * 256 * 4 + 4;
    assert.deepEqual([...between(plain, more, 0.5).slice(4, 8)], [50, 50, 50, 255]);
    for (const half of [between(plain, more, 0), between(plain, more, 0.5), between(more, plain, 1)]) assert.deepEqual([...half.slice(at, at + 4)], [255, 128, 0, 255]);
    assert.equal(alike(plain, more), false);
    assert.equal(alike(more, more.slice()), true);
    const both = stacked(plain, more), first = row => [...both.slice(row * 256 * 4 + 4, row * 256 * 4 + 7)];
    assert.deepEqual([0, 1, 2, 3, 4, 6].map(first), [[0, 0, 0], [0, 0, 0], [100, 100, 100], [100, 100, 100], [255, 128, 0], [255, 128, 0]]);
});
