import { test } from 'node:test';
import assert from 'node:assert/strict';
import { pictureColour } from '../../SharpMUSH.Plugins.Map3D/js/colours.js';
import { STEP, byPlace, covered, dot, framed, fullGap, ghost, headroom, leaves, levelHeight, nearest, past, placeAt, placeCentre, relief, seen, sideAngle, solid, uncovered } from '../../SharpMUSH.Plugins.Map3D/js/geometry.js';
import { bridgesOver, edgesOf, leadsTo, pierOf } from '../../SharpMUSH.Plugins.Map3D/js/bridges.js';
import { groundAt, slopesOver } from '../../SharpMUSH.Plugins.Map3D/js/slopes.js';
import { TALL, boxesOf, corners, edgeKey, edgeOf, hides, masonry, nearestColour } from '../../SharpMUSH.Plugins.Map3D/js/edges.js';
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

test('ground is drawn as high over the lowest as its height says, and level ground stays level', () => {
    const hills = relief([0, 2, 5, 2, 0], headroom(1, 0, 0));
    assert.deepEqual([hills.lowest, hills.lifts.length], [0, 3]);
    hills.lifts.forEach((lift, i) => near(lift, [5, 2, 0][i] * hills.rise));
    assert.deepEqual(relief([7, 9], 3).lifts, relief([-1, 1], 3).lifts, 'only the differences are drawn');
    for (const level of [[], [4], [4, 4]]) assert.deepEqual([relief(level, 3).rise, relief(level, 3).lifts], [0, [0]]);
});

