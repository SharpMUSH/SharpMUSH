// The 3D view of the World map: every level of the open map drawn as a slab, one above another, which the reader
// spreads apart or closes up. WebGL2 with no library: a level is one buffer of instanced prisms, and spreading the
// levels only changes where each buffer is drawn. Nothing runs between changes: a frame is drawn when something moved.
//
// Lengths are in cells: a square cell is 1 by 1, x to the east, z to the south, y up. A drawing unit of the flat map
// is 1/96 of a cell.

import { colourOf } from './colours.js';
import { HEX, SIDES, STEP, byPlace, clamp, chunks, covered, dot, framed, fullGap, ghost, headroom, leaves, levelHeight, mix, nearest, past, placeAt, placeCentre, relief, seeing, seen, sideAngle, smooth, solid, uncovered } from './geometry.js';
import { block } from './block.js';
import { TALL, boxesOf, corners as edgeCorners, edgeKey, edgeOf, hides, masonry } from './edges.js';
import { BEAM, BEAM_INK, BLOCK, CLIFF, DECAL, DECAL_INK, DECK, GLASS, GLOW, GROUND, MARK, MARK_INK, OUTLINE, PICTURE, PICTURE_INK, PLAIN, PRISM, PRISM_INK, RAISED, SHADOW, SPRITE, STANDING, STRIPED, UNDER, WALL_SIDE, WALL_TOP, cliffInk, groundInk, spriteInk } from './shaders.js';
import { BOX, instances, lid, outline, paintSome, prism, program, rounded, roundness, shape, surface, tube } from './shapes.js';
import { bridgesOver, edgesOf, leadsTo, pierOf, thickness } from './bridges.js';
import { groundAt, pieces, sideParts, slopesOver } from './slopes.js';

const UNIT = 96;

/** How thick a level is drawn once the levels are spread. */
const SLAB = 0.28;

/** How tall a room stands on its level, and a wall on its edge. */
const ROOM = 0.2;

/** The height of the cover over unexplored land: enough to hide the ground under it from any slant. */
const COVER = 0.03;
const WALL = 0.26;

/** How wide the stone is that marks a room on a drawn street. */
const STONE = 0.16;

/** The fewest pixels between two rows of rooms in a town for names to be shown between them. With less, the names would cover the buildings. */
const NAMED_ROW = 60;

/** How wide a place of a graph map is drawn: they stand apart, joined only by its ways. */
const GRAPH = 0.62;

/** How much of a way shows where something stands in front of it, and of the lit one. */
const BEHIND = 0.22, LIT_BEHIND = 0.45;

/** How the camera stands at the start, and in the slanted view: straight south of the map, looking down at it. */
const FRONT = { yaw: -0.62, pitch: 0.72 }, SLANT = { yaw: 0, pitch: 0.62 };

/** How many places high the slanted view starts, at the most. */
const SLANT_HIGH = 19;

/** The steepest a tree or a house leans back to face the camera: from straight above it still stands on its foot. */
const LEAN = 1.15;

/** How light the sides of a wall that face north, east, south and west are. */
const SHADES = [0.8, 0.86, 1, 0.72], SOUTH = 3;

/** What the shader reads for pictures that do not turn to face the camera: one on the face of a wall, and a piece of a town's wall. */
const ON_WALL = -1, JOINED = -2;

// How far into a wall its own ground is looked for, in cells, from one of its sides.
const NUDGE = 0.02;

/** How far to its side a piece of a town's wall can be seen, as an angle. It is made of slices, which are too thin to see from further round. */
const ASKEW = 1.2;

/** How long another palette takes to come over the pictures, in milliseconds. */
const FADE_MS = 900;

/** How often what is in the air is drawn again, in milliseconds. */
const FLY_MS = 33;

/** The sizes tile pictures are asked for in, in pixels of a place. */
const DETAILS = [16, 32, 64, 128];

const FOV = 0.6;
const MIN_PITCH = 0.14;
const MAX_PITCH = Math.PI / 2 - 0.001;

/** Less of a level than this shows and it is only a trace: it is neither named nor clicked, and what is behind it is. */
const TRACE = 0.4;

/** The colours of the pictures read so far, by address; null for a grey one, or one its server will not lend to a drawing. */
const pictureColours = new Map();

/** How many pictures are read at once. */
const PICTURES = 4;

/** Where the camera and the spread were left on each map, for as long as the tab lives: a walk reads the map again. */
const left = new Map();

export function open(host, canvas, overlay, dotnet, strings) {
	const gl = canvas.getContext('webgl2', { antialias: true, alpha: true, premultipliedAlpha: true });
	if (!gl) return null;
	return new Map3D(host, canvas, overlay, gl, dotnet, strings);
}

class Map3D {
	constructor(host, canvas, overlay, gl, dotnet, strings) {
		this.host = host;
		this.canvas = canvas;
		this.overlay = overlay;
		/** The ground that what other plugins draw lies on; null where the page has none. */
		this.plane = canvas.parentElement.querySelector('[data-map-plane]');
		/** The walls and doors they put up. */
		this.solids = [];
		/** @type {WebGL2RenderingContext} */
		this.gl = gl;
		this.dotnet = dotnet;
		this.strings = strings;
		/** What js/map/view.js gives, once it is lent. */
		this.tools = null;
		/** An element whose style works out a theme's colours, and the canvas that reads them. */
		this.probe = null;
		this.pen = null;
		this.scene = null;
		this.levels = [];
		/** The palette of each level's pictures, by level, the number the next one gets, and which one each dyer holds. */
		this.shades = new Map();
		this.numbered = 1;
		this.holding = new WeakMap();
		this.spread_ = 0.55;
		this.clear = 0.5;
		this.camera = { x: 0, z: 0, at: 0, ...FRONT, far: 10 };
		// Whether the map is shown in its tile pictures, once it has some, and whether at a fixed slant.
		this.tiled = true;
		this.slanted = false;
		this.auto = true;
		this.chosen = { level: 0, room: null, place: null, route: [] };
		this.icons = new Map();
		this.labels = new Map();
		this.pointers = new Map();
		this.hovered = null;
		this.off = new AbortController();
		this.still = matchMedia('(prefers-reduced-motion: reduce)');
		/** Whether a box of space is in view, as the last frame was drawn: what seeing() gives. */
		this.sees = null;
		this.watch = null;
		this.prepare();
		this.listen();
	}

	// ── What to draw ────────────────────────────────────────────────────────────────────────────────────────────

	/** Another map, or the same one read again: its rooms and exits. Gives the spread and the transparency to start from, and whether it is slanted and in tiles. */
	show(scene) {
		const same = this.scene?.id === scene.id;
		this.scene = scene;
		// What was under the pointer stood on a level this replaces; the next move finds it again.
		this.hovered = null;
		this.canvas.style.cursor = '';
		const kept = new Map(same ? this.levels.map(level => [level.level, level]) : []);
		this.levels = scene.levels.map((level, index) => ({
			...level, index, cells: kept.get(level.level)?.cells ?? null, found: kept.get(level.level)?.found ?? new Map(), unknown: kept.get(level.level)?.unknown ?? new Set(), tiles: kept.get(level.level)?.tiles ?? null, flock: kept.get(level.level)?.flock ?? null,
			rooms: scene.rooms.filter(room => room.level === level.level).map(room => ({
				...room, cx: (room.x + room.w / 2) / UNIT, cz: (room.y + room.h / 2) / UNIT, sx: room.w / UNIT, sz: room.h / UNIT,
			})),
		}));
		this.byRoom = new Map(this.levels.flatMap(level => level.rooms.map(room => [room.id, { room, level }])));
		this.loadPicture();
		if (!same) {
			this.slanted = false;
			this.forgetPictures();
			this.auto = true;
			this.forgetLabels();
			const before = left.get(scene.id);
			if (before) {
				Object.assign(this.camera, before.camera);
				this.spread_ = before.spread;
				this.clear = before.clear;
				this.auto = before.auto;
				this.slanted = before.slanted;
				this.tiled = before.tiled;
			}
		}
		this.measure();
		for (const level of this.levels) this.relieve(level);
		this.refit();
		this.build();
		this.readPictures();
		return [this.spread_, this.clear, this.slanted ? 1 : 0, this.tiled ? 1 : 0];
	}

	/** The places of one level. */
	places(level) {
		const target = this.levels.find(entry => entry.level === level.level);
		if (!target) return;
		target.cells = level;
		target.found = new Map();
		for (let i = 0; i < level.cells.length; i += 4) target.found.set(`${level.cells[i]},${level.cells[i + 1]}`, i);
		this.noteUnknown(target);
		this.measure();
		this.relieve(target);
		this.resettle();
		this.refit();
		this.buildLevel(target);
		this.buildJoins();
		this.draw();
	}

	/** Notes the places of a level that lie past the land the character has seen. */
	noteUnknown(level) {
		const places = level.cells?.unexplored ?? [];
		level.unknown = new Set();
		for (let i = 0; i < places.length; i += 2) level.unknown.add(`${places[i]},${places[i + 1]}`);
	}

	/** The walls and doors that other plugins put up on edges: each its first place, the way to its second, its level, and whether it is a `wall`, a `door` or an `open` door. */
	putUp(solids) {
		this.solids = solids;
		if (!this.scene || !this.tones) return;
		for (const level of this.levels) this.buildEdges(level);
		this.draw();
	}

	/** What the page has chosen: its level comes to the middle, its room or place is ringed, its route is lit. */
	choose(chosen) {
		const moved = this.chosen.level !== chosen.level;
		this.chosen = chosen;
		if (!this.scene) return;
		this.buildJoins();
		this.buildMarks();
		if (moved && !this.auto) this.glide({ at: this.indexOf(chosen.level) });
		this.draw();
	}

	/** The module that colours tile pictures: js/map/view.js, which the page serves. */
	async lend(address) {
		this.tools ??= await import(address);
		if (this.off.signal.aborted) return;
		// Drawn only while someone can see it.
		this.watch ??= this.tools.sight(this.canvas, () => this.draw());
	}

	/**
	 * A level's tile pictures: their addresses, where they go in drawing units, and the palette. What stands on the ground
	 * comes apart, to stand up from it. The level keeps the ones it has until these are all here.
	 */
	async pictures(level, given) {
		if (!this.tools || this.off.signal.aborted) return;
		this.asked = new Map(this.asked).set(level, given);
		this.palette(level, given.palette, given.smooth);
		const target = () => this.asked.get(level) === given && !this.off.signal.aborted ? this.levels.find(entry => entry.level === level) : null;
		const waiting = [...given.pictures], sheets = [];
		const read = async () => {
			for (let one; (one = waiting.shift()) && target();) sheets.push({ ...one, bitmap: await this.bitmap(one.address) });
		};
		const cliffs = given.cliffs && this.bitmap(given.cliffs.address);
		const { effects, side, across, down, x, y } = given;
		const over = effects ? this.tools.laid(effects, { x: x / UNIT * 16, y: y / UNIT * 16, across: across / UNIT * 16, down: down / UNIT * 16 }) : null;
		const [standing, sky] = await Promise.all([given.standing && this.bitmap(given.standing.address), over?.flocks[0] && this.bitmap(over.flocks[0].sheet), ...Array.from({ length: PICTURES * 2 }, read)]);
		const rock = await cliffs;
		const onto = target(), dyer = onto && this.dyer(given.smooth);
		if (!dyer) return;
		// What stands on the ground is one picture, and a set with much of it makes one too large for this browser: the level keeps what it has.
		if (standing && Math.max(standing.width, standing.height) > this.gl.getParameter(this.gl.MAX_TEXTURE_SIZE)) {
			for (const one of [standing, sky, rock, ...sheets.map(sheet => sheet.bitmap)]) one?.close();
			void this.dotnet.invokeMethodAsync('TooLarge', level);
			return true;
		}
		const lost = sheets.some(one => !one.bitmap) || (given.standing && !standing) || (given.cliffs && !rock);
		const frames = sheet => sheet.width / side * (sheet.height / side);
		const made = {
			...given, types: new Set(given.types), roofed: new Map(Object.entries(given.roofed)), regions: new Set(given.regions),
			pictures: sheets.filter(one => one.bitmap).map(one => {
				const sheet = dyer.sheet(one.bitmap, given.palette.pages);
				one.bitmap.close();
				return {
					sheet, frames: frames(sheet), cloth: null, lit: null,
					box: [(x + one.x * side * across) / UNIT, (y + one.y * side * down) / UNIT, side * across / UNIT, side * down / UNIT],
				};
			}),
			standing: standing ? { sheet: dyer.sheet(standing, given.palette.pages), cloths: null } : null,
			things: standing ? this.standing(given) : [],
			solid: standing ? this.solid(given, over) : [],
			blocks: standing ? this.blocks(given) : [],
			walls: this.walls(given),
			rock: rock ? { sheet: dyer.sheet(rock, given.palette.pages), cloth: null, cuts: given.cliffs.cuts, types: given.cliffs.types, falls: new Map(chunks(given.cliffs.falls ?? [], 5).map(([x, y, toX, toY, cut]) => [`${x},${y},${toX},${toY}`, given.cliffs.cuts[cut]])) } : null,
			air: sky ? { sheet: dyer.sheet(sky, given.palette.pages), cloth: null } : null,
			over,
			// Ground past the places, as far as it goes: the pictures are empty outside it.
			edge: given.edge && {
				x: (x + (given.edge[0] + given.edge[2]) / 2 * across) / UNIT, z: (y + (given.edge[1] + given.edge[3]) / 2 * down) / UNIT,
				w: (given.edge[2] - given.edge[0]) * across / UNIT, d: (given.edge[3] - given.edge[1]) * down / UNIT,
			},
		};
		made.tall = this.tallest(given, made);
		standing?.close();
		sky?.close();
		rock?.close();
		for (const picture of made.pictures) {
			picture.near = this.nearLight(made.over, picture.box);
			const [left, top, w, d] = picture.box;
			picture.tops = (made.walls?.tops ?? []).filter(([x, z]) => x >= left && x < left + w && z >= top && z < top + d);
		}
		// Those already in the air stay there when the same creatures are read again.
		onto.flock = made.air ? this.tools.Flock.over(over.flocks, onto.flock ?? null) : null;
		const spread = JSON.stringify(onto.tiles?.edge ?? null) !== JSON.stringify(made.edge ?? null);
		this.forgetTiles(onto);
		onto.tiles = made;
		if (spread) this.measure();
		else this.overhang(onto);
		this.relieve(onto);
		this.resettle();
		if (spread || onto.rise) this.refit();
		this.remake(onto);
		return lost;
	}

	/** Whether any light of a level reaches a picture's part of the ground, in cells. */
	nearLight(over, [x, z, w, d]) {
		for (let i = 0; i < (over?.lights.length ?? 0); i += 9) {
			const [px, pz, reach] = [0, 1, 2].map(part => over.lights[i + part] / 16);
			if (px + reach > x && px - reach < x + w && pz + reach > z && pz - reach < z + d) return true;
		}
		return false;
	}

	/**
	 * The walls between the rooms of a level, in cells: how high they are, their tops as places on the ground, and the pieces of their sides.
	 * The picture of a side repeats along it, so there is a piece for each time.
	 */
	walls({ standing, x, y, across, down }) {
		if (!standing?.walls) return null;
		const { walls, wall: { left, top, width, height } } = standing, tall = height * down / UNIT, tops = [], sides = [];
		// The way from each side, north, east, south and west, into its wall, whose ground it stands on.
		const into = [[0, NUDGE], [-NUDGE, 0], [0, -NUDGE], [NUDGE, 0]];
		for (let i = 0; i < walls.length; i += 5) {
			const [west, north, wide, deep, is] = walls.slice(i, i + 5);
			const place = (from, to) => [(x + from * across) / UNIT, (y + to * down) / UNIT];
			if (is === 0) {
				tops.push([...place(west, north), wide * across / UNIT, deep * down / UNIT]);
				continue;
			}
			const start = wide > 0 ? west : north, end = start + wide + deep;
			for (let from = start; from < end;) {
				const at = ((from % width) + width) % width, long = Math.min(width - at, end - from);
				sides.push({
					on: wide > 0 ? [...place(from, north), long * across / UNIT, 0] : [...place(west, from), 0, long * down / UNIT],
					into: into[is - 1], shade: SHADES[is - 1], cut: [left + at, top, long, height],
				});
				from += long;
			}
		}
		return { tall, tops, sides, part: [left, top, width, height], tile: across / UNIT, painted: null, relieved: null };
	}

