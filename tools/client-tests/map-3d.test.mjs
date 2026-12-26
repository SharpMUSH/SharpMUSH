import { test } from 'node:test';
import assert from 'node:assert/strict';
import { pictureColour } from '../../SharpMUSH.Plugins.Map3D/js/colours.js';
import { STEP, covered, dot, framed, fullGap, ghost, leaves, levelHeight, nearest, past, placeAt, placeCentre, seen, sideAngle, solid, uncovered } from '../../SharpMUSH.Plugins.Map3D/js/geometry.js';
import { open } from '../../SharpMUSH.Plugins.Map3D/js/map3d.js';

// The arithmetic of the World map's 3D view (SharpMUSH.Plugins.Map3D/js).
const kinds = ['square', 'graph', 'hex', 'pointy-hex'];
const near = (actual, expected) => assert.ok(Math.abs(actual - expected) < 1e-9, `${actual} is not ${expected}`);

test('the place under the middle of a place, and just beside it, is that place, whatever the shape', () => {
    for (const kind of kinds) for (let x = -3; x <= 3; x++) for (let y = -3; y <= 3; y++) {
        const [cx, cz] = placeCentre(kind, x, y);
        for (const [dx, dz] of [[0, 0], [0.3, 0.1], [-0.3, 0.1], [0.1, -0.3], [0.1, 0.3]])
            assert.deepEqual(placeAt(kind, cx + dx, cz + dz), [x, y], `${kind} ${x},${y} moved by ${dx},${dz}`);
    }
});

test('a place\'s side faces its neighbour across that side', () => {
    const square = { n: [0, 1], e: [1, 0], s: [0, -1], w: [-1, 0] };
    const hex = { n: [0, 1], ne: [1, 0], se: [1, -1], s: [0, -1], sw: [-1, 0], nw: [-1, 1] };
    const pointy = { ne: [0, 1], e: [1, 0], se: [1, -1], sw: [0, -1], w: [-1, 0], nw: [-1, 1] };
    for (const [kind, sides] of [['square', square], ['hex', hex], ['pointy-hex', pointy]])
        for (const [side, [x, y]] of Object.entries(sides)) {
            const [from, to] = [placeCentre(kind, 0, 0), placeCentre(kind, x, y)], angle = sideAngle(kind, side);
            const length = Math.hypot(to[0] - from[0], to[1] - from[1]);
            near((to[0] - from[0]) / length, Math.cos(angle));
            near((to[1] - from[1]) / length, Math.sin(angle));
        }
    for (const kind of kinds) for (const side of ['u', 'd']) assert.equal(sideAngle(kind, side), null);
});

test('past the edge of a slanted map lies the sky, or the colour of a set with none', () => {
    const light = { haze: [0.4, 0.5, 0.6] };
    assert.deepEqual(past(null, light), light.haze);
    assert.deepEqual(past(0xff0033, light), [1, 0, 0.2]);
    assert.deepEqual(past(0, light), [0, 0, 0]);
});

test('spreading the levels moves each one further from the lowest, and closing them leaves a step', () => {
    const gap = fullGap(5, 18);
    assert.equal(levelHeight(0, 1, gap), 0);
    near(levelHeight(3, 0, gap), 3 * STEP);
    for (let spread = 0.1; spread <= 1; spread += 0.1) assert.ok(levelHeight(4, spread, gap) > levelHeight(4, spread - 0.1, gap));
});

test('a map of one level has nothing to spread, and a small or very tall one still opens', () => {
    assert.equal(fullGap(1, 20), 0);
    assert.ok(fullGap(3, 1) >= 1.5);
    assert.ok(fullGap(64, 30) >= 1.5);
    assert.ok(fullGap(2, 20) <= 14, 'two levels are not flung further apart than they are wide');
});

test('the levels over the chosen one are faint when closed up and whole when spread', () => {
    assert.ok(ghost(0) < 0.2);
    assert.equal(ghost(0.55), 1);
});

test('the other levels are whole until they are made transparent, and never quite gone', () => {
    assert.equal(seen(0), 1);
    assert.ok(seen(0.5) < 0.6);
    assert.ok(seen(1) > 0 && seen(1) < 0.1);
});

