// The solid shape of a picture that has a depth, put together from the flat surfaces that the picture shows.

/** How light the ends, the back and the far slopes of a solid thing are: its front and what it shows from above are as they are in the picture. */
const EAST = 0.94, WEST = 1, NORTH = 0.9, FAR = 0.95, UNDER = 0.6;

/** How high over the ground the lowest part of a thing may be and still stand on it, in pixels. */
const GROUND = 2;

/** How many columns to each side say how high a roof is beside a chimney. */
const BESIDE = 9;

/** How many pixels lower than the roof beside it a column may end and still be a part of that roof. */
const UNEVEN = 3;

/** How many pixels over what is under it something may begin and still be a part of it. */
const AIR = 32;

/** The most pixels across of a step that is coloured like the wall or roof it is in. */
const NARROW = 3;

/** The most pixels from one column to the next at the back of a wall that runs aslant. */
const ASLANT = 5;

/** How wide the dark outline at the edge of a picture usually is. */
const OUTLINE = 2;

/** The least a surface goes up and back when it is a roof, in pixels. */
const RISE = 4;

/** @typedef {{ from: number, to: number, near: number, far: number }} Surface The rows of a surface, from the bottom, and how far back it is at those. */

/**
 * The corners of the triangles of a solid thing, eleven numbers for each, in pixels: where it is to the east, up and to the north of the middle of its
 * foot; the part of the sheet its picture is in, as left, top, width and height; where on the sheet it is; how light it is; and nothing.
 * @param {{ surfaces: number[], ends: number[], side: number[], rear: number[], tall: number }} solid What MapSolidCutDto holds.
 * @param {{ left: number, top: number, width: number, height: number }} picture Its picture on the sheet.
 * @param {boolean} joins Whether it is a piece of a wall that goes on beside it. The picture then does not show the end of a wall that comes to the front.
 */
export function block({ surfaces, ends: backs, side, rear, tall }, picture, joins = false) {
	const out = [], shapes = shaped(surfaces, backs, picture.width, joins), front = [picture.left, picture.top, picture.width, picture.height];
	const ends = [side[0], side[1], side[2], tall], back = [rear[0], rear[1], rear[2], tall];
	const bottom = picture.top + picture.height, half = picture.width / 2;
	for (const one of shapes) faces(one);
	for (let i = 0; i <= shapes.length; i++) {
		const west = shapes[i - 1], east = shapes[i], touch = west && east && west.x + west.wide === east.x;
		if (touch) between(east.x, west, east);
		else {
			if (west) between(west.x + west.wide, west, null);
			if (east) between(east.x, null, east);
		}
	}
	return out;

	function quad(part, shade, corners) {
		const push = ([x, up, far, u, v]) => out.push(x - half, up, far, ...part, u, v, shade, 0);
		for (const i of [0, 1, 2, 0, 2, 3]) push(corners[i]);
	}

	/** What a slab shows to the south, up and to the north. */
	function faces({ x, wide, lines }) {
		const [west, east] = [x, x + wide];
		for (const { a, b, rows, is, across = 0 } of lines) {
			if (a.far === b.far && a.up === b.up) continue;
			if (is === 'rear') {
				const [u, v] = [back[0] + x, back[1] + tall];
				quad(back, NORTH, [[west, a.up, a.far, u, v - a.up], [east, a.up, a.far, u + wide, v - a.up], [east, b.up, b.far, u + wide, v - b.up], [west, b.up, b.far, u, v - b.up]]);
				continue;
			}
			const [u, low, high] = [front[0] + x + across, bottom - rows[0], bottom - rows[1]];
			const shade = is === 'under' ? UNDER : is === 'far' ? a.far === b.far ? NORTH : FAR : 1;
			quad(front, shade, [[west, a.up, a.far, u, low], [east, a.up, a.far, u + wide, low], [east, b.up, b.far, u + wide, high], [west, b.up, b.far, u, high]]);
		}
	}

	/** What can be seen where two shapes meet: the parts of the end of each that the other does not cover, cut into pieces with upright sides. */
	function between(x, west, east) {
		const ways = [west, east].flatMap(one => one ? [...one.corners.map(({ far }) => far), ...(one.turn === null ? [] : [one.turn])] : []);
		const stops = crossings(sorted(ways), west, east);
		for (let i = 1; i < stops.length; i++) {
			const [near, far] = [stops[i - 1], stops[i]];
			let [inWest, inEast] = [false, false], under = null;
			const edges = [...crossed(west, near, far).map(edge => ({ ...edge, west: true })), ...crossed(east, near, far).map(edge => ({ ...edge, west: false }))].sort((a, b) => a.up - b.up);
			for (const edge of edges) {
				if (under && inWest !== inEast && edge.up - under.up > 0.01) end(x, inWest ? west : east, inWest, [near, far], under, edge, [west, east]);
				if (edge.west) inWest = !inWest;
				else inEast = !inEast;
				under = edge;
			}
		}
	}

	/** A piece of an end. A narrow one is a step in a wall or a roof that runs aslant, and is coloured like that. */
	function end(x, one, west, [near, far], low, high, both) {
		const corner = (place, up, at) => [x, up, place, ...at(place, up)], behind = one.turn !== null && far > one.turn, forward = place => behind ? 2 * one.turn - place : place;
		const edge = both.every(Boolean) ? 0 : Math.min(OUTLINE, one.wide - 1), column = west ? one.x + one.wide - 1 - edge : one.x + edge;
		// Where two columns end a few pixels apart at a straight back, that is a corner of the back and not a wall that runs aslant.
		const last = one.turn === null && near >= one.back - (joins ? ASLANT : NARROW), narrow = !last && (high.near - low.near <= NARROW && high.far - low.far <= NARROW || [0.2, 0.8].every(part => thin((near + far) / 2, low.up + (high.up - low.up) * part, both)));
		const at = narrow ? (place, up) => [front[0] + column + 0.5, bottom - up - forward(place)] : (place, up) => [ends[0] + Math.min(ends[2], forward(place)), ends[1] + tall - up];
		if (joins && last && both.every(Boolean) && far - near <= ASLANT) {
			const rear = (_place, up) => [back[0] + column + 0.5, back[1] + tall - up];
			quad(back, NORTH, [corner(near, low.near, rear), corner(far, low.far, rear), corner(far, high.far, rear), corner(near, high.near, rear)]);
			return;
		}
		quad(narrow ? front : ends, narrow ? behind ? FAR : 1 : west ? EAST : WEST, [corner(near, low.near, at), corner(far, low.far, at), corner(far, high.far, at), corner(near, high.near, at)]);
	}
}