	/**
	 * The objects of a level, as the numbers the shader reads. First the foot: x and z in cells, and between them y, the height of the terrain
	 * there, which `renderStanding` turns into cells. Then the lamps and first frame, the size, the part of the sheet, and the part's distance to
	 * the right, above the ground and back, and how much of its height lies along the floor, or ON_WALL or JOINED. A building with a depth gives one entry for each of its slices.
	 */
	standing({ standing: { cuts, things, walls, heights }, x, y, across, down }) {
		const made = [];
		// Where the nearest side of a wall that faces south is on the floor.
		const nearest = (east, south) => {
			let line = null;
			for (let i = 0; i < (walls?.length ?? 0); i += 5)
				if (walls[i + 4] === SOUTH && east >= walls[i] && east < walls[i] + walls[i + 2] && (line === null || Math.abs(south - walls[i + 1]) < Math.abs(south - line))) line = walls[i + 1];
			return line;
		};
		for (let i = 0; i < things.length; i += 5) {
			const cut = cuts[things[i]];
			if (cut.roof || cut.solid?.[things[i + 1]]) continue;
			// A door or a window is a pixel in front of the side of its wall. How far south it is on the flat map is how low it is on that side.
			const [east, south] = [things[i + 2], things[i + 3]], wallLine = things[i + 4] < 0 ? nearest(east, south) : null, line = wallLine === null ? south : wallLine + 1;
			const foot = [(x + east * across) / UNIT, heights?.[i / 5] ?? 0, (y + line * down) / UNIT, (things[i + 4] >> 2 & 7) + 8 * (things[i + 4] & 3)], lying = Math.max(0, things[i + 4] >> 5) / cut.height;
			const slices = cut.slices?.[things[i + 1]] ?? [cut.left + things[i + 1] * cut.width, cut.top, cut.width, cut.height, 0, 0, 0];
			for (let j = 0; j < slices.length; j += 7) {
				const [left, top, width, height, from, up, back] = slices.slice(j, j + 7);
				made.push([...foot, width * across / UNIT, height * down / UNIT, cut.frames, height, left, top, width, height,
					(from + (width - cut.width) / 2) * across / UNIT, (up + line - south) * down / UNIT, back * down / UNIT, wallLine !== null ? ON_WALL : cut.joins ? JOINED : cut.slices ? 0 : lying]);
			}
		}
		return made;
	}

	/**
	 * Gives smoke its size in cells, and lets that of a solid building rise from the top of its chimney. A puff is twelve numbers: where its foot is, how high
	 * it starts and how far it rises, its colour and strength, how wide it gets, and three about how it moves. The heights and the width are in tiles.
	 * Gives where the buildings of those that rise from a chimney stand.
	 */
	smoking(plumes, tile, chimneys) {
		const feet = new Map();
		for (let i = 0; i < plumes.length; i += 12) {
			for (const part of [2, 3, 8]) plumes[i + part] *= tile;
			const from = chimneys.find(({ left, right, z }) => plumes[i] >= left && plumes[i] <= right && Math.abs(plumes[i + 1] - z) < 0.01);
			if (!from) continue;
			feet.set(i, [plumes[i], plumes[i + 1]]);
			plumes.set(from.at, i);
		}
		return feet;
	}

	/**
	 * The solid buildings of a level, by the side of them their parts are on, as the numbers the shader reads, with the terrain's height
	 * and the position of the building each part belongs to. The last eight numbers are the edges that a roof cuts off, the tilt, nothing, and the lamp light at the corners.
	 */
	solid({ standing: { cuts, things, heights }, roofs, cellTiles, x, y, across, down }, over) {
		const { parts, chimneys } = solid(cuts, things, roofs ?? []);
		if (over?.plumes.length > 0) over.feet = this.smoking(over.plumes, 1 / cellTiles, chimneys.map(({ x: middle, z, wide, at }) => ({
			left: (x + (middle - wide / 2) * across) / UNIT, right: (x + (middle + wide / 2) * across) / UNIT, z: (y + z * down) / UNIT, at: [(x + at[0] * across) / UNIT, (y + at[1] * down) / UNIT, at[2] * down / UNIT],
		})));
		return Object.entries(SIDES).map(([side, ways]) => ({
			...ways, made: null, feet: parts.filter(part => part.side === side).map(({ thing }) => [heights?.[thing] ?? 0, (x + things[5 * thing + 2] * across) / UNIT, (y + things[5 * thing + 3] * down) / UNIT]), moves: parts.some(part => part.side === side && part.frames > 1), parts: parts.filter(part => part.side === side).map(part => [
				(x + part.x * across) / UNIT, part.up * down / UNIT, (y + part.z * down) / UNIT, 8 * part.phase,
				part.w * across / UNIT, part.h * down / UNIT, part.frames, part.each, part.left, part.top, part.width, part.height,
				...(part.cut ?? [0, 0]).map(high => high * down / UNIT), part.tilt * down / UNIT, 0, ...part.lamps]),
		})).filter(({ parts }) => parts.length > 0);
	}

	/** The solid things of a level: each picture's shape once, with the numbers the shader reads for every place it stands at. */
	blocks({ standing: { cuts, things, heights }, x, y, across, down }) {
		const made = new Map();
		for (let i = 0; i < things.length; i += 5) {
			const [thing, look, east, south, light] = things.slice(i, i + 5), all = cuts[thing].parts?.[look] ?? [thing, look];
			for (let part = 0; part < all.length; part += 2) {
				const [number, variant] = all.slice(part, part + 2), cut = cuts[number], solid = cut.solid?.[variant], key = `${number},${variant}`;
				if (!solid) continue;
				// What hangs over the ground at a tower is its roof.
				if (!made.has(key)) made.set(key, { shape: null, made: null, relieved: null, moves: cut.frames > 1, corners: () => block(solid, { ...cut, left: cut.left + variant * cut.width }, cut.joins && !cut.parts), at: [] });
				made.get(key).at.push([(x + east * across) / UNIT, heights?.[i / 5] ?? 0, (y + south * down) / UNIT, (light >> 2 & 7) + 8 * (light & 3), across / UNIT, down / UNIT, cut.frames, 0, 0, 0, 0, 0]);
			}
		}
		return [...made.values()];
	}

	async bitmap(address) {
		try {
			const answer = await fetch(address, { signal: this.off.signal });
			return answer.ok ? await createImageBitmap(await answer.blob(), { colorSpaceConversion: 'none', premultiplyAlpha: 'none' }) : null;
		} catch {
			return null;
		}
	}

	/** Shows a level plain, when no tile set draws it. */
	plain(level) {
		this.asked = new Map(this.asked);
		this.asked.delete(level);
		this.shades.delete(level);
		const onto = this.levels.find(entry => entry.level === level);
		if (!onto?.tiles) return;
		onto.flock = null;
		this.forgetTiles(onto);
		this.measure();
		this.relieve(onto);
		this.resettle();
		this.refit();
		this.remake(onto);
	}

	/** Shows a level's pictures in a palette, coming over from its last one. */
	palette(level, palette, smoothed) {
		if (!this.tools) return;
		const { paletteRows, between, lightOf, lightBetween, seen } = this.tools, now = performance.now();
		const shown = seen(palette), rows = paletteRows(shown, smoothed), light = lightOf(shown), was = this.shades.get(level), key = JSON.stringify(shown);
		if (was?.smoothed === smoothed && was.key === key) return;
		// Levels in the same colours share them, so that the dyer is not changed over between them.
		const twin = [...this.shades.values()].find(other => other.smoothed === smoothed && other.key === key && (!was || other.from === was.number));
		if (twin) {
			this.shades.set(level, twin);
			this.draw();
			return;
		}
		const part = was?.smoothed === smoothed && !this.quiet ? this.faded(was, now) : null;
		this.shades.set(level, {
			key, from: was?.number, smoothed, lamps: Boolean(shown.lit), number: this.numbered++, since: part === null ? -FADE_MS : now, after: rows, light,
			before: part === null ? rows : between(was.before, was.after, part), lightBefore: part === null ? light : lightBetween(was.lightBefore, was.light, part),
		});
		this.draw();
	}

	faded(shade, now) { return this.quiet ? 1 : clamp((now - shade.since) / FADE_MS, 0, 1); }

	/** Puts a level's palette in the dyer. The levels share one, so it is changed over when another level had it last. */
	colourBy(shade) {
		const dyer = this.dyer(shade.smoothed);
		if (dyer && this.holding.get(dyer) !== shade.number) {
			dyer.palette(shade.before, shade.after);
			this.holding.set(dyer, shade.number);
		}
	}

	/** What puts pictures into their colours, and the shaders that draw them; null when the browser cannot. */
	dyer(smoothed) {
		const name = smoothed ? 'smooth' : 'pixel';
		if (this.dyers[name] === undefined) {
			const { gl } = this, { AIR, EFFECTS } = this.tools;
			this.dyers[name] = this.tools.dyer(gl, smoothed);
			this.programs.ground ??= program(gl, GROUND, groundInk(AIR + EFFECTS));
			this.programs.top ??= program(gl, WALL_TOP, groundInk(AIR + EFFECTS));
			this.programs.wall ??= program(gl, WALL_SIDE, spriteInk(AIR + EFFECTS));
			this.programs.block ??= program(gl, BLOCK, spriteInk(AIR + EFFECTS));
			this.programs.raised ??= program(gl, RAISED, groundInk(AIR + EFFECTS, true));
			this.programs.cliff ??= program(gl, CLIFF, cliffInk(AIR + EFFECTS));
			this.programs.deck ??= program(gl, DECK, spriteInk(AIR + EFFECTS));
			this.programs.sprite ??= program(gl, SPRITE, spriteInk(AIR + EFFECTS));
		}
		return this.dyers[name];
	}

	forgetTiles(level) {
		const { tiles } = level, dyer = tiles && this.dyers[tiles.smooth ? 'smooth' : 'pixel'];
		level.tiles = null;
		if (!dyer) return;
		const { gl } = this, drop = made => {
			gl.deleteBuffer(made?.buffer ?? null);
			gl.deleteVertexArray(made?.array ?? null);
		};
		for (const { sheet, cloth, lit, walled } of tiles.pictures) {
			for (const one of [sheet, cloth, lit]) if (one) dyer.free(one);
			drop(walled);
		}
		drop(tiles.walls?.painted);
		for (const one of [tiles.standing?.sheet, ...tiles.standing?.cloths ?? [], tiles.air?.sheet, tiles.air?.cloth, tiles.rock?.sheet, tiles.rock?.cloth]) if (one) dyer.free(one);
		for (const { made } of tiles.solid) if (made) (this.gl.deleteVertexArray(made.array), this.gl.deleteBuffer(made.buffer));
		for (const { made, shape: corners } of tiles.blocks) if (made) (drop(made), gl.deleteBuffer(corners.buffer), gl.deleteVertexArray(corners.bare));
		tiles.field?.free();
		tiles.falling?.free();
	}

	forgetPictures() {
		for (const level of this.levels) this.forgetTiles(level);
		this.asked = new Map();
		this.shades = new Map();
	}

	/** Whether a level shows its tile pictures. */
	laid(level) { return this.tiled && level.tiles !== null; }

	/** Whether a level's pictures are of its rooms, with a street for each exit. */
	drawnRooms(level) { return this.laid(level) && level.tiles.rooms; }

	/** The rooms of a level to see: not those under a roof, but for the one its door leads to. */
	inSight(level) { return this.laid(level) && level.tiles.roofed.size > 0 ? level.rooms.filter(room => !level.tiles.roofed.has(room.id)) : level.rooms; }

	/** How many people the name of a room counts: those in all of its building when its roof is on. */
	peopleAt(level, { id, people }) {
		if (!this.laid(level)) return people;
		return level.rooms.reduce((all, other) => level.tiles.roofed.get(other.id) === id ? all + other.people : all, people);
	}

	/** Whether a tile set draws the ground under a room, or the town or castle that a map inside this one is shown as. */
	pictured(level, room) {
		if (room.region) return room.placed && this.laid(level) && level.tiles.regions.has(room.id);
		// A large town has pictures only around the reader's own room, or the one chosen.
		if (this.drawnRooms(level)) return room.placed && level.tiles.pictures.some(({ box: [x, z, w, d] }) => room.cx >= x && room.cx < x + w && room.cz >= z && room.cz < z + d);
		const at = this.laid(level) ? level.found.get(placeAt(this.kind, room.cx, room.cz).join()) : undefined;
		return at !== undefined && level.tiles.types.has(level.cells.palette[level.cells.cells[at + 2]].type);
	}

	remake(level) {
		this.buildLevel(level);
		this.buildJoins();
		this.buildMarks();
		this.draw();
	}

	/** Shows the map in its tile pictures, or plain. */
	tiles(on) {
		this.tiled = on;
		this.build();
		this.keep();
	}

	/** Stands the camera south of the map at a fixed slant, or lets it turn again. */
	slant(on) {
		this.slanted = on;
		this.buildJoins();
		if (!on) {
			this.reset();
			return;
		}
		this.auto = false;
		const at = this.indexOf(this.chosen.level), level = this.levels[at], b = level.box ?? this.box;
		const here = this.byRoom.get(this.chosen.room ?? this.scene.here ?? this.scene.hereRegion);
		const middle = here?.level === level ? { x: here.room.cx, z: here.room.cz } : { x: (b.left + b.right) / 2, z: (b.top + b.bottom) / 2 };
		const { yaw, pitch } = this.camera;
		Object.assign(this.camera, SLANT);
		const all = this.frameAll(), far = SLANT_HIGH / (2 * Math.tan(FOV / 2));
		Object.assign(this.camera, { yaw, pitch });
		// A map no larger than the view is shown whole; of a larger one, the part around the reader's place.
		this.glide({ ...SLANT, ...(all.far <= far ? all : { ...middle, at, far: this.reach(far) }) });
	}

	centre(id) {
		const found = this.byRoom?.get(id);
		if (!found) return;
		this.auto = false;
		this.glide({ x: found.room.cx, z: found.room.cz, at: found.level.index, far: Math.min(this.camera.far, Math.max(12, this.frameAll().far * 0.45)) });
	}

	spread(value, slowly) {
		if (!slowly || this.quiet) {
			this.spread_ = value;
			this.resettle();
			this.refit();
			this.buildJoins();
			this.draw();
			this.keep();
			return;
		}
		const from = this.spread_;
		this.run(520, t => {
			this.spread_ = mix(from, value, t);
			this.resettle();
			this.refit();
			this.buildJoins();
		});
	}

	/** How far the levels other than the chosen one are seen through, from 0 to 1. */
	fade(value) {
		this.clear = value;
		this.hover(null);
		this.buildJoins();
		this.draw();
		this.keep();
	}

	zoom(factor) {
		this.auto = false;
		this.glide({ far: this.reach(this.camera.far * factor) });
	}

	reset() {
		this.auto = !this.slanted;
		const { yaw, pitch } = this.camera, front = this.slanted ? SLANT : FRONT;
		Object.assign(this.camera, front);
		const all = this.frameAll();
		Object.assign(this.camera, { yaw: Math.atan2(Math.sin(yaw), Math.cos(yaw)), pitch });
		this.glide({ ...front, ...all });
	}

	close() {
		this.keep();
		this.off.abort();
		this.marker?.picture.release();
		this.watcher?.disconnect();
		this.watch?.end();
		this.sizes?.disconnect();
		cancelAnimationFrame(this.frame);
		clearTimeout(this.settling);
		clearTimeout(this.timer);
		clearTimeout(this.asking);
		this.overlay.replaceChildren();
		this.gl.getExtension('WEBGL_lose_context')?.loseContext();
	}

	// ── Measures ────────────────────────────────────────────────────────────────────────────────────────────────

	get quiet() {
		return this.still.matches || document.documentElement.dataset.reduceMotion === 'on';
	}

	get kind() { return this.scene?.kind ?? 'square'; }

	/** Whether places have six sides: 1 with a corner to the east, 2 with a side there, 0 when they are square. */
	get six() { return { hex: 1, 'pointy-hex': 2 }[this.kind] ?? 0; }

	indexOf(level) { return Math.max(0, this.levels.findIndex(entry => entry.level === level)); }
	get thick() { return mix(STEP, SLAB, smooth(0, 0.2, this.spread_)); }
	height(index) { return levelHeight(index, this.spread_, this.gap); }

	/** The box around everything drawn, in cells, and around what is on each level. */
	measure() {
		const none = () => ({ left: Infinity, right: -Infinity, top: Infinity, bottom: -Infinity });
		const take = (box, x, z, w, h) => {
			box.left = Math.min(box.left, x - w / 2); box.right = Math.max(box.right, x + w / 2);
			box.top = Math.min(box.top, z - h / 2); box.bottom = Math.max(box.bottom, z + h / 2);
		};
		const all = none();
		for (const level of this.levels) {
			const box = none();
			for (const room of level.rooms) take(box, room.cx, room.cz, room.sx, room.sz);
			const cells = level.cells?.cells ?? [];
			for (let i = 0; i < cells.length; i += 4) take(box, ...placeCentre(this.kind, cells[i], cells[i + 1]), 1, 1);
			// The places of the level, with those covered beside them: the ground past the edge begins after these.
			const land = { ...box }, covered = level.tiles?.edge && level.cells?.unexplored || [];
			for (let i = 0; i < covered.length; i += 2) take(land, ...placeCentre(this.kind, covered[i], covered[i + 1]), 1, 1);
			const { edge } = level.tiles ?? {};
			if (edge) take(box, edge.x, edge.z, edge.w, edge.d);
			level.box = box.left < box.right ? box : null;
			level.land = land;
			// With the cover over unexplored places, which goes further than those that are seen.
			const extent = { ...box }, unseen = level.cells?.unexplored ?? [];
			for (let i = 0; i < unseen.length; i += 2) take(extent, ...placeCentre(this.kind, unseen[i], unseen[i + 1]), 1, 1);
			level.extent = extent.left < extent.right ? extent : null;
			this.overhang(level);
			if (level.box) take(all, (box.left + box.right) / 2, (box.top + box.bottom) / 2, box.right - box.left, box.bottom - box.top);
		}
		if (this.scene.picture) take(all, this.scene.picture.w / UNIT / 2, this.scene.picture.h / UNIT / 2, this.scene.picture.w / UNIT, this.scene.picture.h / UNIT);
		this.box = all.left < all.right ? all : { left: 0, right: 1, top: 0, bottom: 1 };
		this.gap = fullGap(this.levels.length, Math.max(this.box.right - this.box.left, this.box.bottom - this.box.top));
		this.refit();
	}

