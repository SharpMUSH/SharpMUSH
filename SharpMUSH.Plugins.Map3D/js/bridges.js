// Roads on high bridges: the road of each place, the edge below it, and the pier it stands on.

import { HEX, chunks, placeCentre } from './geometry.js';

/** How thick a bridge is, and how far a pier goes along the road, to each side of its middle, in tiles. As on the flat map. */
const EDGE = 0.12, PIER = 0.11;

/** How wide a pier is, as a share of the road. */
const PIER_WIDE = 0.85;

/** Into how many pieces the round edge outside a bend is cut. */
const BEND = 4;

/** The steps to the places beside one, in the order the server has them. */
const SIDES = { square: [[1, 0], [0, 1], [-1, 0], [0, -1]], hex: [[1, 0], [0, 1], [-1, 1], [-1, 0], [0, -1], [1, -1]] };

/** The bridges of a level by their places, from the nine numbers for each that the server lists (`MapCliffsDto.Bridges`). */
export function bridgesOver(kind, numbers) {
	const over = new Map(), six = kind === 'hex' || kind === 'pointy-hex', steps = SIDES[six ? 'hex' : 'square'];
	for (const [x, y, under, leads, lanes, half, deck, edge, pier] of chunks(numbers ?? [], 9)) {
		const [cx, cz] = placeCentre(kind, x, y);
		const ways = steps.flatMap(([dx, dy], side) => {
			const [ex, ez] = placeCentre(kind, x + dx, y + dy), far = Math.hypot(ex - cx, ez - cz);
			return leads >> side & 1 ? [{ side, step: [dx, dy], angle: Math.atan2(ez - cz, ex - cx), far: far / 2 }] : [];
		});
		over.set(`${x},${y}`, { x: cx, z: cz, under, ways, lanes: steps.map((_, side) => (lanes >> side & 1) > 0), half: half / 1000 * (six ? HEX : 1), unit: six ? HEX : 1, deck, edge, pier });
	}
	return over;
}

/** Whether the road on a bridge goes from it to a place beside it, by the two places. A road that does not goes through under it. */
export function leadsTo(bridge, [x, y], [toX, toY]) { return bridge.ways.some(({ step: [dx, dy] }) => x + dx === toX && y + dy === toY); }

/** How thick a bridge is, in cells. */
export const thickness = bridge => EDGE * bridge.unit;

/** The sides of the road on a bridge, each by its middle, its length and the angle it faces. */
export function edgesOf({ x, z, ways, lanes, half }) {
	const edges = [], turn = 2 * Math.PI;
	for (let i = 0; i < ways.length; i++) {
		// Between each way the road goes and the next: straight along both to where they meet, round the outside of a bend.
		const [way, next] = [ways[i], ways[(i + 1) % ways.length]];
		if (lanes.some((lane, side) => lane && between(way.side, side, next.side, lanes.length))) continue;
		// The sides are numbered against the clock, and angles on the ground are with it.
		const apart = ((way.angle - next.angle) % turn + turn) % turn || turn, from = Math.abs(apart - Math.PI) < 0.001 || apart > Math.PI ? 0 : half / Math.tan(apart / 2);
		for (const [{ angle, far }, out] of [[way, -1], [next, 1]]) {
			const facing = angle + out * Math.PI / 2, along = (from + far) / 2;
			edges.push([x + Math.cos(angle) * along + Math.cos(facing) * half, z + Math.sin(angle) * along + Math.sin(facing) * half, far - from, facing]);
		}
		const round = apart - Math.PI;
		if (round < 0.001) continue;
		for (let k = 0; k < BEND; k++) {
			const facing = way.angle - Math.PI / 2 - round * (k + 0.5) / BEND, reach = half * Math.cos(round / BEND / 2);
			edges.push([x + Math.cos(facing) * reach, z + Math.sin(facing) * reach, 2 * half * Math.sin(round / BEND / 2), facing]);
		}
	}
	return edges;
}

function between(from, side, to, sides) {
	const [far, end] = [(side - from + sides) % sides, (to - from + sides) % sides || sides];
	return far > 0 && far < end;
}

/** The four sides of the pier in the middle of a place, as `edgesOf` has them. */
export function pierOf({ x, z, ways: [{ angle }], half, unit }) {
	const [along, across] = [PIER * unit, half * PIER_WIDE];
	return [[0, along, across], [Math.PI / 2, across, along], [Math.PI, along, across], [-Math.PI / 2, across, along]]
		.map(([turn, out, wide]) => [x + Math.cos(angle + turn) * out, z + Math.sin(angle + turn) * out, 2 * wide, angle + turn]);
}