/** The lines of a shape that go from one distance to another: how high each is at both and halfway. */
function crossed(one, near, far) {
	return (one?.corners ?? []).flatMap((a, j, all) => {
		const b = all[(j + 1) % all.length];
		if (a.far === b.far || Math.min(a.far, b.far) > near || Math.max(a.far, b.far) < far) return [];
		const up = place => a.up + (b.up - a.up) * (place - a.far) / (b.far - a.far);
		return [{ near: up(near), far: up(far), up: up((near + far) / 2) }];
	});
}

/** Distances without repeats, the nearest first. */
function sorted(places) {
	return [...new Set(places)].sort((a, b) => a - b);
}

/** The distances with those added at which a line of one shape crosses a line of the other. */
function crossings(stops, west, east) {
	return sorted(stops.flatMap((far, i) => {
		const near = stops[i - 1];
		if (i === 0) return [far];
		return [far, ...crossed(west, near, far).flatMap(a => crossed(east, near, far).flatMap(b => {
			const [first, last] = [a.near - b.near, a.far - b.far];
			return first * last < 0 ? [near + (far - near) * first / (first - last)] : [];
		}))];
	}));
}

/** Whether it is no more than a few pixels both ways along the ground from a point that only one of two shapes has to where they are alike. */
function thin(far, up, both) {
	const single = place => both.map(one => crossed(one, place, place).filter(edge => edge.up > up).length % 2 === 1).reduce((a, b) => a !== b);
	return !single(far + NARROW + 0.01) && !single(far - NARROW - 0.01);
}

/**
 * The columns of a solid thing, those beside each other with one shape together: where they start and how many there are, the `lines` around them as seen from their
 * end, each with the rows of the picture that are on it, the `corners` of those, how far back the ridge is from which the back is made like the front (`turn`), and how far
 * back the picture shows them (`back`).
 */
function shaped(surfaces, backs, width, joins) {
	const columns = Array.from({ length: width }, () => /** @type {Surface[]} */([])), made = [];
	for (let i = 0; i < surfaces.length; i += 6) {
		const [x, wide, from, to, near, far] = surfaces.slice(i, i + 6);
		for (let column = x; column < x + wide; column++) columns[column].push({ from, to, near, far });
	}
	for (const parts of columns) parts.sort((a, b) => a.from - b.from);
	for (let i = 0; i < backs.length; i += 4) {
		const [first, count, far, ridge] = backs.slice(i, i + 4);
		behind(columns.slice(first, first + count), far, ridge > 0, joins).forEach((lines, at) => {
			const outline = JSON.stringify(lines), before = made[made.length - 1];
			if (before?.outline === outline && before.x + before.wide === first + at) before.wide++;
			else made.push({ x: first + at, wide: 1, lines, turn: ridge > 0 ? far : null, back: far, outline, corners: [...lines.map(({ a }) => a), lines[lines.length - 1].b] });
		});
	}
	return made;
}

const middle = numbers => numbers.toSorted((a, b) => a - b)[numbers.length >> 1];

/**
 * The lines around each of the columns of one thing. A picture shows a roof up to its ridge and nothing of what is behind it, so that is made like the
 * front. A flat roof goes all the way back, so there is a straight wall.
 */