	/** Works out how high each place of a level is drawn, in cells over its lowest, and which heights there are. */
	relieve(level) {
		const cells = level.cells?.cells ?? [], palette = level.cells?.palette ?? [], heights = new Set();
		if (this.kind !== 'graph') for (let i = 2; i < cells.length; i += 4) heights.add(palette[cells[i]].height);
		if (level.tiles?.edge) heights.add(level.tiles.edgeHeight);
		Object.assign(level, relief(heights, this.headroom), { sorted: null, relieved: (level.relieved ?? 0) + 1 });
		level.slopes = slopesOver(this.kind, level.rise ? level.tiles?.cliffs?.slopes : null);
		level.bridges = bridgesOver(this.kind, level.rise ? level.tiles?.cliffs?.bridges : null);
	}

	/** How high over the lowest the highest ground of a level may be drawn, so that it stays under the level above. */
	get headroom() { return headroom(this.levels.length, this.spread_, this.gap); }

	/** Draws the levels again once the space between them has another height. */
	resettle() {
		if (this.headroom === this.settled || !this.tones) return;
		this.settled = this.headroom;
		for (const level of this.levels) {
			const before = level.rise;
			this.relieve(level);
			if (level.rise !== before) this.buildLevel(level);
		}
		this.buildMarks();
	}

	/** How far over the lowest ground of its level a terrain's height is drawn. */
	raised(level, height) { return level.rise ? (height - level.lowest) * level.rise : 0; }

	/** How far over it the ground is at a place, or at a point; that past the edge where there is no place. Unexplored land counts as the lowest. */
	liftOf(level, x, y) {
		if (!level.rise || level.unknown?.has(`${x},${y}`)) return 0;
		const at = level.found.get(`${x},${y}`);
		return at !== undefined ? this.raised(level, level.cells.palette[level.cells.cells[at + 2]].height) : level.tiles?.edge ? this.raised(level, level.tiles.edgeHeight) : 0;
	}

	liftAt(level, x, z) { return level.rise ? this.groundOf(level, ...placeAt(this.kind, x, z), x, z) : 0; }

	/** The same, but of the ground under a high bridge, unless the road from it to the place `to` is the one on the bridge. */
	landOf(level, x, y, to = null) {
		const bridge = this.laid(level) && level.bridges.get(`${x},${y}`);
		return bridge && !(to && leadsTo(bridge, [x, y], to)) ? this.raised(level, bridge.under) : this.liftOf(level, x, y);
	}

	/** How far over it the ground of a place is at a point of it: the place's own height, or on and beside a road that climbs that of the slope. A bridge is level. */
	groundOf(level, x, y, px, pz) { return this.laid(level) && level.bridges.has(`${x},${y}`) ? this.liftOf(level, x, y) : this.landAt(level, x, y, px, pz); }

	/** The same, but of the ground under a high bridge. */
	landAt(level, x, y, px, pz) {
		const slopes = this.laid(level) && level.slopes.get(`${x},${y}`), bridge = this.laid(level) && level.bridges.get(`${x},${y}`);
		if (!slopes) return this.landOf(level, x, y);
		const is = place => place[0] === x && place[1] === y;
		// The road on a bridge climbs up to it, not under it.
		const own = bridge ? slopes.filter(({ from, to }) => is(from) || is(to) ? !leadsTo(bridge, [x, y], is(from) ? to : from) : !this.carries(level, from, to)) : slopes;
		return groundAt(own, [x, y], (x, y, to) => this.landOf(level, x, y, to), px, pz);
	}

	/** Whether the road between two places is on a high bridge at one of them. */
	carries(level, from, to) { return [[from, to], [to, from]].some(([one, other]) => level.bridges.has(one.join()) && leadsTo(level.bridges.get(one.join()), one, other)); }

	/** How much higher the ground at a point is than the rest of its place, because of a road that climbs there. */
	slopeAt(level, x, z) {
		const place = level.slopes.size > 0 ? placeAt(this.kind, x, z) : [];
		return level.slopes.has(place.join()) ? this.groundOf(level, ...place, x, z) - this.liftOf(level, ...place) : 0;
	}

	/** How far over it something stands at a point of ground of a height. */
	standsAt(level, height, x, z) { return this.raised(level, height) + this.slopeAt(level, x, z); }

	/** How far over it the ground of the place a wall belongs to is. A wall stands as far south of its place as it is high: on the flat map its face is there. */
	wallLift(level, x, z) { return this.liftOf(level, ...placeAt(this.kind, x, z - level.tiles.walls.tall)); }

	/** The ends of walls that go on past a place at a lower height, as the numbers the shader reads. */
	wallSteps(level) {
		const { tops, tall, tile, part: [left, top, width, height] } = level.tiles.walls;
		return !level.rise ? [] : tops.flatMap(whole => {
			const parts = this.byPlace(level, whole).map(([x, z, w, d]) => ({ x, z, w, d, lift: this.wallLift(level, x + w / 2, z + d / 2) }));
			return parts.flatMap(({ x, z, w, d, lift }) => parts.flatMap(other => {
				if (other.lift >= lift) return [];
				const east = other.x === x + w, west = other.x + other.w === x, south = other.z === z + d, north = other.z + other.d === z;
				const end = other.z === z && (east || west) ? [east ? x + w : x, z, 0, d, SHADES[east ? 1 : 3]] : other.x === x && (south || north) ? [x, south ? z + d : z, w, 0, SHADES[south ? 2 : 0]] : null;
				if (!end) return [];
				// A high step is several of the side's pictures, one under another, down to the top of the lower wall.
				return Array.from({ length: Math.ceil((lift - other.lift) / tall) }, (_, i) =>
					[...end.slice(0, 4), tall, end[4], lift - i * tall, 0, left, top, Math.min(width, (end[2] + end[3]) / tile), height]).flat();
			}));
		});
	}

	/** A part of the floor under a wall, its left, top, width and depth, cut where another place with a height of its own begins. */
	byPlace(level, part) { return level.rise ? byPlace(part, level.tiles.walls.tall) : [part]; }

	/** Notes what stands so near a level's sides that its top may be past them. */
	overhang(level) {
		const { box } = level;
		level.outer = box ? (level.tiles?.things ?? []).filter(([x, , z, , , tall, , , , , , , , up, behind]) =>
			Math.min(x - box.left, box.right - x, z - box.top, box.bottom - z) < up + tall + Math.abs(behind)) : [];
	}

	/** Rooms alone, and the places of a graph, have no ground between them: a sheet as wide as the map says they are one level. */
	sheeted(level) {
		return !this.scene.picture && level.box !== null && !this.drawnRooms(level) && (!level.cells || this.kind === 'graph');
	}

	/** The ground a level stands on: its own when it is painted, else as wide as the map. */
	extent(level) {
		if (level.box && !this.sheeted(level) && !this.scene.picture) return level.box;
		const pad = this.scene.picture ? 0 : 0.35, { left, right, top, bottom } = this.box;
		return { left: left - pad, right: right + pad, top: top - pad, bottom: bottom + pad };
	}

	/** The points a level's name may stand beside: where its places are when they are few, else the corners of its ground. */
	edges(level) {
		const cells = level.cells?.cells ?? [], b = this.spread_ < 0.25 ? this.box : this.extent(level);
		if (this.spread_ >= 0.25 && cells.length > 0 && cells.length <= 1600 && !this.sheeted(level)) {
			const half = 0.5, points = [];
			for (let i = 0; i < cells.length; i += 4) {
				const [x, z] = placeCentre(this.kind, cells[i], cells[i + 1]);
				points.push([x - half, z - half], [x + half, z - half], [x - half, z + half], [x + half, z + half]);
			}
			return points;
		}
		return [[b.left, b.top], [b.right, b.top], [b.right, b.bottom], [b.left, b.bottom]];
	}

	/** Where the camera stands to have all of the map in view at its present turn, with room beside it for the levels' names. */
	frameAll() {
		const { right, up, ahead } = this.axes(), lean = this.lean(), back = this.away();
		const tall = Math.tan(FOV / 2), wide = tall * this.aspect;
		const [w, h] = [Math.max(1, this.canvas.clientWidth), Math.max(1, this.canvas.clientHeight)];
		const [west, east] = [-1 + 2 * (this.levels.length > 1 ? Math.min(150, 0.26 * w) : 16) / w, 1 - 32 / w], [south, north] = [-1 + 40 / h, 1 - 72 / h];
		const points = this.levels.flatMap(level => {
			const b = this.extent(level), y = this.height(level.index);
			const ground = [b.left, b.right].flatMap(x => [b.top, b.bottom].flatMap(z => [[x, y - SLAB, z], [x, y + ROOM + (level.lifts?.[0] ?? 0), z]]));
			// The mountains and towers along its sides, to their tops.
			const tops = (level.outer ?? []).flatMap(([x, height, z, , broad, tall, , , , , , , off, over, behind]) =>
				[-0.5, 0.5].map(side => [x, y + this.raised(level, height), z].map((part, i) => part + lean[i] * (over + tall) + right[i] * (off + side * broad) + back[i] * behind)));
			return [...ground, ...tops];
		});
		const b = this.box, step = STEP + this.spread_ * this.gap;
		const middle = [(b.left + b.right) / 2, this.height((this.levels.length - 1) / 2), (b.top + b.bottom) / 2];
		const { target, far } = framed(points, middle, { right, up, ahead }, [tall, wide], [west, east, south, north]);
		return { x: target[0], z: target[2], at: target[1] / step, far };
	}

	/** Which way is up for a tree or a house as it leans back to face the camera. */
	lean() {
		const { yaw } = this.camera, pitch = Math.min(this.camera.pitch, LEAN);
		return [-Math.sin(yaw) * Math.sin(pitch), Math.cos(pitch), -Math.cos(yaw) * Math.sin(pitch)];
	}

	/** How far a piece of a town's wall is turned from the way it runs: only as much as it takes to see it. */
	turned() {
		const { yaw } = this.camera, askew = yaw - Math.PI * Math.round(yaw / Math.PI);
		return Math.sign(askew) * Math.max(0, Math.abs(askew) - ASKEW);
	}

	/** The direction along the ground that points away from the camera. */
	away() { return [-Math.sin(this.camera.yaw), 0, -Math.cos(this.camera.yaw)]; }

	refit() {
		if (this.auto && this.levels.length > 0) Object.assign(this.camera, this.frameAll());
	}

	reach(far) { return clamp(far, 2.5, Math.max(6, this.frameAll().far * 2)); }
	get aspect() { return Math.max(0.2, this.canvas.clientWidth / Math.max(1, this.canvas.clientHeight)); }

	axes() {
		const { yaw, pitch } = this.camera;
		const [cp, sp, cy, sy] = [Math.cos(pitch), Math.sin(pitch), Math.cos(yaw), Math.sin(yaw)];
		const ahead = [-sy * cp, -sp, -cy * cp];
		const right = [cy, 0, -sy];
		return { ahead, right, up: [-sy * sp, cp, -cy * sp] };
	}

	eye() {
		const { ahead } = this.axes(), { x, z, at, far } = this.camera;
		return [x - ahead[0] * far, this.height(at) - ahead[1] * far, z - ahead[2] * far];
	}

	/** The way from the camera through a point of the canvas. */
	ray(px, py) {
		const { ahead, right, up } = this.axes(), tall = Math.tan(FOV / 2);
		const nx = (2 * px / this.canvas.clientWidth - 1) * tall * this.aspect, ny = (1 - 2 * py / this.canvas.clientHeight) * tall;
		return [0, 1, 2].map(i => ahead[i] + right[i] * nx + up[i] * ny);
	}

	matrix() {
		const { ahead, right, up } = this.axes(), eye = this.eye();
		const near = Math.max(0.05, this.camera.far * 0.02), deep = this.camera.far * 4 + 200;
		const f = 1 / Math.tan(FOV / 2), g = f / this.aspect, d = near - deep;
		const [r, u, a] = [-dot(right, eye), -dot(up, eye), dot(ahead, eye)];
		const [c, e] = [(near + deep) / d, 2 * near * deep / d];
		return new Float32Array([
			g * right[0], f * up[0], -c * ahead[0], ahead[0], g * right[1], f * up[1], -c * ahead[1], ahead[1],
			g * right[2], f * up[2], -c * ahead[2], ahead[2], g * r, f * u, c * a + e, -a,
		]);
	}

	project(m, x, y, z) {
		const w = m[3] * x + m[7] * y + m[11] * z + m[15];
		if (w <= 0) return null;
		return [((m[0] * x + m[4] * y + m[8] * z + m[12]) / w + 1) / 2 * this.canvas.clientWidth,
			(1 - (m[1] * x + m[5] * y + m[9] * z + m[13]) / w) / 2 * this.canvas.clientHeight];
	}

	/** What stands under a point of the canvas: a room, else a place, on the level nearest the reader that has one there. */
	under(px, py) {
		if (!this.scene) return null;
		const solid = this.levels.filter(level => this.alpha(level) > TRACE);
		return nearest(this.eye(), this.ray(px, py), solid.flatMap(level => this.tops(level)));
	}

	/**
	 * The planes of a level a ray may meet: the tops of its rooms, then its ground. The places of a graph are drawn apart:
	 * with `drawn`, only what is drawn counts, else the gaps between them count as the nearest place, so it is easy to point at.
	 */
	tops(level, drawn = false) {
		// A plane for each height there is ground at. What is as high or higher there stands in the way of the ray.
		return (level.lifts ?? [0]).flatMap(lift => [
			{
				y: this.height(level.index) + lift + ROOM, hit: (x, z) => {
					const room = this.inSight(level).findLast(r => Math.abs(x - r.cx) <= r.sx / 2 && Math.abs(z - r.cz) <= r.sz / 2);
					return room && this.liftAt(level, room.cx, room.cz) >= lift ? { room, level } : null;
				},
			},
			{
				y: this.height(level.index) + lift, hit: (x, z) => {
					const [cx, cy] = placeAt(this.kind, x, z), i = level.found.get(`${cx},${cy}`);
					if (this.liftOf(level, cx, cy) < lift) return null;
					if (drawn && this.kind === 'graph' && placeCentre(this.kind, cx, cy).some((at, axis) => Math.abs(at - [x, z][axis]) > GRAPH / 2)) return null;
					return i === undefined ? null : { place: { x: cx, y: cy }, kind: level.cells.palette[level.cells.cells[i + 2]], level };
				},
			},
		]);
	}

	/** Whether the slanted view has the chosen level, or one between, in front of a point on a level under it. */
	behind(level, point) {
		if (!this.slanted) return false;
		const over = this.levels.filter(other => other.index > level.index && this.alpha(other) > TRACE);
		return covered(this.eye(), point, over.flatMap(other => this.tops(other, true)));
	}

	alpha(level) {
		const on = this.indexOf(this.chosen.level);
		// At a slant the levels over the chosen one would only be in the way.
		if (this.slanted && level.index > on) return 0;
		return level.index === on ? 1 : Math.min(seen(this.clear), level.index > on ? ghost(this.spread_) : 1);
	}

	// ── Buffers ─────────────────────────────────────────────────────────────────────────────────────────────────

	prepare() {
		const gl = this.gl;
		this.masonry = null;
		this.programs = {
			prism: program(gl, PRISM, PRISM_INK), mark: program(gl, MARK, MARK_INK), beam: program(gl, BEAM, BEAM_INK),
			decal: program(gl, DECAL, DECAL_INK), picture: program(gl, PICTURE, PICTURE_INK),
		};
		this.shapes = {
			box: shape(gl, prism(BOX)), hex: shape(gl, prism(outline('hex'))), 'pointy-hex': shape(gl, prism(outline('pointy-hex'))),
			room: shape(gl, rounded(5)), tube: shape(gl, tube(10)),
			'hex-top': shape(gl, lid(outline('hex'))), 'pointy-hex-top': shape(gl, lid(outline('pointy-hex'))),
			flat: shape(gl, new Float32Array([[-0.5, -0.5], [-0.5, 0.5], [0.5, 0.5], [-0.5, -0.5], [0.5, 0.5], [0.5, -0.5]].flatMap(([x, z]) => [x, 0, z, 0, 1, 0, 0, 0, 0, 0, 0]))),
		};
		this.sheet = Object.assign(document.createElement('canvas'), { width: 1024, height: 1024 });
		this.sheetTexture = gl.createTexture();
		this.icons.clear();
		this.dyers = {};
		this.lit = undefined;
		this.joins = null;
		this.pictureTexture = null;
	}

