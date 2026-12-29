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

/** How high ground is for each step of a terrain's height, and the most the highest ground is over the lowest on one level. */
const RISE = 0.35, HIGHEST = 3;

/** How much of the space up to the next level raised ground may take, and how far the levels are spread from which that space counts. */
const HEADROOM = 0.6, OPEN = 0.2;

/** How high over the lowest the highest ground of one of so many levels may be drawn, so that it stays under the level above. */
export const headroom = (levels, spread, gap) => levels < 2 ? HIGHEST : Math.min(HIGHEST, HEADROOM * (STEP + (spread < OPEN ? 0 : OPEN * gap)));

/**
 * How ground of these heights is drawn when it may be no higher than `room`: the lowest height, how far up each step from it goes, and how far
 * over it each height is, the highest first. Level ground has no steps.
 */
export function relief(heights, room) {
	const all = [...new Set(heights)].sort((a, b) => b - a), lowest = all.at(-1) ?? 0, range = all.length > 1 ? all[0] - lowest : 0;
	const rise = range ? Math.min(RISE, room / range) : 0;
	return { lowest, rise, lifts: range ? all.map(height => (height - lowest) * rise) : [0] };
}

/** How much of a level above the chosen one shows: a ghost while the levels are closed, all of it once spread. */
export const ghost = spread => mix(0.14, 1, smooth(0.12, 0.45, spread));

/** The colour past the edge of a slanted map, each part from 0 to 1: the set's own, a number, or the sky in this light. */
export const past = (beyond, light) => beyond === null ? light.haze : [16, 8, 0].map(shift => (beyond >> shift & 255) / 255);

/** How much of a level that is not the chosen one shows at a transparency from 0 to 1: at the most, a trace of it is left. */
export const seen = clear => mix(1, 0.08, clear);

/** The pieces of a part of a square map, its left, top, width and depth, that are each in one place. The places are `tall` further north than the part. */
export function byPlace([x, z, w, d], tall) {
	const cuts = (from, long) => {
		const all = [from];
		for (let side = Math.floor(from) + 1; side < from + long; side++) all.push(side);
		return all.map((start, i) => [start, (all[i + 1] ?? from + long) - start]);
	};
	return cuts(z - tall, d).flatMap(([top, deep]) => cuts(x, w).map(([left, wide]) => [left, top + tall, wide, deep]));
}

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

/**
 * What a view sees, for the matrix `m` that takes cells to the canvas: whether any of an upright box is in it, from the middle of its floor, how far
 * it reaches to each side of that, and its height. One that is only just out of view may count as in it.
 */
