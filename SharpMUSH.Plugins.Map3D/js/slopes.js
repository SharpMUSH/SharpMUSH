// Roads that climb from one place to the next, and the ground beside them.

import { HEX, clamp, placeCentre } from './geometry.js';

/** Into how many parts each side of a place with a slope is cut: a hexagon's sides are half as long. */
const partsOf = six => six ? 6 : 12;

/**
 * The slopes over each place, from the eight numbers for each that the server lists (`MapCliffsDto.Slopes`). Besides the places it climbs in, one
 * that goes across the corners of a square map is over the places beside those corners, and one on a hex map over the two beside the side it crosses.
 */
export function slopesOver(kind, numbers) {
	const over = new Map(), hex = kind === 'hex' || kind === 'pointy-hex', unit = hex ? HEX : 1;
	for (let i = 0; i < (numbers?.length ?? 0); i += 8) {
		const [fromX, fromY, toX, toY, start, climb, half, broad] = numbers.slice(i, i + 8), [stepX, stepY] = [toX - fromX, toY - fromY];
		const [x, z] = placeCentre(kind, fromX, fromY), [ex, ez] = placeCentre(kind, toX, toY), length = Math.hypot(ex - x, ez - z);
		const corner = !hex && stepX !== 0 && stepY !== 0, slope = {
			from: [fromX, fromY], to: [toX, toY], start: start / 2, climb: climb / 2, x, z, dx: (ex - x) / length, dz: (ez - z) / length, length, unit,
			hex, half: half / 1000, reach: hex ? 0.43 : corner ? 0.45 : 0.5, left: (broad & 1) > 0, right: (broad & 2) > 0,
		};
		const [first, last] = [Math.min(0, Math.floor(slope.start + 0.5)), Math.max(1, Math.ceil(slope.start + slope.climb - 0.5))];
		const places = new Set();
		for (let at = first; at <= last; at++) {
			const [px, py] = [fromX + at * stepX, fromY + at * stepY];
			places.add(`${px},${py}`);
			if (corner) for (const side of [-1, 1]) places.add(`${px + side * stepX},${py}`).add(`${px},${py + side * stepY}`);
		}
		if (hex) places.add(`${fromX - stepY},${fromY + stepX + stepY}`).add(`${fromX + stepX + stepY},${fromY - stepX}`);
		for (const key of places) {
			if (!over.has(key)) over.set(key, []);
			over.get(key).push(slope);
		}
	}
	return over;
}

/** The widest half of a road that slopes as one, as a share of its reach. */
const widestHalf = 0.75;

/**
 * What a slope does to the ground at a point: how far the ground follows its road, from 1 on it to 0 where it is level, and how much of the climb
 * the road has behind it there. The same rule as `TileSlope.At`.
 * @param along How far the point is from the middle of its first place, as a share of the way to that of the second.
 * @param across How many places it is to the right of the road's middle.
 * @param first Whether the point is on the ground of the first place, and `second` of the second.
 */
function slopeOver(slope, along, across, first, second) {
	if (along < Math.min(0, slope.start) - 0.0001 || along > Math.max(1, slope.start + slope.climb) + 0.0001) return [0, 0];
	const done = clamp((along - slope.start) / slope.climb, 0, 1), away = Math.abs(across);
	if (across < 0 ? slope.left : slope.right) {
		if (!slope.hex) return [away < 0.5001 ? 1 : 0, done];
		// An even slope between three middles: each place takes its share of the height of each of the others from the slope to that one.
		const third = away / HEX, far = along - third / 2, near = 1 - far - third;
		return Math.min(near, far) < -0.0001 || !first && !second ? [0, 0] : [1, first ? far : 1 - near];
	}
	// Before the two places it stays inside those it goes through: a hexagon is narrowest at its sides.
	const reach = slope.hex && (along < 0 || along > 1) ? Math.min(slope.reach, (1 - Math.abs(along - Math.round(along))) / Math.sqrt(3)) : slope.reach;
	const level = clamp((reach - away) / (reach - Math.min(slope.half, reach * widestHalf)), 0, 1);
	return [level * level * (3 - 2 * level), done];
}

/**
 * How high the ground of a place is at a point of it.
 * @param slopes Those over the place, as `slopesOver` has them.
 * @param {number[]} place Its x and y.
 * @param {(x: number, y: number, to?: number[]) => number} liftOf How high any place is, or the road that goes from it to the place `to`.
 */
export function groundAt(slopes, place, liftOf, x, z) {
	const lift = liftOf(place[0], place[1]), is = other => other[0] === place[0] && other[1] === place[1];
	let up = lift;
	for (const slope of slopes) {
		const [ox, oz] = [x - slope.x, z - slope.z], along = (ox * slope.dx + oz * slope.dz) / slope.length;
		const [much, risen] = slopeOver(slope, along, (oz * slope.dx - ox * slope.dz) / slope.unit, is(slope.from), is(slope.to));
		if (much === 0) continue;
		const [low, high] = [liftOf(slope.from[0], slope.from[1], slope.to), liftOf(slope.to[0], slope.to[1], slope.from)];
		up += much * (low + (high - low) * risen - lift);
	}
	return up;
}

/** The corners of the triangles that cover a place, by its outline round its middle: each a point of the ground, x and z. */
export function* pieces(corners, cx, cz) {
	const at = (a, b, i, j, n) => [cx + a[0] * i / n + b[0] * j / n, cz + a[1] * i / n + b[1] * j / n];
	const n = partsOf(corners.length === 6);
	for (let k = 0; k < corners.length; k++) {
		// The triangle from the middle to one side, cut into small ones.
		const [a, b] = [corners[k], corners[(k + 1) % corners.length]];
		for (let i = 0; i < n; i++) {
			for (let j = 0; i + j < n; j++) {
				yield at(a, b, i, j, n);
				yield at(a, b, i, j + 1, n);
				yield at(a, b, i + 1, j, n);
				if (i + j + 1 >= n) continue;
				yield at(a, b, i + 1, j, n);
				yield at(a, b, i, j + 1, n);
				yield at(a, b, i + 1, j + 1, n);
			}
		}
	}
}

/** The points that cut a side of a place into the same parts, by its middle, the way along it and its length. */
export function sideParts([x, z], [dx, dz], length, six) {
	const parts = partsOf(six);
	return Array.from({ length: parts + 1 }, (_, i) => (i / parts - 0.5) * length).map(out => [x + dx * out, z + dz * out]);
}