	/** A theme's colours, as numbers. The page's own properties give them, so any theme and accent carries over. */
	colour(css) {
		if (!this.tones.has(css)) {
			this.probe ??= this.overlay.parentElement.querySelector('.m3d-probe');
			this.probe.style.color = '';
			this.probe.style.color = css;
			const pen = this.pen ??= Object.assign(document.createElement('canvas'), { width: 1, height: 1 }).getContext('2d', { willReadFrequently: true });
			pen.clearRect(0, 0, 1, 1);
			pen.fillStyle = getComputedStyle(this.probe).color;
			pen.fillRect(0, 0, 1, 1);
			this.tones.set(css, [...pen.getImageData(0, 0, 1, 1).data].slice(0, 3).map(part => part / 255));
		}
		return this.tones.get(css);
	}

	ground(token) { return token ? this.colour(`color-mix(in srgb, var(${token}) 52%, var(--surface))`) : this.colour('color-mix(in srgb, var(--text) 14%, var(--surface-2))'); }
	mark(token) { return this.colour(`color-mix(in srgb, var(${token ?? '--text-dim'}) 45%, var(--text))`); }

	build() {
		this.tones = new Map();
		for (const level of this.levels) this.buildLevel(level);
		this.buildJoins();
		this.buildMarks();
		this.draw();
	}

	buildLevel(level) {
		const [places, boxes, decals, sheet, shadows, rooms, decks, covers] = [[], [], [], [], [], [], [], []];
		if (level.rise === undefined) this.relieve(level);
		const kind = this.kind, cells = level.cells;
		if (cells) {
			const size = kind === 'graph' ? GRAPH : 1;
			const drawn = this.laid(level) ? level.tiles.types : null;
			const look = cells.palette.map(entry => ({ ground: this.ground(entry.token), mark: this.mark(entry.token), icon: drawn?.has(entry.type) ? null : this.icon(entry) }));
			for (let i = 0; i < cells.cells.length; i += 4) {
				const [x, z] = placeCentre(kind, cells.cells[i], cells.cells[i + 1]);
				const { ground, mark, icon } = look[cells.cells[i + 2]], flags = cells.cells[i + 3], lift = this.raised(level, cells.palette[cells.cells[i + 2]].height);
				places.push(x, this.lowest(level, cells.cells[i], cells.cells[i + 1], lift), z, 0, size, -1, size, flags & 1 ? STRIPED : kind === 'graph' ? STANDING : PLAIN, ...ground, 1);
				// A room standing on the place carries the icon instead.
				if (icon && !(flags & 2)) decals.push(x, lift + 0.006, z, 0.46 * size, ...icon, ...mark, 0.8);
			}
			for (const wall of cells.walls) if (!this.stands(level, wall)) this.wall(boxes, level, wall);
			// Pictures reach a few places past the land the character has seen; the cover hides that part.
			if (drawn && cells.unexplored && kind !== 'graph') {
				const cover = this.colour('color-mix(in srgb, var(--bg) 92%, var(--text))');
				for (let i = 0; i < cells.unexplored.length; i += 2) {
					const [x, z] = placeCentre(kind, cells.unexplored[i], cells.unexplored[i + 1]);
					covers.push(x, 0, z, 0, 1, COVER + this.liftBeside(level, cells.unexplored[i], cells.unexplored[i + 1]), 1, PLAIN, ...cover, 1);
				}
			}
		}
		const edge = this.laid(level) && level.tiles.edge;
		this.buildRelief(level, places, decks);
		if (edge && level.whole) decks.push(edge.x, -0.006, edge.z, 0, edge.w, -1, edge.d, PLAIN, ...this.ground(null), 1);
		if (this.sheeted(level)) {
			const b = this.extent(level);
			sheet.push((b.left + b.right) / 2, -0.05, (b.top + b.bottom) / 2, 0, b.right - b.left, 0.04, b.bottom - b.top, GLASS,
				...this.colour('color-mix(in srgb, var(--text) 30%, var(--surface))'), 0.22);
		}
		for (const room of this.inSight(level)) {
			// The picture shows what stands there.
			const shown = this.pictured(level, room);
			if (shown && (room.region || !this.drawnRooms(level))) continue;
			const here = room.id === this.scene.here || room.id === this.scene.hereRegion, lift = this.liftAt(level, room.cx, room.cz);
			const token = room.token ?? this.toneUnder(level, room), tint = token ? null : pictureColours.get(room.picture);
			const top = here ? this.colour('color-mix(in srgb, var(--accent) 60%, var(--surface-2))')
				: token || tint ? this.colour(`color-mix(in srgb, ${tint ?? `var(${token})`} ${tint ? 50 : 40}%, var(--surface-2))`)
					: this.colour('color-mix(in srgb, var(--text) 24%, var(--surface-2))');
			if (shown) {
				// A low stone on the street, to see where the room is among the houses.
				rooms.push(room.cx, lift, room.cz, 0, STONE, STONE / 4, STONE, STANDING, ...top, 1);
				continue;
			}
			const fit = this.fit(room);
			rooms.push(room.cx, lift, room.cz, 0, fit[0], ROOM, fit[1], STANDING, ...top, room.placed ? 1 : 0.6);
			shadows.push(room.cx + 0.03, lift + 0.004, room.cz + 0.05, 0, ...fit, 0.1, SHADOW, 0, 0, 0, 0.2);
			const icon = this.icon(room);
			if (icon) decals.push(room.cx, lift + ROOM + 0.006, room.cz, Math.min(0.42, fit[0], fit[1]), ...icon, ...this.mark(here ? '--accent' : token), 0.9);
		}
		const gl = this.gl;
		level.places = instances(gl, this.shapes[kind === 'graph' ? 'room' : kind] ?? this.shapes.box, places, level.places);
		level.covers = instances(gl, this.shapes[kind] ?? this.shapes.box, covers, level.covers);
		level.deck = instances(gl, this.shapes.box, decks, level.deck);
		level.boxes = instances(gl, this.shapes.box, boxes, level.boxes);
		level.sheet = instances(gl, this.shapes.box, sheet, level.sheet);
		level.stands = instances(gl, this.shapes[kind] ?? this.shapes.room, rooms, level.stands);
		level.shadows = instances(gl, this.shapes.flat, shadows, level.shadows);
		level.decals = instances(gl, this.shapes.flat, decals, level.decals);
		level.sorted = null;
		this.buildEdges(level);
		if (this.stale) this.upload();
	}

	/** Whether an edge of the map is one of those `buildEdges` puts up: its walls and doors over tile pictures, and any where another plugin has something. */
	stands(level, { x, y, side, kind }) {
		const angle = sideAngle(this.kind, side);
		if (angle === null) return false;
		const { from, to } = edgeOf(this.kind, [x, y], angle);
		return (kind === 'wall' || kind === 'door') && Boolean(this.laid(level)) || this.solids.some(solid => solid.level === level.level && edgeKey(from, to) === edgeKey([solid.x, solid.y], [solid.x + solid.dx, solid.y + solid.dy]));
	}

	/** The walls and doors that stand on the edges of a level: of stone and wood over tile pictures, else in the colours of the page. */
	buildEdges(level) {
		const { gl, kind } = this, put = new Map();
		if (kind === 'graph') return;
		const add = (edge, is) => put.set(edgeKey(edge.from, edge.to), { edge, is });
		if (this.laid(level)) for (const { x, y, side, kind: sort } of level.cells?.walls ?? []) {
			const angle = sort === 'wall' || sort === 'door' ? sideAngle(kind, side) : null;
			if (angle !== null) add(edgeOf(kind, [x, y], angle), sort);
		}
		for (const { x, y, dx, dy, level: on, is } of this.solids) {
			if (on !== level.level) continue;
			const [[ax, az], [bx, bz]] = [placeCentre(kind, x, y), placeCentre(kind, x + dx, y + dy)];
			add(edgeOf(kind, [x, y], Math.atan2(bz - az, bx - ax)), is);
		}
		level.barriers = [...put.values()].flatMap(({ edge, is }) => {
			const sides = [edge.from, edge.to].map(([x, y]) => this.liftOf(level, x, y));
			return boxesOf(edge, is, Math.min(...sides), Math.max(...sides));
		});
		this.forgetEdges(level);
		if (level.barriers.length === 0) return;
		if (this.laid(level)) {
			const of = shape(gl, edgeCorners(level.barriers));
			level.edges = { of, made: instances(gl, of, [0, 0, 0, 0, 1, 1, 1, 0, 0, 0, 0, 0]) };
			return;
		}
		const tones = { stone: 'color-mix(in srgb, var(--text) 42%, var(--surface-2))', wood: 'color-mix(in srgb, var(--hue-orange) 55%, var(--surface-2))' };
		level.plainEdges = instances(gl, this.shapes.box, level.barriers.flatMap(({ x, z, angle, long, thick, low, high, made }) => [x, low, z, angle, long, high - low, thick, 0, ...this.colour(tones[made]), 1]), level.plainEdges);
	}

	forgetEdges(level) {
		const { gl } = this;
		if (level.edges) {
			for (const buffer of [level.edges.of.buffer, level.edges.made.buffer]) gl.deleteBuffer(buffer);
			for (const array of [level.edges.of.bare, level.edges.made.array]) gl.deleteVertexArray(array);
		}
		level.edges = null;
		if (level.plainEdges) level.plainEdges.many = 0;
	}