function behind(columns, far, ridge, joins) {
	const ends = columns.map(parts => parts[parts.length - 1]).map(last => last.to - last.far), fronts = columns.map(parts => front(parts, joins));
	return columns.map((_, x) => {
		// A chimney is higher than the roof beside it, and what is behind it is not.
		const line = after(fronts[x]), beside = middle(ends.slice(Math.max(0, x - BESIDE), x + BESIDE + 1)), low = line.all[0].a.up, lines = line.all.slice();
		const { up, far: end } = line.at();
		// A bush at the corner of a house is not as deep as the house.
		if (!joins && 2 * up < beside && 2 * end < far) {
			line.go(end, low, [0, 0], 'rear');
			return line.all;
		}
		// The end of a hipped roof and the lower floors of a tower stay under what is beside them.
		const top = !joins && beside - up > UNEVEN ? up : beside;
		const like = joins && !ridge ? besides(fronts, x, far) : null;
		if (like !== null) line.like(fronts[like], like - x);
		line.back(far, like !== null ? line.at().up : top);
		if (ridge) for (const { a, rows, is } of lines.toReversed()) line.go(Math.max(line.at().far, 2 * far - a.far), Math.min(top, a.up), [rows[1], rows[0]], is === 'front' ? 'far' : is);
		if (line.at().up > low) line.go(line.at().far, low, [0, 0], 'rear');
		return line.all;
	});
}

/** The nearest column that shows how a wall or a house goes on behind what hides that in this one, such as a chimney; null when there is none, or nothing is hidden. */
function besides(fronts, x, far) {
	const all = column => fronts[column]?.at(-1).b.far >= far - 1;
	if (all(x)) return null;
	for (let away = 1; away <= BESIDE; away++) for (const column of [x - away, x + away]) if (all(column)) return column;
	return null;
}

/** Goes on from the end of a column's front. */
function after(lines) {
	const all = lines.slice(), rows = all[all.length - 1].rows[1];
	let at = all[all.length - 1].b;
	const go = (far, up, shown, is) => {
		all.push({ a: at, b: { far, up }, rows: shown, is });
		at = { far, up };
	};
	return {
		all, go, at: () => at,
		/** Goes on from here as another column does, which is `across` columns to the right and has the pixels for it. */
		like(other, across) {
			for (const { a, b, rows: [low, high], is } of other) {
				if (b.far <= at.far) continue;
				const part = Math.max(0, (at.far - a.far) / (b.far - a.far)), up = a.up + (b.up - a.up) * part;
				// The back of a chimney is like its front.
				const face = all.findLast(one => one.is === 'front' && one.rows[1] - one.rows[0] > 2 && Math.abs(one.b.far - one.a.far) <= 1)?.rows;
				if (up < at.up && face) go(at.far, up, [face[1], face[0]], 'far');
				else if (up !== at.up) go(at.far, up, [0, 0], 'rear');
				all.push({ a: at, b, rows: [low + (high - low) * part, high], is, across });
				at = b;
			}
		},
		/** Down to a height, for a chimney is over the roof behind it, and on to a distance. The last row is left out, for it is usually a dark outline. */
		back(far, up) {
			if (at.up > up) go(at.far, up, [0, 0], 'rear');
			if (far > at.far) go(far, up, [Math.max(0, rows - 3), Math.max(1, rows - 2)], 'front');
		},
	};
}

/** The lines of what a column shows, from its foot to its top. */
function front(parts, joins) {
	const lines = [], first = parts[0], flat = 4 * (first.far - first.near) > first.to - first.from;
	// The top of a wall that comes to the front is on that wall. What is upright over the ground there is over a gate.
	const low = first.from - first.near <= GROUND || joins && flat ? 0 : first.from - first.near;
	let at = { far: first.near, up: low }, roof = null;
	const go = (far, up, rows, is) => {
		lines.push({ a: at, b: { far, up }, rows, is });
		at = { far, up };
	};
	for (const { from, to, near, far } of parts) {
		const up = from - near;
		// The eaves of a spire over a wider foot: there is air between them, which one outline around the column cannot show.
		if (!joins && near < at.far && up - at.up > AIR) continue;
		// What is behind an edge is hidden: it goes down there to the next thing the picture shows. The other side of a roof slopes down like the side in front.
		if (near > at.far + 1 && up < at.up) {
			if (joins && roof) go(near, up, roof, 'far');
			else go(at.far, up, [from, from], 'rear');
		}
		if (near !== at.far || up !== at.up) go(near, up, [from, from + 1], near < at.far ? 'under' : 'front');
		go(far, to - far, [from, to], 'front');
		// A row or two at the top of a roof are its ridge.
		if (to - from >= RISE) roof = rises({ from, to, near, far }) ? [to, from] : null;
	}
	return lines;
}

/** Whether a surface goes up as it goes back, as a roof does. */
const rises = ({ from, to, near, far }) => far - near >= RISE && to - from - (far - near) >= RISE;