test('a way out of a room begins where the room ends, whichever side it leaves by', () => {
    const half = [0.4, 0.1, 0.3];
    near(leaves(half, [2, 0, 0]), 0.2);
    near(leaves(half, [0, 0, -3]), 0.1);
    near(leaves(half, [0, 5, 0]), 0.02);
    near(leaves(half, [1, 0, 1]), 0.3);
    assert.ok(leaves(half, [0.2, 0, 0]) > 1, 'a way that ends inside the room never leaves it');
    assert.equal(leaves([0, 0, 0], [1, 2, 3]), 0);
});

test('a way out by a round corner or a hexagon begins at what is drawn', () => {
    const half = [0.4, 0.1, 0.4], round = 0.1;
    near(leaves(half, [2, 0, 0], round), 0.2);
    near(leaves(half, [1, 0, 1], round), 0.3 + 0.1 * Math.SQRT1_2);
    near(leaves(half, [1, 0, -1], round), 0.3 + 0.1 * Math.SQRT1_2);
    const [side, corner] = [0.4 * Math.sqrt(3) / 2, 0.4];
    near(leaves(half, [0, 0, 1], 0, 1), side);
    near(leaves(half, [1, 0, 0], 0, 1), corner);
    near(leaves(half, [1, 0, 0], 0, 2), side);
    near(leaves(half, [0, 0, 1], 0, 2), corner);
    near(leaves(half, [0, 5, 0], 0, 1), 0.02);
});

test('a ray meets the first level that has something there', () => {
    const level = (y, has) => ({ y, hit: x => has(x) ? { y } : null });
    const down = [0, -1, 0];
    const tops = [level(0, () => true), level(2, x => x > 5), level(4, () => false)];
    assert.deepEqual(nearest([6, 10, 0], down, tops), { y: 2 });
    assert.deepEqual(nearest([1, 10, 0], down, tops), { y: 0 });
    assert.equal(nearest([1, 10, 0], [0, 1, 0], tops), null, 'nothing is above the camera');
});

test('a point is covered by what stands between it and the eye, not by what is beside or behind it', () => {
    // Ground from 0 to 4 at height 2, seen from high up in the south.
    const ground = { y: 2, hit: (x, z) => x >= 0 && x <= 4 && z >= 0 && z <= 4 ? {} : null }, eye = [2, 10, 10];

    assert.equal(covered(eye, [2, 0, 0], [ground]), true);
    assert.equal(covered(eye, [2, 0, 6], [ground]), false, 'seen past the near edge');
    assert.equal(covered(eye, [9, 0, 0], [ground]), false, 'seen past the side');
    assert.equal(covered(eye, [2, 3, 2], [ground]), false, 'over the ground');
    assert.equal(covered(eye, [2, 0, 0], []), false);
});

test('a label that would cover one already shown is left out', () => {
    const box = (x, y) => ({ x, y, w: 10, h: 4 });
    assert.deepEqual(uncovered([box(0, 0), box(5, 2), box(10, 0), box(12, 3), box(0, 4)]), [true, false, true, false, true]);
});

test('a wide map and a tall tower on its far side are both within the view, close to its sides', () => {
    // Looking north and down at a map of 26 by 12, with a tower of 4 at its far corner.
    const pitch = 0.62, [sin, cos] = [Math.sin(pitch), Math.cos(pitch)];
    const axes = { right: [1, 0, 0], up: [0, cos, -sin], ahead: [0, -sin, -cos] }, slopes = [0.4, 0.8], sides = [-0.9, 0.95, -0.9, 0.8];
    const points = [[0, 0, 0], [26, 0, 0], [0, 0, 12], [26, 0, 12], [26, 4, 0]];

    const { target, far } = framed(points, [13, 0, 6], axes, slopes, sides);

    const at = points.map(point => {
        const d = point.map((part, i) => part - target[i]), deep = dot(d, axes.ahead) + far;
        return [dot(d, axes.right) / (deep * slopes[1]), dot(d, axes.up) / (deep * slopes[0])];
    });
    const [x, y] = [0, 1].map(axis => at.map(one => one[axis]));
    assert.ok(Math.min(...x) > sides[0] - 0.01 && Math.max(...x) < sides[1] + 0.01, `across: ${x}`);
    assert.ok(Math.min(...y) > sides[2] - 0.01 && Math.max(...y) < sides[3] + 0.01, `upward: ${y}`);
    assert.ok(Math.max(...x) - Math.min(...x) > 1.8 || Math.max(...y) - Math.min(...y) > 1.65, 'it is no further away than it must be');
});