	/** The masonry in the colours of a level's palette, as a texture. */
	stonework(level) {
		const { gl } = this, { colours } = this.tools.seen(level.tiles.palette);
		if (this.masonry?.colours === colours) return this.masonry;
		const { pixels, wide, high } = masonry(colours), texture = this.masonry?.texture ?? gl.createTexture();
		gl.activeTexture(gl.TEXTURE0);
		gl.bindTexture(gl.TEXTURE_2D, texture);
		gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, wide, high, 0, gl.RGBA, gl.UNSIGNED_BYTE, pixels);
		gl.generateMipmap(gl.TEXTURE_2D);
		gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
		gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MAG_FILTER, gl.LINEAR);
		return this.masonry = { colours, texture };
	}

	/**
	 * What a level with ground of different heights has besides: the raised places, which its pictures are laid on one by one, and the cliffs between
	 * them. Ground past the edge that is higher than the lowest place is raised in the same way, and then every place is.
	 */
	buildRelief(level, places, decks) {
		const { gl, kind } = this, { cells, rise, tiles } = level, tops = [], strips = [], sides = [], sloped = [], carried = [], decked = [];
		const plain = [PLAIN, ...this.ground(null), 1];
		level.whole = true;
		this.liftSmoke(level);
		if (rise && this.laid(level) && cells) {
			const { edge, rock } = tiles, sea = edge ? this.raised(level, tiles.edgeHeight) : 0;
			const cap = (onto, x, lift, z, w = 1, d = 1) => onto.push([x, lift, z, 0, w, 0, d, 0, 0, 0, 0, 0]);
			level.whole = sea === 0;
			for (let i = 0; i < cells.cells.length; i += 4) {
				const [x, y] = [cells.cells[i], cells.cells[i + 1]], [cx, cz] = placeCentre(kind, x, y), look = cells.palette[cells.cells[i + 2]], lift = this.landOf(level, x, y);
				if (level.slopes.has(`${x},${y}`)) sloped.push([cx, cz, this.surface(level, x, y)]);
				else if (lift > 0 || !level.whole) cap(tops, cx, lift, cz);
				if (rock) this.cliffs(sides, level, x, y, lift, rock.cuts[rock.types[look.type] ?? 0]);
			}
			if (rock) for (const [at, bridge] of level.bridges) if (level.found.has(at)) this.bridge(decked, carried, level, at.split(',').map(Number), bridge);
			if (!level.whole) {
				const b = level.land, strip = (left, top, right, bottom) => {
					if (right <= left || bottom <= top) return;
					cap(strips, (left + right) / 2, sea, (top + bottom) / 2, right - left, bottom - top);
					decks.push((left + right) / 2, sea - 0.006, (top + bottom) / 2, 0, right - left, -1, bottom - top, ...plain);
				};
				const [left, right, top, bottom] = [edge.x - edge.w / 2, edge.x + edge.w / 2, edge.z - edge.d / 2, edge.z + edge.d / 2];
				strip(left, top, right, b.top);
				strip(left, b.bottom, right, bottom);
				strip(left, b.top, b.left, b.bottom);
				strip(b.right, b.top, right, b.bottom);
				for (const [x, y] of this.gaps(level)) {
					// Unexplored places are covered instead.
					if (level.unknown.has(`${x},${y}`)) continue;
					const [cx, cz] = placeCentre(kind, x, y);
					if (cx < left || cx > right || cz < top || cz > bottom) continue;
					cap(tops, cx, sea, cz);
					places.push(cx, sea - 0.006, cz, 0, 1, -1, 1, ...plain);
					if (rock) this.cliffs(sides, level, x, y, sea, rock.cuts[0]);
				}
			}
		}
		// The raised places under each picture stand together, so that it is laid on those alone. One across a border is there for both.
		const sorted = [], points = [];
		if (tops.length + sloped.length > 0) for (const picture of tiles.pictures) {
			const [left, top, w, d] = picture.box, from = sorted.length, first = points.length / 3;
			const under = (x, z) => x > left - 0.6 && x < left + w + 0.6 && z > top - 0.6 && z < top + d + 0.6;
			for (const one of tops) if (under(one[0], one[2])) sorted.push(one);
			for (const [x, z, corners] of sloped) if (under(x, z)) for (const part of corners) points.push(part);
			picture.raised = { from, many: sorted.length - from };
			picture.sloped = { first, many: points.length / 3 - first };
		}
		level.tops = instances(gl, this.shapes[`${kind}-top`] ?? this.shapes.flat, sorted.flat(), level.tops);
		level.sloped = surface(gl, points, level.sloped);
		level.strips = instances(gl, this.shapes.flat, strips.flat(), level.strips);
		level.cliffs = instances(gl, this.shapes.flat, sides, level.cliffs);
		level.decked = instances(gl, this.shapes.flat, decked, level.decked);
		level.carried = instances(gl, this.shapes.flat, carried, level.carried);
	}

	/** Adds a high bridge on one place: the road, the edge below it and its pier. */
	bridge(decked, carried, level, [x, y], bridge) {
		const { across, down, rock: { cuts } } = level.tiles, lift = this.liftOf(level, x, y), [deck, edge, pier] = [bridge.deck, bridge.edge, bridge.pier].map(cut => cuts[cut]);
		const under = this.landOf(level, x, y), thick = Math.min(thickness(bridge), lift - under), part = ({ left, top, width, height }) => [left, top, width, height];
		decked.push(bridge.x, lift, bridge.z, 0, deck.width * across / UNIT, 1, deck.height * down / UNIT, 0, ...part(deck));
		for (const [px, pz, long, angle] of edgesOf(bridge)) carried.push(px, lift - thick, pz, 0, long, thick, angle, 0, ...part(edge));
		if (pier) for (const [px, pz, long, angle] of pierOf(bridge)) carried.push(px, under, pz, 0, long, lift - thick - under, angle, 0, ...part(pier));
	}

	/** The ground of a place with a slope, as triangles: three numbers for each corner. */
	surface(level, x, y) {
		const found = [];
		for (const [px, pz] of pieces(outline(this.kind), ...placeCentre(this.kind, x, y))) found.push(px, this.landAt(level, x, y, px, pz), pz);
		return found;
	}

	/** How high the lowest ground of a place is. */
	lowest(level, x, y, lift) {
		if (this.laid(level) && level.bridges.has(`${x},${y}`)) lift = this.landOf(level, x, y);
		if (!this.laid(level) || !level.slopes.has(`${x},${y}`)) return lift;
		return this.surface(level, x, y).reduce((low, part, i) => i % 3 === 1 ? Math.min(low, part) : low, lift);
	}

	/** Smoke starts as much higher as the ground under what it rises from. A puff is twelve numbers: where it rises from, how high over that it starts, and more. */
	liftSmoke(level) {
		const { tiles } = level;
		if (!tiles?.over?.plumes.length || !level.rise && !tiles.smoke) return;
		tiles.smoke ??= tiles.over.plumes;
		tiles.found = null;
		tiles.over.plumes = tiles.smoke.map((part, i) => i % 12 === 2 ? part + this.liftAt(level, ...tiles.over.feet?.get(i - 2) ?? [tiles.smoke[i - 2], tiles.smoke[i - 1]]) : part);
	}

	/** The places inside a level's land, and just past it, that the map leaves empty. */
	*gaps(level) {
		const corners = [level.land.left - 1, level.land.right + 1].flatMap(x => [level.land.top - 1, level.land.bottom + 1].map(z => placeAt(this.kind, x, z)));
		const span = axis => [Math.min(...corners.map(at => at[axis])), Math.max(...corners.map(at => at[axis]))];
		const [[left, right], [bottom, top]] = [span(0), span(1)];
		for (let y = bottom; y <= top; y++) {
			for (let x = left; x <= right; x++) {
				const [cx, cz] = placeCentre(this.kind, x, y);
				if (cx > level.land.left - 1 && cx < level.land.right + 1 && cz > level.land.top - 1 && cz < level.land.bottom + 1 && !level.found.has(`${x},${y}`)) yield [x, y];
			}
		}
	}

	/** Adds the sides of a place that are over lower ground beside it. */
	cliffs(sides, level, x, y, lift, cut) {
		for (const { angle, foot: [fx, fz], beside: [bx, by] } of this.around(x, y)) {
			// Explored land goes on where the character has not been.
			if (level.found.has(`${x},${y}`) && level.unknown.has(`${bx},${by}`)) continue;
			const under = this.landOf(level, bx, by), long = this.six ? 0.5 : 1, fall = level.tiles.rock.falls.get(`${x},${y},${bx},${by}`);
			const strip = fall ? [fall.left, fall.top, fall.width, -fall.frames] : [cut.left, cut.top, cut.width, cut.height];
			if (!level.slopes.has(`${x},${y}`) && !level.slopes.has(`${bx},${by}`)) {
				if (under < lift) sides.push(fx, under, fz, 0, long, lift - under, angle, 0, ...strip);
				continue;
			}
			// Beside a road that climbs, the two grounds come together, so the side is drawn in parts that get lower.
			const ends = sideParts([fx, fz], [-Math.sin(angle), Math.cos(angle)], long, this.six > 0)
				.map(([px, pz]) => [px, pz, this.landAt(level, bx, by, px, pz), this.landAt(level, x, y, px, pz)]);
			for (let i = 1; i < ends.length; i++) {
				const [[ax, az, low, high], [ex, ez, nextLow, nextHigh]] = [ends[i - 1], ends[i]], [here, next] = [Math.max(0, high - low), Math.max(0, nextHigh - nextLow)];
				if (here + next > 0.002) sides.push((ax + ex) / 2, low, (az + ez) / 2, nextLow - low, long / (ends.length - 1), here, angle, next - here, ...strip);
			}
		}
	}

	/** The sides of a place: which way each faces, its middle, and the place beside it. */
	*around(x, y) {
		const { kind } = this, [cx, cz] = placeCentre(kind, x, y), out = this.six ? HEX / 2 : 0.5;
		for (const side of this.six ? kind === 'hex' ? ['n', 'ne', 'se', 's', 'sw', 'nw'] : ['e', 'se', 'sw', 'w', 'nw', 'ne'] : ['n', 'e', 's', 'w']) {
			const angle = sideAngle(kind, side), [dx, dz] = [out * Math.cos(angle), out * Math.sin(angle)];
			yield { angle, foot: [cx + dx, cz + dz], beside: placeAt(kind, cx + 2 * dx, cz + 2 * dz) };
		}
	}

	/** How high the cover over an unexplored place is: as high as the highest explored place beside it, so that no hill seems to end there. */
	liftBeside(level, x, y) {
		let lift = 0;
		if (level.rise) for (const { beside: [bx, by] } of this.around(x, y)) if (level.found.has(`${bx},${by}`)) lift = Math.max(lift, this.liftOf(level, bx, by));
		return lift;
	}


	/** The tone of the place a room stands on, when the map gives it one. */
	toneUnder(level, room) {
		const at = level.found.get(placeAt(this.kind, room.cx, room.cz).join());
		return at === undefined ? null : level.cells.palette[level.cells.cells[at + 2]].token;
	}

	/** Reads the pictures of the rooms the map gives no colour, those of the level on show first, and colours the rooms by them. */
	async readPictures() {
		const on = this.chosen.level, wanted = this.wantedPictures = [...new Set(this.levels.toSorted((a, b) => Math.abs(a.level - on) - Math.abs(b.level - on))
			.flatMap(level => level.rooms.map(room => room.picture)).filter(url => url && !pictureColours.has(url)))];
		const read = async () => {
			while (wanted.length > 0 && wanted === this.wantedPictures && !this.off.signal.aborted) {
				const url = wanted.shift();
				pictureColours.set(url, await colourOf(url));
				if (pictureColours.get(url) && !this.off.signal.aborted) this.recolour(url);
			}
		};
		await Promise.all(Array.from({ length: PICTURES }, read));
	}

	recolour(url) {
		if (!this.tones) return;
		for (const level of this.levels) if (level.rooms.some(room => room.picture === url)) this.buildLevel(level);
		this.draw();
	}

	/** How wide and deep a room is drawn: a little less than its place, so rooms side by side stand apart. */
	fit(room) {
		return this.six ? [0.76, 0.76] : [Math.max(0.1, room.sx - 0.24), Math.max(0.1, room.sz - 0.24)];
	}

	/** An edge that is not open: a wall along it, a broken one where it is locked, a chevron out of it when one-way. */
	wall(boxes, level, { x, y, side, kind: sort }) {
		const { kind } = this, angle = sideAngle(kind, side);
		if (angle === null) return;
		const [px, pz] = placeCentre(kind, x, y), out = kind === 'hex' || kind === 'pointy-hex' ? HEX / 2 : 0.5;
		const long = kind === 'hex' || kind === 'pointy-hex' ? 0.5 : 1;
		const [dx, dz] = [Math.cos(angle), Math.sin(angle)];
		// Where the ground is higher on one side, it goes up from the lower to over the higher.
		const [near, far] = [this.liftOf(level, x, y), this.liftAt(level, px + 2 * out * dx, pz + 2 * out * dz)], low = Math.min(near, far), step = Math.abs(near - far);
		// `along` runs beside the edge, `across` out of the place.
		const piece = (along, across, length, width, turn, tall, colour) => boxes.push(px + dx * (out + across) - dz * along, tall === WALL ? low : near, pz + dz * (out + across) + dx * along,
			angle + Math.PI / 2 + turn, length, tall === WALL ? tall + step : tall, width, 0, ...colour, 1);
		if (sort === 'wall') piece(0, 0, long + 0.06, 0.06, 0, WALL, this.colour('color-mix(in srgb, var(--text) 42%, var(--surface-2))'));
		else if (sort === 'door') piece(0, 0, 0.8 * long, 0.08, 0, WALL * 0.9, this.colour('color-mix(in srgb, var(--accent) 45%, var(--surface-2))'));
		else if (sort === 'lock') for (const along of [-0.34, 0, 0.34]) piece(along * long, 0, 0.2 * long, 0.06, 0, WALL, this.colour('var(--accent)'));
		else for (const flip of [-1, 1]) piece(flip * 0.07, -0.04, 0.24, 0.06, flip * 0.8, 0.05, this.colour('var(--text-dim)'));
	}

	/** Everything that joins rooms and levels: exits, ways, the route and the pin. */
	buildJoins() {
		if (!this.scene || !this.tones) return;
		const beams = [];
		// `shown` is how much of it shows, `behind` how much of that where something stands in front of it.
		const beam = (a, b, width, colour, shown = 1, behind = BEHIND) => beams.push(...a, width, ...b, behind, ...colour, shown);
		const [plain, accent, dim] = ['color-mix(in srgb, var(--text) 45%, var(--surface))', 'var(--accent)', 'var(--text-faint)'].map(css => this.colour(css));
		// A line between two levels is as transparent as the more transparent of them. The slanted view hides lines to levels it hides.
		const between = (...levels) => {
			const faintest = Math.min(...levels.map(level => this.alpha(level)));
			return this.slanted && faintest === 0 ? 0 : Math.max(0.2, faintest);
		};
		const chevron = (a, b, colour, shown, behind) => {
			const d = [0, 1, 2].map(i => b[i] - a[i]), length = Math.hypot(...d), size = Math.min(1, length / 0.45);
			if (length < 0.1) return;
			const n = d.map(part => part / length), tip = a.map((part, i) => part + d[i] * 0.5 + n[i] * 0.08 * size);
			const across = Math.hypot(n[0], n[2]) < 0.05 ? [1, 0, 0] : [-n[2], 0, n[0]];
			for (const side of [-1, 1]) beam(tip, tip.map((part, i) => part - n[i] * 0.16 * size + across[i] * 0.12 * size * side), 0.05, colour, shown, behind);
		};
		const lit = new Set(this.chosen.route.map(([a, b]) => `${a}>${b}`));
		for (const { a, b, both, over } of this.scene.exits) {
			const [from, to] = [this.byRoom.get(a), this.byRoom.get(b)];
			if (!from || !to) continue;
			const path = over ? this.arch(from, to) : this.span(this.stop(from), this.stop(to));
			if (!path) continue;
			const on = lit.has(`${a}>${b}`) || lit.has(`${b}>${a}`);
			// On tile pictures the roads show the way.
			if (!on && from.level === to.level && this.pictured(from.level, from.room) && this.pictured(to.level, to.room)) continue;
			const look = on ? [accent, 1, LIT_BEHIND] : [plain, between(from.level, to.level)];
			for (let i = 1; i < path.length; i++) beam(path[i - 1], path[i], on ? 0.1 : 0.05, ...look);
			// An arch's pieces are short, so its chevron lies along the middle three.
			const middle = path.length / 2, each = over ? 1 : 0;
			if (!both) chevron(path[middle - 1 - each], path[middle + each], ...look);
		}
		for (const level of this.levels) {
			for (const { x, y, tx, ty, tz, kind } of level.cells?.links ?? []) {
				const other = this.levels.find(entry => entry.level === tz);
				if (!other) continue;
				const ends = this.span(this.stop({ place: [x, y], level }), this.stop({ place: [tx, ty], level: other }));
				if (ends) beam(...ends, kind ? 0.04 : 0.055, kind === 'lock' ? accent : kind === 'wall' ? dim : plain, between(level, other));
			}
		}
		const pin = this.pinned();
		if (pin && !this.tools?.marker) beam(pin.foot, pin.head, 0.05, accent);
		this.joins = instances(this.gl, this.shapes.tube, beams, this.joins);
	}

	/**
	 * What a way ends at: the middle of a room or of a place, and half its size each way.
	 * @param {{ room?: any, place?: number[], level: any }} end
	 */
	stop({ room, place, level }) {
		const [mx, mz] = place ? placeCentre(this.kind, ...place) : [room.cx, room.cz], y = this.height(level.index) + this.liftAt(level, mx, mz);
		if (room && !this.pictured(level, room)) {
			const [w, d] = this.fit(room);
			return { at: [room.cx, y + ROOM / 2, room.cz], half: [w / 2, ROOM / 2, d / 2], round: roundness(w, d), six: this.six };
		}
		// Places that touch are joined from middle to middle, just over the ground; a graph's stand apart, as rooms do.
		return this.kind === 'graph'
			? { at: [mx, y - this.thick / 2, mz], half: [GRAPH / 2, this.thick / 2, GRAPH / 2], round: roundness(GRAPH, GRAPH) }
			: { at: [mx, y + 0.03, mz], half: [0, 0, 0] };
	}

	/** Where the way between two of them shows: from the side, top or bottom of the one to that of the other. */
	span(from, to) {
		const way = to.at.map((part, i) => part - from.at[i]);
		const [start, stop] = [leaves(from.half, way, from.round, from.six), 1 - leaves(to.half, way, to.round, to.six)];
		return start < stop ? [start, stop].map(t => from.at.map((part, i) => part + way[i] * t)) : null;
	}

	/** A way over the rooms between two others, from roof to roof. An even number of points, so its middle is a stretch. */
	arch(from, to) {
		const [a, b] = [from, to].map(({ room, level }) => [room.cx, this.height(level.index) + this.liftAt(level, room.cx, room.cz) + ROOM, room.cz]);
		const rise = clamp(Math.hypot(b[0] - a[0], b[2] - a[2]) * 0.3, 0.6, 2.4);
		return Array.from({ length: 16 }, (_, i) => i / 15).map(t => a.map((part, axis) => part + (b[axis] - part) * t + (axis === 1 ? 4 * rise * t * (1 - t) : 0)));
	}

	/** Where a room or a place stands on its level: its centre, its width and depth, and how round its corners are. */
	footprint({ level, room, place }) {
		if (room && this.pictured(level, room)) return { cx: room.cx, cz: room.cz, size: [1, 1], round: 0 };
		if (room) return { cx: room.cx, cz: room.cz, size: this.fit(room), round: 0.25 };
		const [cx, cz] = placeCentre(this.kind, place.x, place.y);
		return this.kind === 'graph' ? { cx, cz, size: [GRAPH, GRAPH], round: 0.25 } : { cx, cz, size: [1, 1], round: 0 };
	}

	/** What is chosen and what is under the pointer, marked on their levels. */
	buildMarks() {
		if (!this.scene || !this.tones) return;
		const marks = this.levels.map(() => []), line = this.colour('color-mix(in srgb, var(--accent) 82%, var(--text))');
		const add = ({ level, room, place }, chosen) => {
			const { cx, cz, size, round } = this.footprint({ level, room, place }), lift = this.liftAt(level, cx, cz);
			const shape = [...size, Math.min(0.1, round * Math.min(...size))], list = marks[level.index];
			if (chosen) list.push(cx, lift + 0.008, cz, 0, ...shape, GLOW, ...this.colour('var(--accent)'), 0.45);
			list.push(cx, lift + (room && !this.pictured(level, room) ? ROOM + 0.004 : 0.01), cz, 0, ...shape, chosen ? OUTLINE : UNDER, ...line, chosen ? 1 : 0.8);
		};
		const { room, place } = this.chosen, found = room ? this.byRoom.get(room) : place && { place, level: this.levels[this.indexOf(place.level)] };
		if (found?.level) add(found, true);
		if (this.hovered) add(this.hovered.found, false);
		for (const level of this.levels) level.marks = instances(this.gl, this.shapes.flat, marks[level.index], level.marks);
	}

	/**
	 * Puts the marker over the reader's own room: the turning crystal, or their own picture. It stands over the drawing, so
	 * nothing in front of the room hides it. Gives where its top is on the screen; null when there is none to show.
	 */
	placeMarker(m) {
		const pin = this.pinned(), foot = pin && this.tools?.marker && !this.behind(pin.level, pin.foot) && this.project(m, ...pin.foot);
		if (!foot) {
			if (this.marker) this.marker.element.hidden = true;
			return null;
		}
		if (!this.marker) {
			const element = document.createElement('span');
			element.className = 'm3d-marker';
			this.marker = { element, picture: this.tools.marker(element, () => this.draw()) };
		}
		const { element, picture } = this.marker, { right } = this.axes();
		// One that is being taken away with the labels of another map goes back over this one.
		if (element.parentNode !== this.overlay) this.overlay.append(element);
		const beside = this.project(m, ...pin.foot.map((part, i) => part + right[i])), place = beside ? Math.round(Math.hypot(beside[0] - foot[0], beside[1] - foot[1])) : 0;
		if (this.marker.of !== this.scene.marker || this.marker.place !== place) {
			Object.assign(this.marker, { of: this.scene.marker, place });
			picture.show(this.scene.marker ?? null, place);
		}
		element.hidden = false;
		element.style.transform = `translate(${foot[0].toFixed(1)}px, ${foot[1].toFixed(1)}px)`;
		return [foot[0], foot[1] - picture.top - 4];
	}

	/** The pin over the reader's own room, taller the further off the map is seen from. Its foot is where the marker stands, and a view without the marker draws it as a post. */
	pinned() {
		const found = this.byRoom?.get(this.scene.here ?? this.scene.hereRegion);
		if (!found || this.alpha(found.level) === 0) return null;
		const y = this.height(found.level.index) + this.liftAt(found.level, found.room.cx, found.room.cz) + (this.pictured(found.level, found.room) ? 0 : ROOM);
		return { ...found, foot: [found.room.cx, y, found.room.cz], head: [found.room.cx, y + clamp(this.camera.far * 0.045, 0.4, 1.6), found.room.cz] };
	}

	/** Where an icon is on the sheet, drawing it there the first time: null for none. */
	icon({ svg, glyph }) {
		const key = svg ?? glyph;
		if (!key) return null;
		if (!this.icons.has(key)) {
			const slot = this.icons.size;
			if (slot >= 256) return null;
			const [x, y] = [slot % 16 * 64, Math.floor(slot / 16) * 64], pen = this.sheet.getContext('2d');
			this.icons.set(key, [x / 1024, y / 1024, 1 / 16, 1 / 16]);
			if (glyph) {
				Object.assign(pen, { fillStyle: '#fff', textAlign: 'center', textBaseline: 'middle', font: `600 44px ${getComputedStyle(this.host).fontFamily}` });
				pen.fillText(glyph, x + 32, y + 34, 60);
				this.stale = true;
			}
			else {
				const image = new Image(64, 64);
				image.onload = () => {
					pen.drawImage(image, x + 2, y + 2, 60, 60);
					this.stale = true;
					this.draw();
				};
				image.src = `data:image/svg+xml,${encodeURIComponent(`<svg xmlns="http://www.w3.org/2000/svg" width="64" height="64" viewBox="0 0 24 24" fill="#fff">${svg}</svg>`)}`;
			}
		}
		return this.icons.get(key);
	}

	upload() {
		const gl = this.gl;
		this.stale = false;
		gl.bindTexture(gl.TEXTURE_2D, this.sheetTexture);
		gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, this.sheet);
		gl.generateMipmap(gl.TEXTURE_2D);
		gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
	}

	/** The picture a graph map stands on. One its server will not lend to a drawing leaves the rooms on plain ground. */
	loadPicture() {
		const picture = this.scene.picture;
		if (this.pictureUrl === picture?.url) return;
		this.pictureUrl = picture?.url;
		this.pictureTexture = null;
		if (!picture?.url) return;
		const image = new Image();
		image.crossOrigin = 'anonymous';
		image.onload = () => {
			if (this.pictureUrl !== picture.url || this.off.signal.aborted) return;
			const gl = this.gl;
			this.pictureTexture = gl.createTexture();
			gl.bindTexture(gl.TEXTURE_2D, this.pictureTexture);
			gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, true);
			gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, gl.RGBA, gl.UNSIGNED_BYTE, image);
			gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
			gl.generateMipmap(gl.TEXTURE_2D);
			this.draw();
		};
		image.src = picture.url;
	}

	// ── Drawing ─────────────────────────────────────────────────────────────────────────────────────────────────

	/** Asks for a frame. While the drawing is out of sight there is none; it is asked for again once it comes into view. */
	draw() {
		if (this.frame || this.off.signal.aborted || this.watch?.seen === false) return;
		this.frame = requestAnimationFrame(() => {
			this.frame = 0;
			this.render();
		});
	}

	render() {
		const { gl, canvas } = this;
		if (!this.scene || !this.tones || gl.isContextLost()) return;
		const sharp = Math.min(devicePixelRatio || 1, 2);
		const [width, height] = [Math.round(canvas.clientWidth * sharp), Math.round(canvas.clientHeight * sharp)];
		if (width === 0 || height === 0) return;
		if (canvas.width !== width || canvas.height !== height) Object.assign(canvas, { width, height });
		if (this.stale) this.upload();
		const m = this.matrix(), { thick } = this;
		this.look(m);
		const light = this.dyeSeen(), shines = light !== null && (light.glow > 0 || light.blur > 0);
		const chosen = this.levels.find(level => level.index === this.indexOf(this.chosen.level)), tint = chosen && this.laid(chosen) && chosen.tiles.over?.tint || [1, 1, 1];
		// Made the first time a palette glows or blurs; null where the browser cannot.
		if (shines) this.lit ??= this.lit === undefined ? this.tools.stage(gl, { solid: true }) : null;
		if (shines && this.lit) this.lit.begin(width, height);
		else gl.bindFramebuffer(gl.FRAMEBUFFER, null);
		gl.viewport(0, 0, width, height);
		// Past the edge of a slanted map lies the sky, as dark as the land, or the set's own colour, unless the page shows a backdrop there.
		if (light && this.slanted && !chosen?.tiles?.over?.backdrop) {
			const [red, green, blue] = past(chosen?.tiles?.beyond ?? null, light).map((part, i) => part * tint[i]);
			gl.clearColor(red, green, blue, 1);
		} else gl.clearColor(0, 0, 0, 0);
		gl.colorMask(true, true, true, true);
		gl.depthMask(true);
		gl.clear(gl.COLOR_BUFFER_BIT | gl.DEPTH_BUFFER_BIT);
		gl.enable(gl.DEPTH_TEST);
		gl.depthFunc(gl.LEQUAL);
		gl.enable(gl.BLEND);
		gl.blendFunc(gl.ONE, gl.ONE_MINUS_SRC_ALPHA);
		if (this.pictureTexture) {
			const p = this.use('picture', m);
			gl.uniform1f(p.y, -0.01);
			gl.uniform2f(p.size, this.scene.picture.w / UNIT, this.scene.picture.h / UNIT);
			gl.bindTexture(gl.TEXTURE_2D, this.pictureTexture);
			gl.bindVertexArray(this.shapes.flat.bare);
			gl.drawArrays(gl.TRIANGLES, 0, this.shapes.flat.count);
		}
		const solid = this.levels.filter(level => level.viewed && this.alpha(level) > 0.995), faint = this.levels.filter(level => level.viewed && !solid.includes(level));
		for (const level of solid) this.renderLevel(level, m, thick, 1);
		// Lowest first: the camera is always above, so what is behind is drawn before what it is seen through.
		for (const level of faint) this.renderLevel(level, m, thick, this.alpha(level));
		this.renderJoins(m);
		// The sheets are glass: over everything drawn, hiding none of it.
		const p = this.use('prism', m);
		gl.depthMask(false);
		for (const level of this.levels) {
			gl.uniform1f(p.y, this.height(level.index));
			gl.uniform1f(p.alpha, this.alpha(level));
			this.paint(level.sheet);
		}
		gl.depthMask(true);
		if (shines && this.lit) this.lit.end(light, Math.min(90, 0.9 * height / this.across()));
		this.renderLabels(m);
		this.renderPlane(m);
		this.ask();
	}

	/**
	 * Lays what other plugins draw on the ground of the level on show. The transform of its element is the whole way from a point of that ground to the
	 * screen, so the browser itself draws it as it is seen from here, and finds what is under the pointer.
	 */
	renderPlane(m) {
		const { plane, canvas } = this, level = this.levels[this.indexOf(this.chosen.level)];
		if (!plane?.firstElementChild || !level) return;
		const [w, h] = [canvas.clientWidth, canvas.clientHeight], [left, top] = [this.box.left * UNIT, this.box.top * UNIT];
		// A row of the matrix for each of the screen's ways: to the right, down, and towards the reader.
		const rows = [0, 1, 2, 3].map(column => [w / 2 * (m[4 * column] + m[4 * column + 3]), h / 2 * (m[4 * column + 3] - m[4 * column + 1]), -1000 * m[4 * column + 2], m[4 * column + 3]]);
		const [east, up, south, from] = rows, ground = this.height(level.index), one = 1 / UNIT;
		const corner = from.map((part, i) => part + east[i] * this.box.left + south[i] * this.box.top + up[i] * ground);
		const { right, ahead } = this.axes(), lean = this.lean(), flat = (/** @type {number[]} */ of, way = 1) => [of[0] * way, of[2] * way, of[1] * way, 0];
		const matrix = parts => `matrix3d(${parts.map(part => part.toFixed(7)).join()})`;
		plane.style.transform = matrix([...east.map(part => part * one), ...south.map(part => part * one), ...up.map(part => part * one), ...corner]);
		for (const [name, value] of [['left', left], ['top', top], ['unit', '1px'], ['stand', matrix([...flat(right), ...flat(lean, -1), ...flat(ahead, -1), 0, 0, 0, 1])], ['near', (UNIT * this.across() / h).toFixed(3)]]) plane.style.setProperty(`--map-${name}`, value);
		const eye = this.eye();
		for (const thing of plane.querySelectorAll('[data-map-x][data-map-y]')) {
			const [x, z] = [Number(thing.dataset.mapX) / UNIT, Number(thing.dataset.mapY) / UNIT], lift = this.liftAt(level, x, z), high = `${(lift * UNIT).toFixed(1)}px`;
			if (thing.style.getPropertyValue('--map-lift') !== high) thing.style.setProperty('--map-lift', high);
			const behind = level.barriers?.length > 0 && hides(level.barriers, [eye[0], eye[1] - ground, eye[2]], [x, lift + TALL / 2, z]);
			if (behind !== 'mapBehind' in thing.dataset) thing.toggleAttribute('data-map-behind', behind);
		}
	}

	/** How many places high the view is, about its middle. */
	across() { return 2 * this.camera.far * Math.tan(FOV / 2); }

	/** Asks for larger pictures once the ones there are would be stretched. */
	ask() {
		if (!this.tools || !this.levels.some(level => this.laid(level))) return;
		const wanted = 0.8 * this.canvas.height / this.across(), detail = DETAILS.find(size => size >= wanted) ?? DETAILS.at(-1);
		if (detail === this.detail) return;
		this.detail = detail;
		clearTimeout(this.asking);
		this.asking = setTimeout(() => void this.dotnet.invokeMethodAsync('Detail', detail), 300);
	}

	/** Whether any of a box of ground, in cells, is in view, with the land on it that is up to `up` higher. */
	inView(y, [x, z, w, d], up = 0) { return this.sees(x + w / 2, y, z + d / 2, w / 2, d / 2, up); }

	/** Whether any of the tops of walls that a ground picture has are in view: they are higher than the ground, and lean. */
	topsInView(y, lifts, { box: [x, z, w, d], tops }, walls) {
		if (!walls || !tops?.length) return false;
		const [east, up, south] = this.lean().map(part => part * walls.tall);
		return [0, ...lifts].some(lift => this.inView(y + lift + up, [x + east, z + south, w, d]));
	}

	/** Finds what is in view: which levels are `viewed`, with all that stands on them and is in the air over them, and what of their pictures and effects is. */
	look(m) {
		this.sees = seeing(m);
		for (const level of this.levels) {
			const { tiles } = level, box = level.extent ?? this.box, y = this.height(level.index), top = level.lifts?.[0] ?? 0, shown = this.laid(level) ? tiles : null, over = shown?.over ?? null;
			level.viewed = this.alpha(level) > 0;
			if (!level.viewed) continue;
			const larger = over ? this.tools.strewn(this.airspace(level).reach) : 1, tall = Math.max(shown?.tall ?? ROOM + WALL, level.barriers?.length > 0 ? TALL : 0), { around, up: high } = this.tools?.reaches(over, larger) ?? { around: 0, up: 0 };
			const air = Math.max(high / 16, ...(over?.flocks ?? []).map(one => 2 * one.height));
			// What stands at the edge of the land leans or sways past it, and smoke drifts.
			const past = 1 + tall + around / 16;
			// Only a plugin's script knows how far it draws.
			level.viewed = over?.scripts.length > 0 || this.sees((box.left + box.right) / 2, y - this.thick, (box.top + box.bottom) / 2, (box.right - box.left) / 2 + past, (box.bottom - box.top) / 2 + past, this.thick + top + past + air);
			if (!shown || !level.viewed) continue;
			const from = [...m, y, top, larger];
			if (shown.found?.from.every((part, i) => part === from[i])) continue;
			// A place is told in sixteenths of a cell.
			const shows = (px, pz, around, up) => this.sees(px / 16, y, pz / 16, around / 16, around / 16, top + up / 16);
			shown.found = { from, over: this.tools.sighted(over, shows, larger), moves: this.moving(shown).some(([x, z]) => this.sees(x, y, z, 1 + tall, 1 + tall, top + tall)) };
		}
	}

	/** How far the largest thing on a level reaches from where it stands, in cells, up or to a side. */
	tallest({ standing, across, down }, { things, solid, walls }) {
		let most = Math.max(ROOM + WALL, walls?.tall ?? 0);
		for (const { width, height } of standing?.cuts ?? []) most = Math.max(most, width * across / UNIT, height * down / UNIT);
		// The parts of a building may be further out than one picture is large.
		for (const thing of things) most = Math.max(most, Math.abs(thing[12]) + thing[4], thing[13] + thing[5], Math.abs(thing[14]));
		for (const { parts } of solid) for (const part of parts) most = Math.max(most, part[1] + part[5]);
		return most;
	}

	/** Where on a level the things stand that have more than one frame, and where water falls. */
	moving(tiles) {
		return tiles.movers ??= [
			...tiles.things.filter(thing => thing[6] > 1).map(thing => [thing[0], thing[2]]),
			...tiles.solid.flatMap(({ parts, feet }) => feet.filter((_, i) => parts[i][6] > 1).map(([, x, z]) => [x, z])),
			...tiles.blocks.filter(({ moves }) => moves).flatMap(({ at }) => at.map(([x, , z]) => [x, z])),
			...[...tiles.rock?.falls.keys() ?? []].map(key => { const [x, y] = key.split(',').map(Number); return placeCentre(this.kind, x, y); }),
		];
	}

	/** The dyed picture with most of a level's land in it: one past the land's sides may hold nothing but the top of a tree. */
	fullest({ box, tiles }) {
		if (!box) return undefined;
		const land = ({ box: [x, z, w, d] }) => Math.max(0, Math.min(x + w, box.right) - Math.max(x, box.left)) * Math.max(0, Math.min(z + d, box.bottom) - Math.max(z, box.top));
		return tiles.pictures.reduce((most, one) => one.cloth && land(one) > (most ? land(most) : 0) ? one : most, null)?.cloth;
	}

	/** Colours the tile pictures in view for the frame and the palette they are at, and gives each level the light to draw it in. Gives the light of the level chosen, or of another when that is plain; null when none are shown. */
	dyeSeen() {
		// Pictures wait for those of their palette's kind when a level gets another set.
		const shown = this.levels.filter(level => this.laid(level) && this.alpha(level) > 0 && this.shades.get(level.level)?.smoothed === level.tiles.smooth);
		if (shown.length === 0) return null;
		const { gl, tools } = this, now = performance.now();
		let airs = false, bolt = Infinity, next = Infinity, fading = false;
		for (const { level, index, tiles, lifts, viewed } of shown) {
			const shade = this.shades.get(level), part = this.faded(shade, now), dyer = this.dyer(shade.smoothed);
			const step = this.quiet ? 0 : shade.smoothed ? Math.floor(now / tools.MELT_MS * 6) / 6 : Math.floor(now / tools.FRAME_MS), first = Math.floor(step), melt = step - first;
			const fade = Math.round(part * 12) / 12, colours = `${shade.number}:${fade}`;
			let moves = false;
			fading ||= part < 1;
			tiles.step = { first, melt };
			tiles.light = tools.lightBetween(shade.lightBefore, shade.light, part);
			if (!viewed) continue;
			airs ||= tools.drifts(tiles.light);
			const y = this.height(index), corner = frame => [frame % 2 * tiles.side, (frame >> 1) * tiles.side];
			for (const picture of tiles.pictures) {
				picture.seen = this.inView(y, picture.box, lifts?.[0]) || this.topsInView(y, lifts, picture, tiles.walls);
				if (!picture.seen) continue;
				moves ||= picture.frames > 1;
				const stamp = picture.frames > 1 ? `${colours}:${step}` : colours;
				if (picture.stamp === stamp) continue;
				picture.stamp = stamp;
				this.colourBy(shade);
				picture.cloth ??= dyer.cloth(tiles.side, tiles.side);
				const at = { from: corner(first % picture.frames), next: corner((first + 1) % picture.frames), melt, fade };
				dyer.dye(picture.cloth, picture.sheet, at);
				// Under a light the ground is in the colours lamps give it, where the palette has any.
				if (!picture.near || !(shade.lamps || part < 1)) {
					if (picture.lit) dyer.free(picture.lit);
					picture.lit = null;
					continue;
				}
				picture.lit ??= dyer.cloth(tiles.side, tiles.side);
				dyer.dye(picture.lit, picture.sheet, { ...at, lamps: 1 });
			}
			if (tiles.over) {
				tiles.field ??= tools.fields(gl);
				tiles.field?.show(tiles.over);
				tiles.field?.waver(this.quiet ? 0 : now);
				airs ||= tiles.found.over.stirs;
				if (!this.quiet && tools.flashes(tiles.over)) bolt = Math.min(bolt, Math.max(FLY_MS, tools.lightning(now).next - now));
			}
			if (tiles.air && tiles.air.stamp !== colours) {
				tiles.air.stamp = colours;
				this.colourBy(shade);
				tiles.air.cloth ??= dyer.cut(tiles.air.sheet);
				dyer.dye(tiles.air.cloth, tiles.air.sheet, { fade });
			}
			if (tiles.rock && tiles.rock.stamp !== colours) {
				tiles.rock.stamp = colours;
				this.colourBy(shade);
				tiles.rock.cloth ??= dyer.cut(tiles.rock.sheet);
				dyer.dye(tiles.rock.cloth, tiles.rock.sheet, { fade });
			}
			const { standing } = tiles;
			moves ||= tiles.found.moves;
			if (moves) next = Math.min(next, shade.smoothed ? tools.MELT_MS / 6 : tools.FRAME_MS);
			if (!standing || standing.stamp === colours) continue;
			standing.stamp = colours;
			this.colourBy(shade);
			standing.cloths ??= [0, 1].map(() => dyer.cut(standing.sheet));
			standing.cloths.forEach((cloth, lamps) => dyer.dye(cloth, standing.sheet, { fade, lamps }));
		}
		const at = this.indexOf(this.chosen.level), { light } = (shown.find(level => level.index === at) ?? shown[0]).tiles, flies = Math.min(bolt, this.fly(shown, now));
		if (airs) next = Math.min(next, 90);
		if (fading) this.draw();
		else if (!this.quiet && (next < Infinity || flies < Infinity)) {
			clearTimeout(this.timer);
			this.timer = setTimeout(() => {
				this.timer = 0;
				this.draw();
			}, Math.min(next - now % next, flies));
		}
		return this.light = { ...light, blur: this.slanted ? light.blur : 0 };
	}

	/** Moves on what is in the air over the levels on show. Gives how long until it is to be drawn again, in milliseconds. */
	fly(shown, now) {
		let wait = Infinity;
		const { x, z } = this.camera, reach = Math.max(6, 0.6 * this.across() * Math.max(1, this.aspect));
		for (const level of shown) {
			level.flying = [];
			if (!level.viewed) continue;
			if (!this.quiet && this.alpha(level) >= TRACE && level.tiles.found.over.falls) wait = FLY_MS;
			if (!level.flock || !level.tiles.air || this.quiet || this.alpha(level) < TRACE) continue;
			const b = level.box ?? this.box;
			const view = { left: Math.max(b.left, x - reach), right: Math.min(b.right, x + reach), top: Math.max(b.top, z - reach), bottom: Math.min(b.bottom, z + reach), upright: true };
			if (view.left >= view.right || view.top >= view.bottom) continue;
			level.flying = level.flock.step(now, view);
			wait = Math.min(wait, level.flying.length > 0 ? FLY_MS : Math.max(FLY_MS, level.flock.next - now));
		}
		return wait;
	}

	/** The middle of the air to fill over a level, and how far across it is. A view wider than the land needs drops over the land alone. */
	airspace({ box }) {
		const { camera } = this, b = box ?? this.box, seen = Math.max(6, 1.2 * this.across() * Math.max(1, this.aspect)), land = 1.5 * Math.max(b.right - b.left, b.bottom - b.top);
		return seen < land ? { middle: [camera.x, camera.z], reach: seen } : { middle: [(b.left + b.right) / 2, (b.top + b.bottom) / 2], reach: land };
	}

	/** Rain, snow or whatever falls over a level, behind what stands in front of it. */
	renderParticles(level, m, alpha) {
		const { index, tiles, box } = level;
		if (!this.tools.falls(tiles.over)) return tiles.falling?.rest();
		if (!tiles.field || this.quiet || !tiles.found.over.falls) return;
		const { gl } = this, base = this.height(index), above = this.levels[index + 1], b = box ?? this.box;
		tiles.falling ??= this.tools.particles(gl);
		gl.depthMask(false);
		tiles.falling?.draw(tiles.over, {
			view: m, base, canvas: [this.canvas.width, this.canvas.height], scale: this.canvas.height / (2 * Math.tan(FOV / 2)),
			...this.airspace(level), seen: tiles.found.over,
			room: above ? 0.75 * (this.height(above.index) - base) : Infinity,
			bounds: [b.left, b.top, b.right, b.bottom], round: 1, alpha, smooth: tiles.smooth, light: tiles.light, field: tiles.field, now: performance.now(),
		});
		gl.depthMask(true);
	}

	/** What is in the air over a level, and the shadows of it on the ground. */
	renderFlying(level, m, alpha) {
		if (!level.flying?.length) return;
		const { gl } = this, { tiles } = level, { yaw } = this.camera, across = tiles.across / UNIT, down = tiles.down / UNIT;
		// Under another level there is only so much air.
		const above = this.levels[level.index + 1], room = above ? 0.75 * (this.height(above.index) - this.height(level.index)) : Infinity;
		const size = ({ cut, shows }) => [cut[2] * across * shows, cut[3] * down * shows];
		level.shades = instances(gl, this.shapes.flat, level.flying.filter(one => one.shadow).flatMap(one => {
			const [w, h] = size(one).map(side => side * 0.55);
			return [one.x, this.liftAt(level, one.x, one.y) + 0.006, one.y, 0, w, h * 0.6, 0.3 * Math.min(w, h), SHADOW, 0, 0, 0, 0.32];
		}), level.shades);
		const k = this.use('mark', m);
		gl.uniform1f(k.y, this.height(level.index));
		gl.uniform1f(k.alpha, alpha);
		gl.uniform1f(k.six, 0);
		gl.depthMask(false);
		gl.enable(gl.POLYGON_OFFSET_FILL);
		gl.polygonOffset(-2, -4);
		this.paint(level.shades);
		gl.disable(gl.POLYGON_OFFSET_FILL);
		const [ax, az] = [-Math.sin(yaw), -Math.cos(yaw)], far = one => one.x * ax + one.y * az;
		level.airborne = instances(gl, this.shapes.flat, level.flying.toSorted((a, b) => far(b) - far(a)).flatMap(one => {
			const [w, h] = size(one);
			return [one.x, Math.min(one.height + (level.lifts?.[0] ?? 0), room), one.y, 0, one.west ? -w : w, h, 1, 0, ...one.cut, 0, 0, 0, 0];
		}), level.airborne, 4);
		this.sprites(level, m, alpha, [tiles.air.cloth, tiles.air.cloth], level.airborne);
		gl.depthMask(true);
	}

	/** A level's ground in the pictures of its tile set: whole over the lowest places, and again on each raised one. */
	renderGround(level, m, alpha) {
		if (level.whole !== false) this.layGround(level, m, alpha, 'ground', () => this.gl.drawArrays(this.gl.TRIANGLES, 0, this.shapes.flat.count), this.shapes.flat.bare);
		if (level.tops?.many) this.layGround(level, m, alpha, 'raised', ({ raised }) => paintSome(this.gl, level.tops, raised.from, raised.many), level.tops.array);
		if (level.sloped?.count) {
			// The boxes under other places hide what is behind them. Under a slope the box is lower than the ground.
			this.gl.depthMask(true);
			this.layGround(level, m, alpha, 'raised', ({ sloped }) => this.gl.drawArraysInstanced(this.gl.TRIANGLES, sloped.first, sloped.many, 1), level.sloped.array);
			this.gl.depthMask(false);
		}
		if (level.strips?.many) this.layGround(level, m, alpha, 'raised', () => paintSome(this.gl, level.strips, 0, level.strips.many), level.strips.array);
		if (!level.cliffs?.many || !level.tiles.rock?.cloth) return;
		const { gl, tiles } = { gl: this.gl, tiles: level.tiles }, p = this.use('cliff', m);
		this.airOf(p, tiles);
		gl.uniform1f(p.y, this.height(level.index));
		gl.uniform1f(p.alpha, alpha);
		gl.uniform1f(p.grain, UNIT / tiles.across);
		gl.activeTexture(gl.TEXTURE0);
		gl.bindTexture(gl.TEXTURE_2D, tiles.rock.cloth.texture);
		gl.uniform1f(p.frame, tiles.step.first % 4);
		this.paint(level.cliffs);
		if (!level.decked?.many) return;
		// Ground that is nearer hides a bridge, and it hides what is behind it.
		gl.depthMask(true);
		this.paint(level.carried);
		this.sprites(level, m, alpha, [tiles.rock.cloth, tiles.rock.cloth], level.decked, null, 'deck');
		gl.depthMask(false);
	}

	/** Draws the copies in `array`, or the one shape in it, out of each ground picture in view. */
	layGround(level, m, alpha, name, paint, array) {
		this.grounded(level, this.use(name, m), alpha, picture => {
			this.gl.bindVertexArray(array);
			paint(picture);
		});
	}

	/** The walls between its rooms, which lean as the doors and windows in them do. */
	renderWalls(level, m, alpha) {
		const { gl } = this, { tiles } = level, { walls } = tiles;
		if (!walls || !tiles.standing?.cloths) return;
		const p = this.use('top', m), stale = walls.relieved !== level.relieved;
		gl.uniform3fv(p.up, this.lean());
		this.upright(p);
		gl.uniform1f(p.tall, walls.tall);
		this.grounded(level, p, alpha, picture => {
			if (picture.tops.length === 0) return;
			if (picture.relieved !== level.relieved) picture.walled = instances(gl, this.shapes.flat, picture.tops.flatMap(top => this.byPlace(level, top))
				.flatMap(([x, z, w, d]) => [x, z, w, d, this.wallLift(level, x + w / 2, z + d / 2), 0, 0, 0, 0, 0, 0, 0]), picture.walled);
			// A picture that was out of view is still to be built again.
			picture.relieved = level.relieved;
			this.paint(picture.walled);
		});
		if (stale) walls.painted = instances(gl, this.shapes.flat, [...this.wallSteps(level), ...walls.sides.flatMap(({ on, into: [dx, dz], shade, cut: [left, top, wide, high] }) => this.byPlace(level, on).flatMap(([x, z, w, d]) => {
			const long = on[2] + on[3], from = (x - on[0] + z - on[1]) / long;
			return [x, z, w, d, walls.tall, shade, this.wallLift(level, x + w / 2 + dx, z + d / 2 + dz), 0, left + from * wide, top, (w + d) / long * wide, high];
		}))], walls.painted);
		walls.relieved = level.relieved;
		this.sprites(level, m, alpha, tiles.standing.cloths, walls.painted, null, 'wall');
	}

	/** Draws something out of each ground picture in view, with the pictures' light. */
	grounded(level, p, alpha, draw) {
		const { gl } = this, { tiles } = level;
		this.airOf(p, tiles);
		gl.uniform1i(p.lit, 1);
		gl.uniform1f(p.y, this.height(level.index));
		gl.uniform1f(p.alpha, alpha);
		gl.uniform1f(p.side, tiles.side);
		gl.uniform1f(p.smoothed, tiles.smooth ? 1 : 0);
		for (const picture of tiles.pictures) {
			const { cloth, lit, box, seen } = picture;
			if (!seen || !cloth) continue;
			gl.uniform4fv(p.box, box);
			gl.uniform1f(p.lamplit, lit ? 1 : 0);
			gl.activeTexture(gl.TEXTURE1);
			gl.bindTexture(gl.TEXTURE_2D, (lit ?? cloth).texture);
			gl.activeTexture(gl.TEXTURE0);
			gl.bindTexture(gl.TEXTURE_2D, cloth.texture);
			draw(picture);
		}
	}

	/** The palette's light, and the level's own, for a shader that draws its pictures. */
	airOf(p, tiles) {
		const { gl, tools } = this, { light } = tiles;
		tools.setAir(gl, p, light, this.quiet ? 0 : performance.now());
		if (tiles.field) tiles.field.set(p, light.haze[2]);
		else tools.bare(gl, p);
	}

	/** What stands on it: the furthest first, so each one's soft edge lies on what is behind it. */
	renderStanding(level, m, alpha) {
		const { gl } = this, { tiles } = level, { yaw } = this.camera;
		if (!tiles.standing?.cloths) return;
		for (const side of tiles.solid) {
			if (side.relieved !== level.relieved) side.made = instances(gl, this.shapes.flat, side.parts.flatMap(([x, up, ...rest], i) => [x, up + this.standsAt(level, ...side.feet[i]), ...rest]), side.made, 8);
			side.relieved = level.relieved;
			this.sprites(level, m, alpha, tiles.standing.cloths, side.made, side);
		}
		for (const one of tiles.blocks) {
			one.shape ??= shape(gl, new Float32Array(one.corners()));
			if (one.relieved !== level.relieved) one.made = instances(gl, one.shape, one.at.flatMap(([x, height, z, ...rest]) => [x, this.standsAt(level, height, x, z), z, ...rest]), one.made);
			one.relieved = level.relieved;
			this.sprites(level, m, alpha, tiles.standing.cloths, one.made, null, 'block');
		}
		if (level.sorted === null || Math.abs(level.sorted - yaw) > 0.02) {
			level.sorted = yaw;
			const [ax, , az] = this.away(), far = thing => thing[0] * ax + thing[2] * az + thing[14] * (thing[15] < 0 ? Math.cos(yaw) : 1);
			level.things = instances(gl, this.shapes.flat, tiles.things.toSorted((a, b) => far(b) - far(a)).flatMap(([x, height, z, ...rest]) => [x, rest.at(-1) === ON_WALL ? this.wallLift(level, x, z - NUDGE) : this.standsAt(level, height, x, z), z, ...rest]), level.things, 4);
		}
		this.sprites(level, m, alpha, tiles.standing.cloths, level.things);
	}

	/** Tells a shader how far along the view a picture that leans is from where it would be upright. From straight above that is no end. */
	upright(p) {
		const { gl } = this, { pitch } = this.camera;
		gl.uniform3fv(p.ahead, this.axes().ahead);
		gl.uniform1f(p.nearer, Math.min(2, Math.sin(Math.min(pitch, LEAN)) / Math.cos(pitch)));
	}

	/** Pictures cut from a sheet, dark and lit, that face the camera, or are on the side of the buildings that is given. */
	sprites({ index, tiles }, m, alpha, cloths, many, side = null, as = 'sprite') {
		const { gl } = this, p = this.use(as, m);
		this.airOf(p, tiles);
		gl.uniform1f(p.y, this.height(index));
		gl.uniform1f(p.alpha, alpha);
		gl.uniform1f(p.smoothed, tiles.smooth ? 1 : 0);
		gl.uniform1f(p.frame, tiles.step.first % 4);
		gl.uniform1f(p.melt, tiles.step.melt);
		const { right, up, shade } = side ?? { right: this.axes().right, up: this.lean(), shade: 1 };
		gl.uniform3fv(p.right, right);
		gl.uniform3fv(p.up, up);
		gl.uniform3fv(p.back, this.away());
		this.upright(p);
		gl.uniform1f(p.solid, side ? 1 : 0);
		gl.uniform1f(p.shade, shade);
		gl.uniform1f(p.turned, this.turned());
		gl.uniform1i(p.picture, 0);
		gl.uniform1i(p.lit, 1);
		cloths.forEach((cloth, unit) => {
			gl.activeTexture(gl.TEXTURE0 + unit);
			gl.bindTexture(gl.TEXTURE_2D, cloth.texture);
		});
		gl.activeTexture(gl.TEXTURE0);
		this.paint(many);
	}

	/** The joins, over every level: first what of them something stands in front of, faintly, then the rest. */
	renderJoins(m) {
		const { gl } = this, p = this.use('beam', m);
		// One side of a bar only, or the far one would show through the near.
		gl.enable(gl.CULL_FACE);
		gl.depthMask(false);
		gl.depthFunc(gl.GREATER);
		gl.uniform1f(p.hidden, 1);
		this.paint(this.joins);
		gl.depthMask(true);
		gl.depthFunc(gl.LEQUAL);
		gl.uniform1f(p.hidden, 0);
		this.paint(this.joins);
		gl.disable(gl.CULL_FACE);
	}

	renderLevel(level, m, thick, alpha) {
		const { gl } = this, y = this.height(level.index);
		const p = this.use('prism', m);
		gl.uniform1f(p.y, y);
		gl.uniform1f(p.thick, thick);
		gl.uniform1f(p.alpha, alpha);
		gl.uniform3fv(p.ink, this.colour('var(--text)'));
		if (alpha < 1) {
			// Its nearest faces first, by depth alone, so the faces behind them do not show through as well.
			gl.colorMask(false, false, false, false);
			for (const part of [level.places, level.deck, level.covers, level.stands, level.boxes, level.plainEdges]) this.paint(part);
			gl.colorMask(true, true, true, true);
		}
		// Under tile pictures the plain ground is further by a hair, most of all the sides seen edge-on, which would show as slivers.
		const cloth = this.laid(level) ? this.fullest(level) : null;
		if (cloth) {
			gl.enable(gl.POLYGON_OFFSET_FILL);
			gl.uniform1i(p.above, 0);
			gl.uniform1f(p.laid, 1);
			gl.bindTexture(gl.TEXTURE_2D, cloth.texture);
		}
		gl.polygonOffset(1, 1);
		this.paint(level.places);
		this.paint(level.deck);
		gl.disable(gl.POLYGON_OFFSET_FILL);
		gl.uniform1f(p.laid, 0);
		for (const part of [level.covers, level.stands, level.boxes, level.plainEdges]) this.paint(part);
		gl.depthMask(false);
		const k = this.use('mark', m);
		gl.uniform1f(k.y, y);
		gl.uniform1f(k.alpha, alpha);
		gl.uniform1f(k.six, this.six);
		gl.uniform3fv(k.ink, this.colour('var(--surface)'));
		// A mark lies on the ground: nearer by a hair, or the two would flicker where the map is far.
		gl.enable(gl.POLYGON_OFFSET_FILL);
		gl.polygonOffset(-1, -2);
		if (this.laid(level)) {
			this.renderGround(level, m, alpha);
			gl.polygonOffset(-2, -4);
			gl.useProgram(k.program);
		}
		this.paint(level.shadows);
		this.paint(level.marks);
		gl.disable(gl.POLYGON_OFFSET_FILL);
		const d = this.use('decal', m);
		gl.uniform1f(d.y, y);
		gl.uniform1f(d.alpha, alpha);
		gl.bindTexture(gl.TEXTURE_2D, this.sheetTexture);
		this.paint(level.decals);
		gl.depthMask(true);
		if (!this.laid(level)) return;
		this.renderWalls(level, m, alpha);
		if (level.edges && level.tiles.step) {
			const cloth = this.stonework(level);
			this.sprites(level, m, alpha, [cloth, cloth], level.edges.made, null, 'block');
		}
		this.renderStanding(level, m, alpha);
		this.renderFlying(level, m, alpha);
		this.renderParticles(level, m, alpha);
	}

	use(name, m) {
		const p = this.programs[name];
		this.gl.useProgram(p.program);
		this.gl.uniformMatrix4fv(p.view, false, m);
		return p;
	}

	paint(part) {
		if (!part?.many) return;
		this.gl.bindVertexArray(part.array);
		this.gl.drawArraysInstanced(this.gl.TRIANGLES, 0, part.count, part.many);
	}

	// ── Labels ──────────────────────────────────────────────────────────────────────────────────────────────────

	/** Where the name of a marked room or place stands: over its middle, clear of its outline however near it is seen from. */
	above(m, { level, room, place }) {
		const { cx, cz, size: [w, d] } = this.footprint({ level, room, place }), y = this.height(level.index) + this.liftAt(level, cx, cz) + (room && !this.pictured(level, room) ? ROOM : 0);
		const middle = this.project(m, cx, y, cz);
		const corners = [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([i, j]) => this.project(m, cx + i * w / 2, y, cz + j * d / 2)).filter(Boolean);
		return middle && [middle[0], Math.min(middle[1], ...corners.map(at => at[1])) - 7];
	}

	/** Whether a room's name would cover the buildings of the rooms south of it, in a drawn town seen from far off. */
	crowded(m, level, { cx, cz }) {
		if (!this.inSight(level).some(other => other.cz > cz && other.cz - cz < 1.5 && Math.abs(other.cx - cx) < 1.5)) return false;
		const [here, south] = [cz, cz + 1].map(z => this.project(m, cx, this.height(level.index), z));
		return here !== null && south !== null && Math.abs(south[1] - here[1]) < NAMED_ROW;
	}

	/** The names over the drawing, most telling first: where you are, what is chosen, the levels, then rooms and places. */
	wanted(m) {
		const list = [], chosen = this.chosen;
		const add = (key, text, look, point, shift = [-0.5, -1]) => point && list.push({ key, text, look, point, shift });
		const hovered = this.hovered;
		if (hovered) add('hover', hovered.text, 'hover', this.above(m, hovered.found));
		const pin = this.pinned();
		const marked = this.placeMarker(m);
		if (pin && !this.behind(pin.level, pin.foot)) add('here', this.strings.here, 'here', marked ?? this.project(m, ...pin.head));
		if (this.levels.length > 1) {
			// Closed up, the names would lie on the ground of wider levels: beside the whole map there is room for the chosen one's.
			const names = this.levels.toSorted((one, other) => Number(other.level === chosen.level) - Number(one.level === chosen.level));
			for (const level of names) {
				if (this.slanted && this.alpha(level) === 0) continue;
				const y = this.height(level.index);
				const ends = this.edges(level).map(([x, z]) => this.project(m, x, y, z)).filter(Boolean);
				const end = ends.reduce((best, at) => !best || at[0] < best[0] ? at : best, null);
				add(`level:${level.level}`, level.name, level.level === chosen.level ? 'level m3d-label--on' : 'level', end && [Math.max(end[0] - 10, 0), end[1]], [-1, -0.5]);
			}
		}
		const near = this.camera.far < 60;
		for (const level of [...this.levels].sort((a, b) => Number(b.level === chosen.level) - Number(a.level === chosen.level))) {
			const front = level.level === chosen.level;
			if (!front && (this.spread_ < 0.3 || !near || this.alpha(level) <= TRACE)) continue;
			const y = this.height(level.index), look = front ? 'place' : 'place m3d-label--back';
			const hidden = point => !front && this.behind(level, point);
			const name = (key, text, on, found, [x, up, z], lift) => add(key, text, on ? `${look} m3d-label--chosen` : look, ...on ? [this.above(m, { level, ...found })] : [this.project(m, x, up, z), [-0.5, lift]]);
			// The name of what is chosen comes first, so no other takes its room.
			const first = (list, on) => list.map(entry => [entry, on(entry)]).sort(([, one], [, other]) => other - one);
			for (const [room, on] of first(this.inSight(level), room => room.id === chosen.room)) {
				if (hidden([room.cx, y + ROOM + this.liftAt(level, room.cx, room.cz), room.cz])) continue;
				const people = this.peopleAt(level, room), text = people ? `${room.name} · ${people}` : room.name;
				if (this.drawnRooms(level) && !on && this.byRoom.get(room.id)?.room !== pin?.room && this.crowded(m, level, room)) continue;
				// The marker stands on the reader's own room, and a room's building behind it, so the name goes below.
				if (this.drawnRooms(level) || marked && this.byRoom.get(room.id)?.room === pin.room) add(room.id, text, on ? `${look} m3d-label--chosen` : look, this.project(m, room.cx, y + ROOM + this.liftAt(level, room.cx, room.cz), room.cz), [-0.5, 0.6]);
				else name(room.id, text, on, { room }, [room.cx, y + ROOM + this.liftAt(level, room.cx, room.cz), room.cz], -1.25);
			}
			for (const [{ x, y: py, text }, on] of first(level.cells?.names ?? [], ({ x, y }) => front && chosen.place?.x === x && chosen.place.y === y)) {
				// From far off, only the name of what is chosen.
				if (!near && !on) break;
				const [cx, cz] = placeCentre(this.kind, x, py), up = y + this.liftAt(level, cx, cz);
				if (hidden([cx, up, cz])) continue;
				name(`${level.level}:${x},${py}`, text, on, { place: { x, y: py } }, [cx, up, cz], -1.1);
			}
		}
		const [w, h] = [this.canvas.clientWidth, this.canvas.clientHeight];
		return list.filter(({ point: [x, y] }) => x > -40 && y > -20 && x < w + 40 && y < h + 20).slice(0, 160);
	}

	renderLabels(m) {
		const wanted = this.wanted(m), used = new Set();
		const boxes = wanted.map(({ key, text, look, point, shift }) => {
			let label = this.labels.get(key);
			if (!label) {
				label = { element: document.createElement('span') };
				this.overlay.append(label.element);
				this.labels.set(key, label);
			}
			if (label.text !== text || label.look !== look) {
				label.element.textContent = text;
				label.element.className = `m3d-label m3d-label--${look}`;
				Object.assign(label, { text, look, w: 0 });
			}
			used.add(key);
			label.element.hidden = false;
			return { label, point, shift };
		});
		// Every size is read before any is moved, so the page is laid out once.
		for (const { label } of boxes) if (!label.w) Object.assign(label, { w: label.element.offsetWidth, h: label.element.offsetHeight });
		const room = this.canvas.clientWidth;
		const placed = boxes.map(({ label, point, shift }) => ({
			label, x: clamp(point[0] + shift[0] * label.w, 0, Math.max(0, room - label.w)), y: point[1] + shift[1] * label.h, w: label.w, h: label.h,
		}));
		uncovered(placed).forEach((clear, i) => {
			const { label, x, y } = placed[i];
			label.element.style.transform = `translate(${x.toFixed(1)}px, ${y.toFixed(1)}px)`;
			label.element.style.visibility = clear ? '' : 'hidden';
		});
		for (const [key, label] of this.labels) {
			if (used.has(key)) continue;
			label.element.remove();
			this.labels.delete(key);
		}
	}

	forgetLabels() {
		this.labels.clear();
		this.overlay.replaceChildren();
	}

	// ── Moving ──────────────────────────────────────────────────────────────────────────────────────────────────

	run(time, step) {
		const turn = this.turn = (this.turn ?? 0) + 1, start = performance.now();
		const tick = now => {
			if (turn !== this.turn || this.off.signal.aborted) return;
			const t = clamp((now - start) / time, 0, 1);
			step(t < 0.5 ? 2 * t * t : 1 - (2 - 2 * t) ** 2 / 2);
			this.render();
			if (t < 1) requestAnimationFrame(tick);
			else this.settle();
		};
		requestAnimationFrame(tick);
	}

	glide(to) {
		const from = { ...this.camera };
		const step = t => {
			for (const key in to) this.camera[key] = mix(from[key], to[key], t);
			this.buildJoins();
		};
		if (this.quiet) {
			step(1);
			this.draw();
			this.settle();
		}
		else this.run(380, step);
	}

	/** The camera moved: remember where, and when only part of the map was read, say which place is now in the middle. */
	settle() {
		this.keep();
		clearTimeout(this.settling);
		if (!this.scene?.clipped) return;
		this.settling = setTimeout(() => {
			const [x, y] = placeAt(this.kind, this.camera.x, this.camera.z);
			void this.dotnet.invokeMethodAsync('Moved', x, y);
		}, 350);
	}

	keep() {
		if (this.scene) left.set(this.scene.id, { camera: { ...this.camera }, spread: this.spread_, clear: this.clear, auto: this.auto, slanted: this.slanted, tiled: this.tiled });
	}

	/** Moves the middle of the view by pixels, along the level it is on. */
	pan(dx, dy) {
		const { right } = this.axes(), { yaw, pitch, far } = this.camera;
		const scale = 2 * far * Math.tan(FOV / 2) / this.canvas.clientHeight, deep = scale / Math.max(0.35, Math.sin(pitch));
		const ahead = [-Math.sin(yaw), -Math.cos(yaw)], loose = Math.max(this.box.right - this.box.left, this.box.bottom - this.box.top) / 2;
		this.camera.x = clamp(this.camera.x - right[0] * dx * scale + ahead[0] * dy * deep, this.box.left - loose, this.box.right + loose);
		this.camera.z = clamp(this.camera.z - right[2] * dx * scale + ahead[1] * dy * deep, this.box.top - loose, this.box.bottom + loose);
	}

	orbit(dx, dy) {
		// The slanted view keeps its slant, so a drag moves the map instead.
		if (this.slanted) {
			this.pan(dx, dy);
			return;
		}
		this.camera.yaw -= dx * 0.008;
		this.camera.pitch = clamp(this.camera.pitch + dy * 0.008, MIN_PITCH, MAX_PITCH);
	}

	/** After a hand moved the camera: it stays where it was put. */
	moved() {
		this.turn = (this.turn ?? 0) + 1;
		this.auto = false;
		this.buildJoins();
		this.draw();
		this.settle();
	}

	listen() {
		const { canvas, off: { signal } } = this, on = (target, type, act, options) => target.addEventListener(type, act, { signal, ...options });
		const at = event => {
			const box = canvas.getBoundingClientRect();
			return [event.clientX - box.left, event.clientY - box.top];
		};
		// What other plugins draw lies over the canvas, in the same stage. A press on it moves the map too, unless they keep it.
		const stage = canvas.parentElement;
		let pressed = null, panned = false;
		on(canvas, 'contextmenu', event => event.preventDefault());
		// The menu comes as the button that moved the map is let go, and nobody asked for one. Those who open menus listen on the document.
		on(window, 'contextmenu', event => {
			if (!panned || !stage.contains(event.target)) return;
			event.preventDefault();
			event.stopImmediatePropagation();
		}, { capture: true });
		on(stage, 'pointerdown', event => {
			const own = event.target === canvas;
			panned = false;
			// Were it captured at once, the click would not reach what was pressed.
			if (own) canvas.setPointerCapture(event.pointerId);
			this.pointers.set(event.pointerId, at(event));
			pressed = this.pointers.size === 1 ? { own, from: at(event), drags: false, pans: event.button === 2 || event.button === 1 || event.shiftKey } : null;
			this.hover(null);
		});
		on(stage, 'pointermove', event => {
			const now = at(event), was = this.pointers.get(event.pointerId);
			if (!was) {
				if (event.pointerType === 'mouse') this.hover(event.target === canvas ? this.under(...now) : null);
				return;
			}
			if (this.pointers.size === 2) {
				const other = [...this.pointers].find(([id]) => id !== event.pointerId)[1];
				const [before, after] = [Math.hypot(was[0] - other[0], was[1] - other[1]), Math.hypot(now[0] - other[0], now[1] - other[1])];
				this.camera.far = this.reach(this.camera.far * before / Math.max(1, after));
				this.pan((now[0] - was[0]) / 2, (now[1] - was[1]) / 2);
				this.pointers.set(event.pointerId, now);
				this.moved();
				return;
			}
			if (!pressed) return;
			if (!pressed.drags && Math.hypot(now[0] - pressed.from[0], now[1] - pressed.from[1]) < 5) return;
			if (!pressed.drags && !pressed.own) canvas.setPointerCapture(event.pointerId);
			pressed.drags = true;
			panned = pressed.pans;
			this.pointers.set(event.pointerId, now);
			(pressed.pans ? this.pan : this.orbit).call(this, now[0] - was[0], now[1] - was[1]);
			this.moved();
		});
		const lift = event => {
			this.pointers.delete(event.pointerId);
			if (event.type === 'pointerup' && pressed?.own && !pressed.drags && event.button === 0) this.pick(this.under(...at(event)));
			pressed = null;
		};
		on(stage, 'pointerup', lift);
		on(stage, 'pointercancel', lift);
		on(stage, 'pointerleave', event => {
			this.hover(null);
			if (!pressed?.own && !pressed?.drags) lift(event);
		});
		// The page keeps its own scrolling: the wheel zooms with Ctrl, as on the flat map, or once the drawing has the focus.
		on(stage, 'wheel', event => {
			if (!event.ctrlKey && document.activeElement !== canvas) return;
			event.preventDefault();
			this.camera.far = this.reach(this.camera.far * Math.exp(clamp(event.deltaY, -80, 80) * 0.0035));
			this.moved();
		}, { passive: false });
		on(canvas, 'keydown', event => this.key(event));
		on(canvas, 'webglcontextlost', event => event.preventDefault());
		on(canvas, 'webglcontextrestored', () => {
			this.prepare();
			this.pictureUrl = undefined;
			for (const level of this.levels) level.places = level.deck = level.covers = level.boxes = level.stands = level.shadows = level.marks = level.decals = level.sheet = level.things = level.shades = level.airborne = level.tops = level.sloped = level.strips = level.edges = level.plainEdges = level.cliffs = level.decked = level.carried = level.tiles = null;
			this.detail = 0;
			if (!this.scene) return;
			this.loadPicture();
			this.build();
			void this.dotnet.invokeMethodAsync('Restored');
		});
		this.watcher = new MutationObserver(() => this.retheme());
		this.watcher.observe(document.documentElement, { attributes: true });
		this.watcher.observe(document.head, { childList: true });
		// What other plugins draw is changed without a word to this view.
		if (this.plane) {
			this.laying = new MutationObserver(() => this.draw());
			this.laying.observe(this.plane, { subtree: true, childList: true, attributes: true, attributeFilter: ['data-map-x', 'data-map-y'] });
		}
		this.sizes = new ResizeObserver(() => {
			if (!this.scene) return;
			this.refit();
			this.draw();
		});
		this.sizes.observe(canvas);
	}

	/** The theme may have changed: read its colours again, once the page has them. */
	retheme() {
		clearTimeout(this.theming);
		this.theming = setTimeout(() => {
			if (!this.scene || this.off.signal.aborted) return;
			const before = [...this.tones ?? []].map(([css, tone]) => [css, tone.join()]);
			this.tones = new Map();
			if (before.some(([css, tone]) => this.colour(css).join() !== tone)) this.build();
		}, 120);
	}

	key(event) {
		const step = 22, [dx, dy] = { ArrowLeft: [step, 0], ArrowRight: [-step, 0], ArrowUp: [0, step], ArrowDown: [0, -step] }[event.key] ?? [0, 0];
		if (event.altKey || event.metaKey || event.ctrlKey) return;
		if (dx || dy) {
			if (event.shiftKey) this.pan(dx, dy);
			else if (this.slanted) this.pan(dx, dy);
			else this.orbit(dx, -dy);
			this.moved();
		}
		else if (event.key === '+' || event.key === '=') this.zoom(1 / 1.25);
		else if (event.key === '-') this.zoom(1.25);
		else if (event.key === 'Home') this.reset();
		else if (event.key === 'PageUp' || event.key === 'PageDown') {
			const next = this.levels[this.indexOf(this.chosen.level) + (event.key === 'PageUp' ? 1 : -1)];
			if (next) void this.dotnet.invokeMethodAsync('Level', next.level);
		}
		else return;
		event.preventDefault();
	}

	hover(found) {
		const key = found && (found.room?.id ?? `${found.level.level}:${found.place.x},${found.place.y}`);
		if (key === (this.hovered?.key ?? null)) return;
		this.canvas.style.cursor = found ? 'pointer' : '';
		if (!found) this.hovered = null;
		else if (found.room) this.hovered = { key, found, text: found.room.name };
		else {
			const named = found.level.cells.names.find(name => name.x === found.place.x && name.y === found.place.y);
			this.hovered = { key, found, text: named?.text ?? found.kind.label };
		}
		this.buildMarks();
		this.draw();
	}

	pick(found) {
		if (found?.room) void this.dotnet.invokeMethodAsync('Room', found.room.id);
		else if (found) void this.dotnet.invokeMethodAsync('Place', found.place.x, found.place.y, found.level.level);
	}
}
