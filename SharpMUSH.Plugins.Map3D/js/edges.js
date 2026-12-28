// The walls and doors on the edges between places: where they stand, the shape they have, and the masonry and planks they are drawn with.

import { HEX, placeAt, placeCentre } from './geometry.js';

/** How high a wall stands and how thick it is, in cells. */
export const TALL = 0.8, THICK = 0.16;

/** How many pixels of the picture there are to a cell, and how wide it is. The stones repeat every half of it, so a wall can begin anywhere in the first half. */
const GRAIN = 32, WIDE = 128, HIGH = 64;

/** The rows of the picture that each part is drawn with: the side of a wall and its top, planks, and the edge of a plank. */
const ROWS = { stone: [0, 26], crown: [26, 6], wood: [32, 26], rim: [58, 6] };

/** What each part is coloured like: the joints of the masonry, its stones from dark to light, the edges the light is on, the same of the planks, and iron. */
const STONES = { joint: [44, 45, 54], stones: [[86, 85, 97], [98, 96, 109], [110, 108, 121]], lit: [142, 139, 153] };
const PLANKS = { joint: [48, 33, 24], planks: [[99, 68, 42], [115, 80, 50], [128, 91, 58]], lit: [152, 112, 74], iron: [58, 61, 70] };

/** How much of a doorway each of its posts takes, how thick and high the door between them is, and how far one that stands open is turned, as an angle. */
const POST = 0.1, LEAF = 0.07, DOOR = 0.7, OPEN = 1.35;

/** The edge between two places, whichever of them it is told from. */
export const edgeKey = (a, b) => [a, b].sort((one, other) => one[0] - other[0] || one[1] - other[1]).join(';');

/** The edge out of a place at an angle, clockwise from the east: its two places, where its middle is, how long it is, and the angle it runs at. */
export function edgeOf(kind, [x, y], angle) {
	const six = kind === 'hex' || kind === 'pointy-hex', out = six ? HEX / 2 : 0.5, [px, pz] = placeCentre(kind, x, y), way = [Math.cos(angle), Math.sin(angle)];
	return { from: [x, y], to: placeAt(kind, px + 2 * out * way[0], pz + 2 * out * way[1]), x: px + out * way[0], z: pz + out * way[1], long: six ? 0.5 : 1, angle: angle + Math.PI / 2 };
}

/**
 * The boxes an edge is made of, in cells: where the middle of each is, the angle it runs at, how long and thick it is, how high its foot and its top are, and what it is
 * made of. A wall goes on past its ends by half its thickness, so that two that meet at a corner close it.
 */
export function boxesOf({ x, z, long, angle }, is, low = 0, high = low) {
	const at = (along, across = 0) => /** @type {[number, number]} */ ([x + Math.cos(angle) * along - Math.sin(angle) * across, z + Math.sin(angle) * along + Math.cos(angle) * across]);
	const box = ([bx, bz], turn, length, thick, top, made) => ({ x: bx, z: bz, angle: angle + turn, long: length, thick, low, high: high + top, made });
	if (is === 'wall') return [box(at(0), 0, long + THICK, THICK, TALL, 'stone')];
	const post = POST * long, half = long / 2, wide = long - 2 * post;
	const posts = [-1, 1].map(end => box(at(end * (half - post / 2)), 0, post, THICK, TALL, 'stone'));
	if (is === 'door') return [...posts, box(at(0), 0, wide, LEAF, DOOR, 'wood')];
	// It hangs from its first post, and stands out from the wall.
	return [...posts, box(at(post - half + Math.cos(OPEN) * wide / 2, Math.sin(OPEN) * wide / 2), OPEN, wide, LEAF, DOOR, 'wood')];
}

/** How light a side is that faces a way: the south the most, as on what stands on the ground. */
const shade = angle => 0.87 + 0.13 * Math.sin(angle) - 0.07 * Math.cos(angle);