export function seeing(m) {
	const sides = [0, 1].flatMap(row => [-1, 1].map(way => [0, 4, 8, 12].map(at => m[at + 3] + way * m[at + row])));
	return (x, y, z, wide, deep = wide, up = 0) => {
		for (const [east, high, south, from] of sides)
			if (east * x + high * y + south * z + from + Math.abs(east) * wide + Math.abs(south) * deep + Math.max(0, high) * up < 0) return false;
		return true;
	};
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

/** The sides of a solid building: the way its pictures go to the right and up on each, and how light it is. */
export const SIDES = {
	roof: { right: [1, 0, 0], up: [0, 0, -1], shade: 1 },
	south: { right: [1, 0, 0], up: [0, 1, 0], shade: 1 },
	north: { right: [-1, 0, 0], up: [0, 1, 0], shade: 0.74 },
	east: { right: [0, 0, -1], up: [0, 1, 0], shade: 0.8 },
	west: { right: [0, 0, 1], up: [0, 1, 0], shade: 0.9 },
};

/** How far a roof goes up for each pixel towards its ridge, and how many pixels it reaches past the walls in front and behind for each pixel of them. */
const PITCH = 0.5, OVER = 0.07;

/** How much of a wall from its top is repeated under the end of a roof: below that it has the stones it stands on. */
const REPEATED = 0.75;

/**
 * The solid buildings among what stands on a level. Two halves of a roof slope up from the walls to a ridge, or it is level. A chimney stands on its middle, and the
 * walls that the pictures do not show are like the plain part of the front wall, up to the roof at both ends. All in pixels.
 * @param {object[]} cuts The pictures; one that is a building, or a piece of one, has a `roof`.
 * @param {number[]} things Five numbers for each thing: its picture, its variant, the point it stands on, and its light.
 * @param {number[]} roofs Five numbers for each roof that is put together from pieces: its left, top, right and bottom, and how far south its ridge is.
 * @returns {{ parts: object[], chimneys: object[] }} The parts, each with its side, the point its bottom middle is at (`x`, `up`, `z`), its size (`w`,
 * `h`), how much higher the far side of a slope is (`tilt`), how high its left and right edges are for one that a roof cuts off (`cut`), its
 * part of the sheet, how many frames it is ahead (`phase`), and how much of the lamps' colours it has at its corners, 0 to 4: at the bottom on the left and right, then
 * at the top (`lamps`). And the chimneys: where the picture each is in stands and how wide that is (`x`, `z`, `wide`), and the middle of its top (`at`).
 */
export function solid(cuts, things, roofs) {
	const parts = [], chimneys = [], at = new Map(), key = (x, z) => `${x},${z}`;
	const blocks = Array.from({ length: roofs.length / 5 }, (_, i) => roofs.slice(5 * i, 5 * i + 5)).map(([left, top, right, bottom, ridge]) => ({ left, top, right, bottom, ridge }));
	for (let i = 0; i < things.length; i += 5) {
		const [number, variant, x, foot, light] = things.slice(i, i + 5), cut = cuts[number];
		if (!cut.roof) continue;
		const { deep, whole } = cut.roof, middle = foot - deep / 2;
		if (whole) {
			build({ thing: i / 5, cut, variant, x, z: foot, foot, light, roof: { top: foot - deep, bottom: foot, ridge: middle } }, () => null);
			continue;
		}

		const roof = blocks.find(({ left, top, right, bottom }) => x > left && x < right && middle > top && middle < bottom);
		// A picture stands a little inside its place. A wall is on the edge.
		if (roof) at.set(key(x, foot), { thing: i / 5, cut, variant, x, z: roof.bottom - deep * Math.floor((roof.bottom - foot) / deep), foot, light, roof });
	}
	for (const piece of at.values()) build(piece, (across, back) => at.get(key(piece.x + across * piece.cut.width, piece.foot - back * piece.cut.roof.deep)));
	return { parts, chimneys };

	/** Adds a building, or a piece of one. `beside` gives the piece so many to the east and to the north of it. */
	function build(piece, beside) {
		const { cut, variant, x, z, foot: stands, light, roof } = piece, { width } = cut, { eaves, deep, inset, chimney, whole, flat } = cut.roof;
		const back = z - deep, behind = beside(0, 1), before = beside(0, -1), pitch = flat ? 0 : PITCH, over = flat ? 0 : OVER * eaves;
		const add = (side, part, from) => parts.push({ side, thing: piece.thing, phase: light & 3, lamps: corners(side, part), tilt: 0, cut: null, frames: cut.frames, each: cut.height, ...part, ...from });
		const high = far => eaves + pitch * (roof.bottom - roof.top) / 2 * (far <= roof.ridge ? (far - roof.top) / (roof.ridge - roof.top) : (roof.bottom - far) / (roof.bottom - roof.ridge));
		// The ridge divides the piece it is over. What is under a chimney is the ridge beside it, not one with the end of the roof on it.
		const halves = roof.ridge > back && roof.ridge < z ? [[back, roof.ridge], [roof.ridge, z]] : [[back, z]];
		const near = chimney && [-1, 1].map(way => beside(way, 0)).filter(one => one && !one.cut.roof.chimney && one.roof === roof);
		const tiled = near?.find(one => one.x > roof.left + width && one.x < roof.right - width) ?? near?.[0] ?? piece;
		const covering = tiled.cut.left + tiled.variant * width, highest = tiled.cut.top + tiled.cut.height - eaves - deep;
		// A building of one picture has its chimney painted over the roof, which there is as it is to the west of it.
		const [hidden, , broad] = /** @type {number[]} */ (tiled === piece && chimney?.[variant].slice(-4) || []);
		const strips = broad ? [[0, hidden, 0], [hidden, broad, Math.max(0, hidden - broad)], [hidden + broad, width - hidden - broad, hidden + broad]] : [[0, width, 0]];
		for (const [far, close] of halves) {
			const [first, last] = [far - (far === roof.top && !behind ? over : 0), close + (close === roof.bottom && !before ? over : 0)];
			for (const [left, wide, from] of strips)
				add('roof', { x: x - width / 2 + left + wide / 2, up: high(last), z: last, w: wide, h: last - first, tilt: high(first) - high(last) }, { left: covering + from, width: wide, top: highest + far - back, height: close - far, frames: tiled.cut.frames, each: tiled.cut.height });
		}
		if (chimney?.[variant].length > 0) stack(chimney[variant]);
		if (!before) add('south', { x, up: 0, z, w: width, h: eaves }, { left: cut.left + variant * width, width, top: cut.top + cut.height - eaves, height: eaves });

		// The other walls repeat one part of the front wall, from their corner on.
		// On a piece that part is another picture's, and stands still.
		const still = whole ? {} : { frames: 1 };
		const plain = cut.roof.side.length > 3 ? cut.roof.side.slice(3 * variant, 3 * variant + 3) : cut.roof.side, [left, top, wide] = plain;
		const [west, east] = [-1, 1].map(way => ({ way, next: beside(way, 0) })).map(({ way, next }) => ({ way, next, in: next ? 0 : inset }));
		if (!behind) for (const [from, to] of lengths(x - width / 2 + west.in, x + width / 2 - east.in))
			add('north', { x: (from + to) / 2, up: 0, z: back, w: to - from, h: eaves }, { left, width: to - from, top, height: eaves, ...still });
		for (const { way, next, in: inside } of [west, east]) {
			if (next?.roof === roof) continue;
			const side = way < 0 ? 'west' : 'east', edge = x + way * (width / 2 - inside), row = REPEATED * eaves;
			for (const [from, to] of lengths(back, z)) {
				if (!next) add(side, { x: edge, up: 0, z: (from + to) / 2, w: to - from, h: eaves }, { left, width: to - from, top, height: eaves, ...still });
				for (const [first, last] of from < roof.ridge && to > roof.ridge ? [[from, roof.ridge], [roof.ridge, to]] : [[from, to]])
					for (let up = eaves; up < Math.max(high(first), high(last)); up += row) {
						const ends = [high(first) - up, high(last) - up];
						add(side, { x: edge, up, z: (first + last) / 2, w: last - first, h: row, cut: way < 0 ? ends : ends.reverse() },
							{ left: left + (way < 0 ? first - from : to - last), width: last - first, top, height: row, ...still });
					}
			}
		}

		function corners(side, { x: middle, z: near, w, h }) {
			const { right, up } = SIDES[side];
			return [0, h].flatMap(far => [-w / 2, w / 2].map(across => lampsAt(middle + right[0] * across, near + right[2] * across + up[2] * far)));
		}

		// The lamp light at a point over the piece. Where pieces meet it is the mean of theirs, so that it fades from one to the next.
		function lampsAt(east, south) {
			const across = clamp((east - x) / width + 0.5, 0, 1), down = clamp((south - back) / deep, 0, 1);
			return mix(mix(shared(-1, 1), shared(1, 1), across), mix(shared(-1, -1), shared(1, -1), across), down);
		}

		function shared(way, north) {
			const around = [piece, beside(way, 0), beside(0, north), beside(way, north)].filter(Boolean);
			return around.reduce((sum, one) => sum + (one.light >> 2), 0) / around.length;
		}

		function lengths(from, to) {
			const all = [];
			for (let start = from; start < to; start += wide) all.push([start, Math.min(to, start + wide)]);
			return all;
		}

		// A chimney is as deep as it is wide, and goes so far into the roof that no part of its foot is over it.
		function stack(boxes) {
			const [, lowest, broad, last] = boxes.slice(-4), foot = high(roof.ridge) - pitch * broad / 2;
			for (let i = 0; i < boxes.length; i += 4) {
				const [from, down, across, tall] = boxes.slice(i, i + 4), middle = x - width / 2 + from + across / 2, up = foot + lowest + last - down - tall;
				const part = { left: cut.left + variant * width + from, width: across, top: cut.top + down, height: tall };
				for (const [side, dx, dz] of /** @type {[string, number, number][]} */ ([['south', 0, 1], ['north', 0, -1], ['east', 1, 0], ['west', -1, 0]]))
					add(side, { x: middle + dx * across / 2, up, z: roof.ridge + dz * across / 2, w: across, h: tall }, part);
				if (i > 0) continue;
				add('roof', { x: middle, up: up + tall, z: roof.ridge + across / 2, w: across, h: across }, part);
				chimneys.push({ x, z: stands, wide: width, at: [middle, roof.ridge, up + tall] });
			}
		}
	}
}

/** A list cut into lists of `many` things each. */
export const chunks = (list, many) => Array.from({ length: Math.ceil(list.length / many) }, (_, i) => list.slice(i * many, (i + 1) * many));
