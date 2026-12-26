// Where places, rooms and levels stand, in cells: a square cell is 1 by 1, x to the east, z to the south, y up.

export const HEX = Math.sqrt(3) / 2;

/** How far a level's top is above the next one's when the levels are closed up. */
export const STEP = 0.5;

export const clamp = (value, low, high) => Math.min(high, Math.max(low, value));
export const mix = (a, b, t) => a + (b - a) * t;
export const smooth = (low, high, value) => {
	const t = clamp((value - low) / (high - low), 0, 1);
	return t * t * (3 - 2 * t);
};

/** The middle of the place at (x, y) of a map whose places are `kind`, as the flat map puts it. */
export function placeCentre(kind, x, y) {
	switch (kind) {
		case 'hex': return [0.75 * x, -(y + x / 2) * HEX];
		case 'pointy-hex': return [(x + y / 2) * HEX, -0.75 * y];
		default: return [x + 0.5, -(y + 0.5)];
	}
}

/** The place under a point of a level, the inverse of `placeCentre`. */
export function placeAt(kind, wx, wz) {
	if (kind !== 'hex' && kind !== 'pointy-hex') return [Math.floor(wx), Math.floor(-wz)];
	const [q, r] = kind === 'hex'
		? [wx / 0.75, -wz / HEX - wx / 1.5]
		: [wx / HEX + wz / 1.5, -wz / 0.75];
	// To the nearest hexagon by its cube coordinates, whose three always sum to 0.
	let [rq, rr, rs] = [Math.round(q), Math.round(r), Math.round(-q - r)];
	const [dq, dr, ds] = [Math.abs(rq - q), Math.abs(rr - r), Math.abs(rs + q + r)];
	if (dq > dr && dq > ds) rq = -rr - rs;
	else if (dr > ds) rr = -rq - rs;
	return [rq + 0, rr + 0];
}

/** The way out of a place across `side`, as an angle: 0 is east, a quarter turn is south; null for up and down. */
export function sideAngle(kind, side) {
	const turns = kind === 'hex' ? { n: -90, ne: -30, se: 30, s: 90, sw: 150, nw: -150 }
		: kind === 'pointy-hex' ? { e: 0, se: 60, sw: 120, w: 180, nw: -120, ne: -60 }
			: { e: 0, s: 90, w: 180, n: -90 };
	return side in turns ? turns[side] * Math.PI / 180 : null;
}

/**
 * How far apart the levels are when spread as far as they go: enough to see each one's ground, less for each the more
 * there are, and never so little that a thin map does not open.
 */
export function fullGap(levels, width) {
	if (levels < 2) return 0;
	return clamp(2 * width / (levels - 1), 1.5, Math.max(1.5, 0.7 * width));
}

/** The height of the top of the level `index` places from the lowest, for a spread from 0 to 1. */
export const levelHeight = (index, spread, gap) => index * (STEP + spread * gap);

/** How much of a level above the chosen one shows: a ghost while the levels are closed, all of it once spread. */
export const ghost = spread => mix(0.14, 1, smooth(0.12, 0.45, spread));

/** The colour past the edge of a slanted map, each part from 0 to 1: the set's own, a number, or the sky in this light. */
export const past = (beyond, light) => beyond === null ? light.haze : [16, 8, 0].map(shift => (beyond >> shift & 255) / 255);

/** How much of a level that is not the chosen one shows at a transparency from 0 to 1: at the most, a trace of it is left. */
export const seen = clear => mix(1, 0.08, clear);

/**
 * The nearest thing a ray meets: `tops` are the planes to try, each `{ y, hit(x, z) }` with `hit` giving what stands
 * there or null.
 */
export function nearest(eye, direction, tops) {
	let best = null;
	for (const top of tops) {
		const t = (top.y - eye[1]) / direction[1];
		if (!(t > 0) || (best && t >= best.t)) continue;
		const found = top.hit(eye[0] + direction[0] * t, eye[2] + direction[2] * t);
		if (found) best = { t, found };
	}
	return best?.found ?? null;
}

/** Whether anything on the planes `tops`, as `nearest` takes them, stands between the eye and a point. */
export function covered(eye, point, tops) {
	const way = point.map((part, i) => part - eye[i]);
	return tops.some(({ y, hit }) => {
		const t = (y - eye[1]) / way[1];
		return t > 0 && t < 1 && Boolean(hit(eye[0] + way[0] * t, eye[2] + way[2] * t));
	});
}

/** Which labels to show: in order, each that overlaps none already shown. */
export function uncovered(boxes) {
	const kept = [];
	return boxes.map(box => {
		const clear = kept.every(k => box.x >= k.x + k.w || box.x + box.w <= k.x || box.y >= k.y + k.h || box.y + box.h <= k.y);
		if (clear) kept.push(box);
		return clear;
	});
}

/**
 * How far along the way from the middle of a room to one side of its middle the room ends: `half` is half its size each
 * way, `way` where the way goes, `round` the radius of its corners, `six` which hexagon it is, as in `View.six`, or 0 for
 * a box. More than 1 when it ends inside.
 */
export function leaves(half, way, round = 0, six = 0) {
	const [x, up, z] = way.map(Math.abs), [w, tall, d] = half;
	const till = (size, part) => part === 0 ? Infinity : size / part;
	if (six) {
		const angle = six === 1 ? Math.PI / 6 : 0;
		const reach = Math.max(...[0, 1, 2].map(i => Math.abs(way[0] * Math.cos(angle + i * Math.PI / 3) + way[2] * Math.sin(angle + i * Math.PI / 3))));
		return Math.min(till(tall, up), till(w * Math.sqrt(3) / 2, reach));
	}
	let out = Math.min(till(w, x), till(d, z));
	const [cx, cz] = [w - round, d - round];
	if (round > 0 && x * out > cx && z * out > cz) {
		// Out by a corner: where the way crosses its circle.
		const length = Math.hypot(x, z), along = (x * cx + z * cz) / length, aside = (x * cz - z * cx) / length;
		out = (along + Math.sqrt(Math.max(0, round * round - aside * aside))) / length;
	}
	return Math.min(out, till(tall, up));
}

