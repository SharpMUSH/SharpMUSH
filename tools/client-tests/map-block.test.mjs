import { test } from 'node:test';
import assert from 'node:assert/strict';
import { block } from '../../SharpMUSH.Plugins.Map3D/js/block.js';

// The solid shapes of buildings in the World map's 3D view (SharpMUSH.Plugins.Map3D/js/block.js).
const PICTURE = { left: 100, top: 50, width: 14, height: 14 };
const parts = { side: [200, 0, 6], rear: [210, 0, 14], tall: 8 };
const box = { ...parts, surfaces: [0, 14, 0, 6, 0, 0, 0, 14, 6, 14, 0, 8], ends: [0, 14, 8, 0], tall: 6 };

/** The triangles, each with its corners, how large it is as seen from the south (or north), the side and above, and the part of the sheet it is drawn with. */
function triangles(numbers) {
    const made = [];
    for (let i = 0; i < numbers.length; i += 33) {
        const corners = [0, 11, 22].map(at => numbers.slice(i + at, i + at + 3)), [a, b, c] = corners;
        const across = (p, q) => Math.abs((b[p] - a[p]) * (c[q] - a[q]) - (b[q] - a[q]) * (c[p] - a[p])) / 2;
        made.push({ corners, front: across(0, 1), side: across(2, 1), above: across(0, 2), part: numbers.slice(i + 3, i + 7), shade: numbers[i + 9] });
    }
    return made;
}

const sum = (list, key) => list.reduce((total, one) => total + one[key], 0);
const reach = (list, axis) => { const all = list.flatMap(one => one.corners.map(corner => corner[axis])); return [Math.min(...all), Math.max(...all)]; };
const alike = (a, b, why) => assert.ok(Math.abs(a - b) < 1e-6, `${why ?? ''} ${a} is not ${b}`);

test('a block has a front, a back, a flat roof and two ends', () => {
    const made = triangles(block(box, PICTURE));

    assert.deepEqual([0, 1, 2].map(axis => reach(made, axis)), [[-7, 7], [0, 6], [0, 8]]);
    alike(sum(made, 'front'), 2 * 14 * 6, 'front and back');
    alike(sum(made, 'side'), 2 * 8 * 6, 'both ends');
    alike(sum(made, 'above'), 14 * 8, 'the roof');
    assert.deepEqual([...new Set(made.map(one => one.part[0]))].sort(), [100, 200, 210], 'it is drawn with its picture, that of its ends and that of its back');
});

test('the back of a house with a ridge slopes down like its front', () => {
    // A wall 5 high, and a roof that goes 8 back while it goes 4 up.
    const made = triangles(block({ ...parts, surfaces: [0, 14, 0, 5, 0, 0, 0, 14, 5, 17, 0, 8], ends: [0, 14, 8, 1], tall: 9 }, { ...PICTURE, height: 17 }));

    assert.deepEqual(reach(made, 2), [0, 16]);
    assert.deepEqual(reach(made, 1), [0, 9]);
    alike(sum(made, 'above'), 14 * 16, 'both slopes');
    alike(sum(made, 'side'), 2 * (16 * 5 + 16 * 4 / 2), 'both ends, up to the ridge');
    for (const corner of made.flatMap(one => one.corners).filter(([, up]) => up === 9)) assert.equal(corner[2], 8, 'the ridge is in the middle');
});

test('where a high and a low part meet, only what the low one does not cover is drawn', () => {
    const made = triangles(block({ ...parts, surfaces: [0, 7, 0, 8, 0, 0, 0, 7, 8, 14, 0, 6, 7, 7, 0, 4, 0, 0, 7, 7, 4, 10, 0, 6], ends: [0, 14, 6, 0] }, PICTURE));
    const inner = made.filter(one => one.corners.every(([x]) => x === 0));

    alike(sum(inner, 'side'), 6 * 4);
    assert.deepEqual(reach(inner, 1), [4, 8]);
});

test('two things in one picture have ends of their own', () => {
    const made = triangles(block({ ...parts, surfaces: [0, 5, 0, 8, 0, 0, 0, 5, 8, 14, 0, 6, 9, 5, 0, 8, 0, 0, 9, 5, 8, 14, 0, 6], ends: [0, 5, 6, 0, 9, 5, 6, 0] }, PICTURE));

    alike(sum(made, 'side'), 4 * 6 * 8);
    assert.ok(made.every(one => one.corners.every(([x]) => x <= -2 || x >= 2)), 'nothing is between them');
});

test('a chimney does not make the back of the roof higher', () => {
    // Two of its columns go up four more where the ridge is.
    const made = triangles(block({ ...parts, surfaces: [0, 14, 0, 5, 0, 0, 0, 14, 5, 17, 0, 8, 6, 2, 17, 21, 8, 8], ends: [0, 14, 8, 1], tall: 13 }, { ...PICTURE, height: 21 }));

    assert.equal(reach(made, 1)[1], 13);
    for (const [, up, far] of made.flatMap(one => one.corners)) if (far > 8.01) assert.ok(up <= 9, `${up} at ${far}`);
});

test('where a steep and a flatter roof cross, each shows only what is above the other', () => {
    // One roof goes from 4 up to 12 and the other from 8 up to 10, both 8 back, so they are level two thirds of the way back.
    const made = triangles(block({ ...parts, surfaces: [0, 7, 0, 4, 0, 0, 0, 7, 4, 20, 0, 8, 7, 7, 0, 8, 0, 0, 7, 7, 8, 18, 0, 8], ends: [0, 14, 8, 0], tall: 12 }, { ...PICTURE, height: 20 }));
    const inner = made.filter(one => one.corners.every(([x]) => x === 0));

    alike(sum(inner, 'side'), 4 * (16 / 3) / 2 + 2 * (8 / 3) / 2);
});

test('a bush at the corner of a house is not as deep as the house', () => {
    // The house is ten columns wide, eight high and six deep. The bush beside it is two high and one deep.
    const made = triangles(block({ ...parts, surfaces: [0, 10, 0, 8, 0, 0, 0, 10, 8, 14, 0, 6, 10, 4, 0, 2, 0, 0, 10, 4, 2, 3, 0, 1], ends: [0, 14, 6, 0] }, PICTURE));
    const bush = made.filter(one => one.corners.every(([x]) => x >= 3) && one.corners.some(([x]) => x > 3));

    assert.deepEqual([1, 2].map(axis => reach(bush, axis)), [[0, 2], [0, 1]]);
});

test('the back of a lower part is as low as its front', () => {
    // The lower part is four columns wide and four high. The rest is eight high.
    const made = triangles(block({ ...parts, surfaces: [0, 4, 0, 4, 0, 0, 0, 4, 4, 12, 0, 8, 4, 10, 0, 8, 0, 0, 4, 10, 8, 16, 0, 8], ends: [0, 14, 8, 0] }, { ...PICTURE, height: 16 }));
    const low = made.filter(one => one.corners.every(([x]) => x <= -3) && one.corners.some(([x]) => x < -3));

    assert.deepEqual(reach(low, 1), [0, 4]);
});

test('eaves far above a wider foot are not joined to it', () => {
    // One column has only the foot, and high above it the edge of a roof.
    const made = triangles(block({ ...parts, surfaces: [0, 14, 0, 5, 0, 0, 0, 14, 5, 13, 0, 8, 0, 1, 60, 70, 4, 4], ends: [0, 14, 8, 0] }, { ...PICTURE, height: 70 }));

    assert.deepEqual(reach(made, 1), [0, 5]);
});