/** The corners of the triangles of boxes, as `shape` takes them: a point in cells, the part of the picture its side has, where in that it is, how light it is, and nothing. */
export function corners(boxes) {
	const out = [];
	const quad = (part, light, points) => { for (const i of [0, 1, 2, 0, 2, 3]) out.push(...points[i].slice(0, 3), ...part, points[i][3], part[1] + points[i][4], light, 0); };
	for (const { x, z, angle, long, thick, low, high, made } of boxes) {
		const [ax, az] = [Math.cos(angle), Math.sin(angle)], [half, deep] = [long / 2, thick / 2];
		const [side, top] = (made === 'stone' ? [ROWS.stone, ROWS.crown] : [ROWS.wood, ROWS.rim]).map(([row, rows]) => [0, row, WIDE, rows]);
		const point = (along, across, up, u, v) => [x + ax * along - az * across, up, -(z + az * along + ax * across), u, v];
		// Stones go on from one piece of a wall to the next; the planks of a door begin at its post.
		const from = made === 'stone' ? ((x * ax + z * az - half) * GRAIN % (WIDE / 2) + WIDE / 2) % (WIDE / 2) : 0;
		for (const [run, first, second, off, facing] of [
			[long, [-half, deep], [half, deep], from, angle + Math.PI / 2], [long, [half, -deep], [-half, -deep], from, angle - Math.PI / 2],
			[thick, [half, deep], [half, -deep], from, angle], [thick, [-half, -deep], [-half, deep], from, angle + Math.PI],
		]) {
			// A wall down to lower ground is as many rows of stones as it takes.
			for (let up = high; up > low + 0.001;) {
				const down = Math.max(low, up - side[3] / GRAIN), rows = (up - down) * GRAIN, end = off + run * GRAIN;
				quad(side, shade(facing), [point(...first, up, off, 0), point(...first, down, off, rows), point(...second, down, end, rows), point(...second, up, end, 0)]);
				up = down;
			}
		}
		const [start, stop, wide] = [from, from + long * GRAIN, Math.min(top[3], thick * GRAIN)];
		quad(top, 1, [point(-half, -deep, high, start, 0), point(-half, deep, high, start, wide), point(half, deep, high, stop, wide), point(half, -deep, high, stop, 0)]);
	}
	return new Float32Array(out);
}

/** The colour of a palette that is nearest to one: the masonry then belongs with the pictures beside it. Without a palette the colour itself. */
export function nearestColour([red, green, blue], colours) {
	let [best, off] = [[red, green, blue], Infinity];
	for (let i = 0; i + 6 <= (colours?.length ?? 0); i += 6) {
		const one = [0, 2, 4].map(part => parseInt(colours.slice(i + part, i + part + 2), 16)), far = 2 * (one[0] - red) ** 2 + 4 * (one[1] - green) ** 2 + 3 * (one[2] - blue) ** 2;
		if (far < off) [best, off] = [one, far];
	}
	return best;
}

/** The picture of the masonry and the planks, as pixels: `colours` are those of a palette, six digits each. */
export function masonry(colours) {
	const pixels = new Uint8ClampedArray(WIDE * HIGH * 4), like = colour => nearestColour(colour, colours);
	const fill = (left, top, wide, high, colour) => {
		for (let y = top; y < top + high; y++) for (let x = left; x < left + wide; x++) pixels.set([...colour, 255], (y * WIDE + x) * 4);
	};
	// The same stones every time, though no two courses are alike.
	let seed = 7;
	const chance = () => (seed = seed * 16807 % 2147483647) / 2147483647;
	const [joint, lit, stones] = [like(STONES.joint), like(STONES.lit), STONES.stones.map(like)], [gap, bright, iron, planks] = [like(PLANKS.joint), like(PLANKS.lit), like(PLANKS.iron), PLANKS.planks.map(like)];
	for (const half of [0, WIDE / 2]) {
		seed = 7;
		fill(half, 0, WIDE / 2, 32, joint);
		for (const [top, high] of [[0, 7], [7, 6], [13, 7], [20, 6], [26, 6]]) {
			// The joints of two courses don't meet, and the last stone goes on at the start of the next piece.
			const first = top % 2 * 6, end = first + WIDE / 2;
			for (let x = first; x < end;) {
				const wide = end - x < 19 ? end - x : 9 + Math.floor(chance() * Math.min(9, end - x - 17)), stone = top === 26 ? stones[2] : stones[Math.floor(chance() * 3)];
				for (let at = x; at < x + wide - 1; at++) {
					fill(half + at % (WIDE / 2), top, 1, high - 1, stone);
					fill(half + at % (WIDE / 2), top, 1, 1, lit);
				}
				x += wide;
			}
		}
	}
	fill(0, 32, WIDE, 32, gap);
	for (let x = 0; x < WIDE; x += 6) {
		fill(x, 32, 5, 26, planks[Math.floor(chance() * 3)]);
		fill(x, 32, 1, 26, bright);
	}
	for (const row of [36, 50]) fill(0, row, WIDE, 3, iron);
	fill(0, 58, WIDE, 6, planks[2]);
	return { pixels, wide: WIDE, high: HIGH };
}

/** Whether a wall is in front of a point, as seen from the eye: whether the way between them goes through one of these boxes, below its top. */
export function hides(boxes, eye, point) {
	const way = [0, 1, 2].map(axis => point[axis] - eye[axis]);
	return boxes.some(({ x, z, angle, long, high }) => {
		const [ax, az] = [Math.cos(angle), Math.sin(angle)], across = way[2] * ax - way[0] * az;
		if (Math.abs(across) < 1e-6) return false;
		const t = ((z - eye[2]) * ax - (x - eye[0]) * az) / across;
		// A thing that touches the wall it stands at isn't behind it.
		if (t <= 0 || t >= 0.999) return false;
		const along = (eye[0] + way[0] * t - x) * ax + (eye[2] + way[2] * t - z) * az;
		return Math.abs(along) <= long / 2 && eye[1] + way[1] * t < high;
	});
}