export const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];

/**
 * Where the camera stands to have all of `points` between the sides of its view, when it looks the way `ahead` and starts
 * from `middle`: what it looks at, and how far that is.
 * @param {number[][]} points
 * @param {number[]} middle
 * @param {{ right: number[], up: number[], ahead: number[] }} axes
 * @param {number[]} slopes How fast the view widens upwards and sideways.
 * @param {number[]} sides West, east, south and north, from -1 to 1 across the view.
 */
export function framed(points, middle, { right, up, ahead }, [tall, wide], [west, east, south, north]) {
	const apart = points.map(point => point.map((part, i) => part - middle[i]));
	let target = middle, far = 2 * Math.max(1, ...apart.map(d => Math.sqrt(dot(d, d))));
	// Perspective makes the near side larger, so the middle and the distance are found by coming closer to them.
	for (let turn = 0; turn < 12; turn++) {
		const across = [], upward = [];
		for (const point of points) {
			const d = point.map((part, i) => part - target[i]), deep = Math.max(0.1 * far, dot(d, ahead) + far);
			across.push(dot(d, right) / (deep * wide));
			upward.push(dot(d, up) / (deep * tall));
		}
		const [l, r, s, n] = [Math.min(...across), Math.max(...across), Math.min(...upward), Math.max(...upward)];
		far = Math.max(3, far * Math.max((r - l) / (east - west), (n - s) / (north - south)));
		const [aside, above] = [((l + r) - (west + east)) / 2 * far * wide, ((s + n) - (south + north)) / 2 * far * tall];
		target = target.map((part, i) => part + right[i] * aside + up[i] * above);
	}
	return { target, far };
}

/** The sides of a solid building, each with the way its pictures go to the right and up. */
export const SIDES = {
	roof: { right: [1, 0, 0], up: [0, 0, -1] },
	south: { right: [1, 0, 0], up: [0, 1, 0] },
	north: { right: [-1, 0, 0], up: [0, 1, 0] },
	east: { right: [0, 0, -1], up: [0, 1, 0] },
	west: { right: [0, 0, 1], up: [0, 1, 0] },
};

/**
 * The solid buildings among what stands on a level, for a view that turns: the roof lies flat over the walls, a chimney stands on it, and the sides that the pictures do not show
 * have the plain part of the front wall. All in pixels.
 * @param {object[]} cuts The pictures; one that is part of a building has `eaves`, how high above the ground its roof begins.
 * @param {number[]} things Five numbers for each thing: its picture, its variant, the point it stands on, and its light.
 * @returns {object[]} Parts, each with its side, the point its bottom middle is at (`x`, `up`, `z`), its light, and its part of the sheet.
 */
export function solid(cuts, things) {
	const parts = [], at = new Map(), key = (x, z) => `${x},${z}`;
	for (let i = 0; i < things.length; i += 5) {
		const [number, variant, x, z, light] = things.slice(i, i + 5), cut = cuts[number];
		if (cut.eaves == null) continue;
		at.set(key(x, z), { cut, variant, x, z, light });
	}
	// The front wall of a column is its southernmost piece, and a wall with three variants or more is plain between its two ends.
	const front = piece => {
		let south = piece;
		for (let next = piece; next; next = at.get(key(next.x, next.z + next.cut.width))) south = next;
		return south;
	};
	const plain = piece => {
		const wall = front(piece);
		for (const way of [-1, 1]) for (let one = wall; one; one = at.get(key(one.x + way * one.cut.width, one.z))) if ((one.cut.slices?.length ?? 0) > 2) return one.cut;
		return wall.cut;
	};
	for (const piece of at.values()) {
		const { cut, variant, x, z, light } = piece, { eaves, width, height } = cut, left = cut.left + variant * width;
		const add = (side, px, up, pz, from, top, tall) => parts.push({ side, x: px, up, z: pz, light, left: from, top, width, height: tall, frames: cut.frames, each: height });
		// What stands up from a roof, a chimney, has the rows of its picture above one tile. The roof under it is that of the piece beside it.
		const rise = height - eaves - width, beside = rise > 0 && [-1, 1].map(way => at.get(key(x + way * width, z))).find(one => one && one.cut.height === eaves + width);
		if (beside) {
			add('roof', x, eaves, z, beside.cut.left + beside.variant * width, beside.cut.top, width);
			for (const side of ['south', 'north', 'east', 'west']) add(side, x, eaves, z - width / 2, left, cut.top, rise);
		} else add('roof', x, eaves, z, left, cut.top + Math.max(0, rise), height - eaves - Math.max(0, rise));
		if (!at.has(key(x, z + width))) add('south', x, 0, z, left, cut.top + height - eaves, eaves);
		const sides = [['north', x, z - width, x, z - width], ['west', x - width / 2, z - width / 2, x - width, z], ['east', x + width / 2, z - width / 2, x + width, z]].filter(([, , , bx, bz]) => !at.has(key(bx, bz)));
		const wall = sides.length > 0 && plain(piece);
		for (const [side, px, pz] of sides) add(side, px, 0, pz, wall.left + Math.min(2, (wall.slices?.length ?? 1) - 1) * width, wall.top + wall.height - eaves, eaves);
	}
	return parts;
}