test('the highest ground of a level stays under the level above it, however high it is and however far they are spread', () => {
    const gap = fullGap(3, 12);
    for (let spread = 0; spread <= 1; spread += 0.05)
        assert.ok(relief([0, 1000], headroom(3, spread, gap)).lifts[0] < levelHeight(1, spread, gap), `spread ${spread}`);
    assert.ok(relief([0, 1000], headroom(1, 0, 0)).lifts[0] <= 3 + 1e-9, 'one level has no other over it, but a mountain still fits in the view');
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

test('a wall over several places is cut where one place ends and the next begins', () => {
    const cut = part => byPlace(part, 0.5).map(piece => piece.map(number => Math.round(number * 1000) / 1000));
    assert.deepEqual(cut([0, 0.75, 2, 0.25]), [[0, 0.75, 1, 0.25], [1, 0.75, 1, 0.25]]);
    assert.deepEqual(cut([0.25, 0.25, 0.5, 1]), [[0.25, 0.25, 0.5, 0.25], [0.25, 0.5, 0.5, 0.75]], 'a wall is as far south of its place as it is high');
    for (const part of [[-1.25, -2.5, 3, 0.25], [0.375, 1, 0.25, 4]]) for (const [x, z, w, d] of byPlace(part, 0.5)) {
        const corners = [0.01, 0.99].flatMap(a => [0.01, 0.99].map(b => placeAt('square', x + a * w, z - 0.5 + b * d).join()));
        assert.equal(new Set(corners).size, 1);
    }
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

const PIECE = { eaves: 48, deep: 32, side: [64, 32, 32], inset: 3, whole: false, chimney: null };
const cut = (left, more = {}) => ({ left, top: 0, width: 32, height: 80, frames: 1, roof: { ...PIECE, ...more } });
// A house of three by three tiles: fronts with a door between them, a ridge, and the last row of the roof. Its corner is at -16, -96.
const HOUSE = [cut(0), cut(200), cut(300), cut(400)], BARREL = { left: 0, top: 0, width: 20, height: 40, frames: 1, roof: null };
const house = [[0, 1, 0], [2, 2, 2], [3, 3, 3]].flatMap((row, back) => row.flatMap((number, x) => [number, 0, x * 32, -2 - 32 * back, 4]));
const OVER = [-16, -96, 80, 0, -48];
const alike = (a, b, why) => assert.ok(Math.abs(a - b) < 1e-9, `${why ?? ''} ${a} is not ${b}`);

test('the roof of a building of rooms slopes up from its front and back walls to the ridge', () => {
    const { parts } = solid([...HOUSE, BARREL], [...house, 4, 0, 0, 62, 4], OVER), roof = parts.filter(part => part.side === 'roof' && part.x === 0).sort((a, b) => b.z - a.z);

    // The ridge divides the middle row, so there are four parts from south to north. Each begins where the last one ends.
    assert.equal(roof.length, 4);
    alike(roof[1].z, -32); alike(roof[1].h, 16); alike(roof[1].up, 48 + 16); alike(roof[1].up + roof[1].tilt, 48 + 24, 'the ridge');
    alike(roof[2].z, -48); alike(roof[2].up, 48 + 24); alike(roof[2].up + roof[2].tilt, 48 + 16);
    for (const [i, part] of roof.slice(1).entries()) (alike(roof[i].z - roof[i].h, part.z), alike(roof[i].up + roof[i].tilt, part.up));
    assert.ok(roof[0].z > 0 && roof[0].up < 48, 'it reaches past the front wall');
    assert.ok(roof[3].z - roof[3].h < -96 && roof[3].up + roof[3].tilt < 48, 'and past the back');
    assert.deepEqual(roof.map(part => [part.top, part.height]), [[0, 32], [16, 16], [0, 16], [0, 32]]);
});

test('a level roof ends at the walls, and what stands on it is not sunk into it', () => {
    const level = more => HOUSE.map(each => ({ ...each, ...more, roof: { ...each.roof, flat: true } })), { parts } = solid(level(), house, OVER);
    const roof = parts.filter(part => part.side === 'roof');
    for (const part of roof) (alike(part.up, 48), alike(part.tilt, 0), assert.ok(part.z <= 0 && part.z - part.h >= -96));
    alike(roof.reduce((sum, part) => sum + part.w * part.h, 0), 96 * 96, 'all of it');
    for (const side of ['west', 'east']) assert.ok(parts.filter(part => part.side === side && part.cut).every(part => part.up + Math.max(...part.cut) <= 48), 'no gable');

    // A tank of 12 by 20 on the middle row, whose lowest row is on the roof.
    const tank = { left: 500, top: 0, width: 32, height: 100, frames: 1, roof: { ...PIECE, flat: true, chimney: [[10, 0, 12, 20]] } }, things = house.map((number, i) => i === 20 ? 4 : number);
    const stands = solid([...level(), tank], things, OVER).parts.filter(part => part.left === 510 && part.width === 12);
    alike(Math.min(...stands.map(part => part.up)), 48);
});

test('the walls of a building stand on the edges of the places it covers', () => {
    const { parts } = solid(HOUSE, house, OVER), on = side => parts.filter(part => part.side === side && !part.cut);

    assert.deepEqual(on('south').map(part => [part.x, part.z, part.left, part.up, part.h]), [[0, 0, 0, 0, 48], [32, 0, 200, 0, 48], [64, 0, 0, 0, 48]]);
    assert.ok(on('north').every(part => part.z === -96 && part.up === 0));
    alike(on('north').reduce((sum, part) => sum + part.w, 0), 96 - 6, 'as wide as the front between its ends');
    assert.deepEqual([...new Set(on('west').map(part => part.x))], [-13]);
    assert.deepEqual([...new Set(on('east').map(part => part.x))], [77]);
    assert.ok([...on('north'), ...on('west')].every(part => part.left === 64), 'the plain part of the front, not a door');
});

test('the wall at each end goes up to the roof', () => {
    const { parts } = solid(HOUSE, house, OVER);
    for (const side of ['west', 'east']) {
        const gable = parts.filter(part => part.side === side && part.cut), highest = part => part.up + Math.max(...part.cut);
        alike(Math.max(...gable.map(highest)), 48 + 24);
        // The left of the west side is north, and of the east side south.
        const southern = gable.find(part => part.z === -16);
        assert.deepEqual(southern.cut, side === 'west' ? [16, 0] : [0, 16]);
        assert.ok(southern.top + southern.height <= 32 + 36, 'without the stones at the foot of the wall');
    }
});

test('two roofs over one building meet in the wall between them', () => {
    // The western half has its ridge further north than the eastern one, which is one row deep less.
    const things = house.filter((_, i) => !(Math.floor(i / 5) === 8)), { parts } = solid(HOUSE, things, [-16, -96, 48, 0, -48, 48, -64, 80, 0, -32]);
    const inner = parts.filter(part => part.x === 48 && part.cut);
    assert.ok(inner.some(part => part.side === 'east') && inner.some(part => part.side === 'west'));
    assert.equal(parts.filter(part => part.x === 48 && part.up === 0 && part.side === 'east').length, 0, 'no wall on the ground inside it');
});

test('a chimney stands upright on the ridge, and its smoke leaves its top', () => {
    const chimney = { ...cut(500, { chimney: [[10, 0, 17, 5, 12, 5, 13, 29]] }), height: 98 };
    const { parts, chimneys } = solid([...HOUSE, chimney], house.with(4 * 5, 4), OVER), stack = parts.filter(part => part.left >= 500);

    assert.deepEqual(stack.map(part => part.side), ['south', 'north', 'east', 'west', 'roof', 'south', 'north', 'east', 'west']);
    const shaft = stack.at(-4), top = 48 + 24 - 13 / 4 + 34;
    alike(shaft.z, -48 + 6.5); alike(shaft.up, 48 + 24 - 13 / 4, 'its foot is in the roof');
    assert.deepEqual(chimneys, [{ x: 32, z: -34, wide: 32, at: [32 - 16 + 10 + 8.5, -48, top] }]);
    assert.ok(parts.filter(part => part.side === 'roof' && part.x === 32 && part.z <= -32).every(part => part.left < 500), 'the roof under it is that of the ridge beside it');
});

test('each part of a building moves with the picture it is taken from', () => {
    const chimney = { ...cut(500, { chimney: [[10, 0, 17, 40]] }), height: 98, frames: 2 }, front = { ...cut(0), frames: 4 };
    const { parts } = solid([front, ...HOUSE.slice(1), chimney], house.with(4 * 5, 4), OVER);

    assert.ok(parts.filter(part => part.side === 'roof' && part.x === 32 && part.left < 500).every(part => part.frames === 1 && part.each === 80), 'the roof under the chimney is that of the ridge');
    assert.ok(parts.filter(part => part.side === 'south' && part.left === 0).every(part => part.frames === 4));
    assert.ok(parts.filter(part => part.side === 'west' && part.left < 500).every(part => part.frames === 1), 'the plain wall stands still');
});

test('a building of one picture has a roof with a ridge along its middle, and a clean roof under its chimney', () => {
    const inn = { left: 100, top: 0, width: 96, height: 120, frames: 1, roof: { eaves: 48, deep: 64, side: [103, 72, 29], inset: 3, whole: true, chimney: [[40, 0, 16, 40]] } };
    const { parts } = solid([inn], [0, 0, 0, 0, 4], []), roof = parts.filter(part => part.side === 'roof' && part.top > 0);

    alike(Math.max(...roof.map(part => part.up + part.tilt)), 48 + 16);
    assert.deepEqual(roof.slice(0, 3).map(part => [part.left, part.width]), [[100, 40], [124, 16], [156, 40]]);
    assert.ok(parts.filter(part => part.side === 'west' && part.x === -45).every(part => part.left >= 103 && part.left + part.width <= 132));
    assert.ok(parts.filter(part => part.side === 'north' && part.up === 0).every(part => part.z === -64));
});

test('the light of a lamp fades over a building from one of its pieces to the next', () => {
    // The lamp stands in front of the south-western piece.
    const lit = house.map((part, i) => i % 5 !== 4 ? part : i === 4 ? 4 * 4 : 0);
    const { parts } = solid(HOUSE, lit, OVER), front = parts.filter(part => part.side === 'south').sort((a, b) => a.x - b.x);

    assert.deepEqual(front.map(part => part.lamps.slice(0, 2)), [[4, 2], [2, 0], [0, 0]], 'where two pieces meet both have as much');
    for (const part of parts.filter(part => part.side === 'west' && !part.cut)) assert.ok(part.lamps[1] >= part.lamps[0], 'the west side is lighter towards the lamp');
    for (const part of parts) {
        assert.ok(part.lamps.every(light => light >= 0 && light <= 4));
        if (part.side !== 'roof') assert.deepEqual(part.lamps.slice(0, 2), part.lamps.slice(2), 'as light at the top as at the foot');
    }
});

test('each part of a building says which thing it is from, whose ground it stands on', () => {
    const inn = { left: 100, top: 0, width: 96, height: 120, frames: 1, roof: { eaves: 48, deep: 64, side: [103, 72, 29], inset: 3, whole: true, chimney: null } };
    const { parts } = solid([BARREL, inn], [0, 0, 0, 64, 4, 1, 0, 0, 0, 4, 1, 0, 200, 0, 4], []);

    assert.deepEqual([...new Set(parts.map(part => part.thing))], [1, 2]);
    assert.ok(parts.every(part => part.thing === (part.x < 100 ? 1 : 2)));
});

test('what is not a building has no solid parts', () => {
    assert.deepEqual(solid([BARREL], [0, 0, 0, 64, 4], []), { parts: [], chimneys: [] });
});

/** The height of the ground of a place at a point, with the numbers of the slopes on the map and how high each place is. */
const ground = (kind, numbers, lift) => {
    const over = slopesOver(kind, numbers);
    return (place, x, z) => over.has(place.join()) ? groundAt(over.get(place.join()), place, lift, x, z) : lift(...place);
};

test('a road climbs from the low place to the edge of the high one, and the ground beside it is level again further out', () => {
    for (const [kind, reach] of [['square', 0.5], ['hex', 0.43], ['pointy-hex', 0.43]]) {
        const at = ground(kind, [0, 0, 0, 1, -1, 2, 150, 0], (x, y) => y > 0 ? 4 : 0);
        const [[x, z], [ex, ez]] = [placeCentre(kind, 0, 0), placeCentre(kind, 0, 1)], [dx, dz] = [ex - x, ez - z];
        const on = (place, along, across = 0) => at(place, x + dx * along - dz * across, z + dz * along + dx * across);
        near(on([0, 0], -0.5), 0);
        near(on([0, 0], 0), 2);
        near(on([0, 0], 0, 0.14), 2);
        near(on([0, 0], 0.5), 4);
        near(on([0, 1], 0.5), 4);
        near(on([0, 1], 1), 4);
        near(on([0, 0], 0, reach + 0.001), 0);
        assert.ok(on([0, 0], 0, 0.3) > 0 && on([0, 0], 0, 0.3) < 2, 'the bank is between the road and the low ground');
    }
});

test('ground beside a climbing road has no step but at a cliff, which is lower the nearer it is to the road', () => {
    const cases = [
        ['square', [0, 0, 0, 1, -3, 4, 150, 0], y => y > 0 ? 4 : 0],
        ['square', [0, 0, 1, 1, 0, 2, 150, 0], y => y > 0 ? 4 : 0],
        ['hex', [0, 0, 0, 1, -3, 4, 150, 0], y => y > 0 ? 4 : 0],
        // Two lanes of a road that go up together.
        ['hex', [0, 0, 0, 1, 0, 2, 150, 2, 1, 0, 0, 1, 0, 2, 150, 3, 1, 0, 1, 1, 0, 2, 150, 1], y => y > 0 ? 4 : 0],
        ['pointy-hex', [0, 0, 0, 1, 0, 2, 150, 2, 1, 0, 0, 1, 0, 2, 150, 3, 1, 0, 1, 1, 0, 2, 150, 1], y => y > 0 ? 4 : 0],
    ];
    for (const [kind, numbers, tall] of cases) {
        const lift = (_, y) => tall(y), at = ground(kind, numbers, lift);
        for (let x = -1.5; x < 2.5; x += 0.0131) for (let z = -2; z < 3; z += 0.0127) {
            const place = placeAt(kind, x, z), here = at(place, x, z);
            assert.ok(here > -1e-3 && here < 4 + 1e-3, `${kind} is ${here} high at ${x},${z}`);
            for (const [ox, oz] of [[x + 0.01, z], [x, z + 0.01]]) {
                const other = placeAt(kind, ox, oz), there = at(other, ox, oz);
                if (lift(...other) === lift(...place)) assert.ok(Math.abs(there - here) < 0.35, `${kind} goes from ${here} to ${there} at ${x},${z}`);
                else assert.ok((there - here) * Math.sign(lift(...other) - lift(...place)) > -0.35, `the high side of the cliff is the higher at ${x},${z}`);
            }
        }
    }
});

test('a slanting road moves the ground beside it, and not that of places past its ends', () => {
    for (const [start, high] of [[-1, (x, y) => x === 1 && y === 1], [0, (x, y) => x === 0 && y === -1 || x > 0 && y > 0]]) {
        const lift = (x, y) => high(x, y) ? 2 : 0, at = ground('square', [0, 0, 1, 1, start, 2, 150, 0], lift);
        for (const place of start < 0 ? [[2, 1], [1, 2]] : [[2, 1], [1, 2], [0, -1], [-1, 0]]) {
            const [cx, cz] = placeCentre('square', ...place);
            for (const dx of [-0.49, 0, 0.49]) for (const dz of [-0.49, 0, 0.49])
                if (Math.hypot(cx + dx - 1, cz + dz + 1) > 0.05) near(at(place, cx + dx, cz + dz), lift(...place));
        }
    }
});

/** The bridge on the place 0,0 that goes the ways given as bits, with half the width of its road in thousandths of a tile. */
const bridge = (kind, leads, { lanes = 0, half = 250 } = {}) => bridgesOver(kind, [0, 0, 1, leads, lanes, half, 5, 6, 7]).get('0,0');

test('a bridge has an edge along both sides of its road, from one end of the place to the other', () => {
    for (const [kind, sides] of [['square', 4], ['hex', 6], ['pointy-hex', 6]]) {
        for (let side = 0; side < sides / 2; side++) {
            const over = bridge(kind, 1 << side | 1 << side + sides / 2), edges = edgesOf(over);
            const [ex, ez] = placeCentre(kind, ...over.ways[0].step), long = Math.hypot(ex - over.x, ez - over.z);
            const total = facing => edges.filter(edge => Math.abs(Math.sin((edge[3] - facing) / 2)) < 0.001).reduce((sum, edge) => sum + edge[2], 0);
            for (const turn of [-1, 1]) near(total(over.ways[0].angle + turn * Math.PI / 2), long);
            for (const [x, z] of edges) assert.ok(Math.abs((x - over.x) * -Math.sin(over.ways[0].angle) + (z - over.z) * Math.cos(over.ways[0].angle)) - over.half < 0.001);
        }
    }
});

test('a wide bridge has an edge only on the side with no other lane', () => {
    const over = bridge('square', 0b0101, { lanes: 0b0010 });
    assert.ok(edgesOf(over).length > 0);
    for (const [, z] of edgesOf(over)) assert.ok(z > over.z, 'the lane to the north has its own edge there');
});

test('the edge of a bend and of a crossing has no gap and leaves the ways open', () => {
    const ends = ([x, z, long, facing]) => [-1, 1].map(end => [x - Math.sin(facing) * end * long / 2, z + Math.cos(facing) * end * long / 2]);
    for (const [kind, leads] of [['square', 0b0011], ['square', 0b0111], ['square', 0b1111], ['hex', 0b000101], ['pointy-hex', 0b010101]]) {
        const over = bridge(kind, leads), points = edgesOf(over).filter(edge => edge[2] > 0.001).flatMap(ends);
        const alone = points.filter((point, i) => !points.some((other, j) => i !== j && Math.hypot(point[0] - other[0], point[1] - other[1]) < 0.01));
        // Only where a way leaves the place does an edge end, once on each side of the road.
        assert.equal(alone.length, 2 * over.ways.length, `${kind} ${leads.toString(2)}`);
        for (const [x, z] of alone) assert.ok(over.ways.some(({ angle, far }) => Math.abs((x - over.x) * Math.cos(angle) + (z - over.z) * Math.sin(angle) - far) < 0.001));
    }
});

test('a pier stands under the road, and the road goes only to the places it leads to', () => {
    const over = bridge('square', 0b0101);
    for (const [x, z] of pierOf(over)) assert.ok(Math.hypot(x - over.x, z - over.z) < over.half);
    assert.ok(leadsTo(over, [0, 0], [1, 0]) && leadsTo(over, [0, 0], [-1, 0]));
    assert.ok(!leadsTo(over, [0, 0], [0, 1]), 'a road to the north goes under it');
    assert.deepEqual([over.under, over.deck, over.edge, over.pier], [1, 5, 6, 7]);
});

test('an edge is the same from either of its places, whatever the shape', () => {
	for (const kind of ['square', 'hex', 'pointy-hex']) {
		for (const side of ['e', 'ne', 'n', 'nw', 'w', 'sw', 's', 'se']) {
			const angle = sideAngle(kind, side);
			if (angle === null) continue;
			const edge = edgeOf(kind, [3, -2], angle), back = edgeOf(kind, edge.to, angle + Math.PI);
			assert.deepEqual(back.to, [3, -2], `${kind} ${side}`);
			assert.equal(edgeKey(edge.from, edge.to), edgeKey(back.from, back.to));
			assert.ok(Math.hypot(edge.x - back.x, edge.z - back.z) < 1e-9, 'its middle is where the two places touch');
		}
	}
});

test('a wall closes the corner with the next, and a door stands between posts no wider than the wall', () => {
	const east = edgeOf('square', [0, 0], 0);
	const [wall] = boxesOf(east, 'wall');
	assert.ok(wall.long > 1 && wall.thick < 0.3 && wall.high === TALL);
	const shut = boxesOf(east, 'door'), open = boxesOf(east, 'open');
	assert.deepEqual(shut.map(box => box.made), ['stone', 'stone', 'wood']);
	assert.ok(Math.abs(shut.reduce((sum, box) => sum + box.long, 0) - 1) < 1e-9, 'posts and door fill the edge');
	assert.notEqual(open[2].angle, shut[2].angle);
	const far = Math.hypot(open[2].x - shut[2].x, open[2].z - shut[2].z);
	assert.ok(far > 0.3 && far < 0.7, 'the open door still hangs from a post');
	const [step] = boxesOf(east, 'wall', 0.5, 1);
	assert.deepEqual([step.low, step.high], [0.5, 1 + TALL], 'over a step in the ground it goes down to the lower side');
});

test('the triangles of a wall are whole, and use only the picture', () => {
	const data = corners(boxesOf(edgeOf('square', [5, 7], Math.PI / 2), 'door', 0, 1.5)), { wide, high } = masonry(null);
	assert.equal(data.length % 33, 0);
	for (let i = 0; i < data.length; i += 11) {
		assert.ok(data[i + 7] >= 0 && data[i + 7] <= wide, `across ${data[i + 7]}`);
		assert.ok(data[i + 8] >= 0 && data[i + 8] <= high, `down ${data[i + 8]}`);
		assert.ok(data[i + 9] > 0.7 && data[i + 9] <= 1.05, `light ${data[i + 9]}`);
	}
});

test('masonry repeats without a seam and is coloured from the palette', () => {
	const { pixels, wide, high } = masonry(null), at = (x, y) => [...pixels.slice((y * wide + x) * 4, (y * wide + x) * 4 + 3)].join();
	assert.equal(pixels.length, wide * high * 4);
	for (let y = 0; y < 32; y++) for (let x = 0; x < wide / 2; x++) assert.equal(at(x, y), at(x + wide / 2, y));
	// Every course has as much stone at the seam as anywhere: no column of joints runs from the ground to the top.
	for (let x = 0; x < wide / 2; x++) assert.ok(new Set(Array.from({ length: 26 }, (_, y) => at(x, y))).size > 1, `column ${x}`);
	assert.deepEqual(nearestColour([100, 100, 100], '000000ffffff6a6660'), [106, 102, 96]);
	const two = masonry('102030e0d0c0').pixels;
	assert.deepEqual([...new Set(Array.from({ length: two.length / 4 }, (_, i) => two.slice(i * 4, i * 4 + 3).join()))].sort(), ['16,32,48', '224,208,192']);
});

test('a wall hides what is behind it, and not what is before it, beside it or above it', () => {
	const wall = boxesOf(edgeOf('square', [0, 0], -Math.PI / 2), 'wall'), eye = [0.5, 1.5, 5];
	assert.ok(hides(wall, eye, [0.5, 0.4, -1.5]));
	assert.ok(!hides(wall, eye, [0.5, 0.4, 0]));
	assert.ok(!hides(wall, eye, [4, 0.4, -1.5]));
	assert.ok(!hides(wall, [0.5, 8, 1], [0.5, 0.4, -1.5]));
});