test('a browser without WebGL gets no drawing', () => {
    assert.equal(open({}, { getContext: () => null }, {}, {}, {}), null);
});

test('a picture gives the hue most of its colour is of, and a grey one none', () => {
    const picture = (...parts) => parts.flatMap(([count, ...pixel]) => Array.from({ length: count }, () => pixel).flat());
    const hue = colour => Number(/^oklch\(0\.65 [\d.]+ ([\d.]+)\)$/.exec(colour)[1]);
    const [sea, brick, grey] = [[40, 110, 200, 255], [180, 70, 50, 255], [120, 122, 121, 255]];
    const blue = hue(pictureColour(picture([10, ...sea])));
    assert.ok(blue > 240 && blue < 270, `${blue} is not blue`);
    near(hue(pictureColour(picture([60, ...grey], [30, ...sea], [10, ...brick]))), blue);
    const red = hue(pictureColour(picture([60, ...grey], [10, ...sea], [30, ...brick])));
    assert.ok(red > 20 && red < 50, `${red} is not brick red`);
    assert.equal(pictureColour(picture([100, ...grey])), null);
    assert.equal(pictureColour(picture([100, ...grey], [2, ...sea])), null, 'a speck of colour is not the picture\'s');
    assert.equal(pictureColour(picture([10, 40, 110, 200, 0])), null, 'what is see-through is not there');
});

test('a colour whose hues lie either side of 0 is not split', () => {
    const pink = i => i % 2 ? [220, 80, 130, 255] : [220, 80, 150, 255];
    const mixed = Array.from({ length: 40 }, (_, i) => pink(i)).flat();
    const hue = Number(/ ([\d.]+)\)$/.exec(pictureColour(mixed))[1]);
    assert.ok(hue < 20 || hue > 340, `${hue} is not pink`);
});

test('a building of rooms is solid: its roof lies over it, and each open side has a wall', () => {
    const wall = variants => ({ left: 0, top: 0, width: 32, height: 80, frames: 1, eaves: 48, slices: Array(variants).fill([]) });
    const cuts = [wall(4), { ...wall(1), left: 200 }, { ...wall(4), left: 300 }, { left: 0, top: 0, width: 20, height: 40, frames: 1 }];
    // A front of an end, a door and an end; two rows of roof behind it; and a barrel in the street.
    const things = [0, 1, 2].flatMap(x => [[[0, 0], [1, 0], [0, 1]][x], [2, 2], [2, 2]].flatMap(([cut, variant], row) => [cut, variant, x * 32, 0 - row * 32, 4])).concat([3, 0, 0, 64, 4]);
    const parts = solid(cuts, things), on = side => parts.filter(part => part.side === side);

    assert.equal(on('roof').length, 9);
    assert.ok(on('roof').every(part => part.up === 48 && part.tall === undefined && part.height === 32));
    assert.deepEqual(on('south').map(part => [part.x, part.z, part.left]), [[0, 0, 0], [32, 0, 200], [64, 0, 32]]);
    assert.deepEqual([on('north').length, on('west').length, on('east').length], [3, 3, 3]);
    assert.deepEqual([...new Set(on('west').map(part => part.x))], [-16]);
    assert.deepEqual([...new Set([...on('north'), ...on('east')].map(part => part.left))], [64], 'the plain part of the front, not a door');
    assert.deepEqual(solid(cuts, [3, 0, 0, 64, 4]), []);

    // A chimney in the middle of the roof is 18 rows taller than one tile. It stands up from the roof of the piece beside it.
    const smoking = things.with(4 * 5, 4), risen = solid([...cuts, { ...wall(4), left: 500, height: 98 }], smoking);
    assert.equal(risen.filter(part => part.side === 'roof' && part.left === 364 && part.height === 32).length, 9 - 3);
    const stack = risen.filter(part => part.left >= 500);
    assert.deepEqual(stack.map(part => part.side), ['south', 'north', 'east', 'west']);
    assert.ok(stack.every(part => part.up === 48 && part.height === 18 && part.x === 32 && part.z === -48));
});
