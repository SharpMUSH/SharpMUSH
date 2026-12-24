// The 3D view of the World map: every level of the open map drawn as a slab, one above another, which the reader
// spreads apart or closes up. WebGL2 with no library: a level is one buffer of instanced prisms, and spreading the
// levels only changes where each buffer is drawn. Nothing runs between changes: a frame is drawn when something moved.
//
// Lengths are in cells: a square cell is 1 by 1, x to the east, z to the south, y up. A drawing unit of the flat map
// is 1/96 of a cell.

const HEX = Math.sqrt(3) / 2;
const UNIT = 96;

/** How far a level's top is above the next one's when the levels are closed up. */
export const STEP = 0.5;

/** How thick a level is drawn once the levels are spread. */
const SLAB = 0.28;

/** How tall a room stands on its level, and a wall on its edge. */
const ROOM = 0.2;
const WALL = 0.26;

/** How wide a place of a graph map is drawn: they stand apart, joined only by its ways. */
const GRAPH = 0.62;

/** What an instance of a prism is, as its shader reads it: plain ground, ground a lock closes, a room, a pane of glass. */
const PLAIN = 0, STRIPED = 1, STANDING = 2, GLASS = 3;

/** What a mark on a level is, as its shader reads it: a shadow, the outline of what is chosen, the glow around it, the outline under the pointer. */
const SHADOW = 0, OUTLINE = 1, GLOW = 2, UNDER = 3;

/** How much of a way shows where something stands in front of it, and of the lit one. */
const BEHIND = 0.22, LIT_BEHIND = 0.45;

/** How the camera stands at the start, and in the slanted view: straight south of the map, looking down at it. */
const FRONT = { yaw: -0.62, pitch: 0.72 }, SLANT = { yaw: 0, pitch: 0.62 };

/** How many places high the slanted view starts, at the most. */
const SLANT_HIGH = 13;

/** The steepest a tree or a house leans back to face the camera: from straight above it still stands on its foot. */
const LEAN = 1.15;

/** How long another palette takes to come over the pictures, in milliseconds. */
const FADE_MS = 900;

/** How often what is in the air is drawn again, in milliseconds. */
const FLY_MS = 33;

/** The sizes tile pictures are asked for in, in pixels of a place. */
const DETAILS = [16, 32, 64, 128];

const FOV = 0.6;
const MIN_PITCH = 0.14;
const MAX_PITCH = Math.PI / 2 - 0.001;

const clamp = (value, low, high) => Math.min(high, Math.max(low, value));
const mix = (a, b, t) => a + (b - a) * t;
const smooth = (low, high, value) => {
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

/** How much of a level that is not the chosen one shows at a transparency from 0 to 1: at the most, a trace of it is left. */
export const seen = clear => mix(1, 0.08, clear);

/** Less of a level than this shows and it is only a trace: it is neither named nor clicked, and what is behind it is. */
const TRACE = 0.4;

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

/**
 * The colour a picture is remembered by, as a CSS colour of middling lightness: the hue most of its colour is of, by how
 * much of the picture has it and how strongly. `pixels` are red, green, blue and alpha, 0 to 255. Null for a grey one.
 */
export function pictureColour(pixels) {
	const HUES = 36, bins = Array.from({ length: HUES }, () => [0, 0, 0]);
	const linear = part => (part /= 255) <= 0.04045 ? part / 12.92 : ((part + 0.055) / 1.055) ** 2.4;
	let coloured = 0, whole = 0;
	for (let i = 0; i < pixels.length; i += 4) {
		if (pixels[i + 3] < 128) continue;
		whole++;
		const [r, g, b] = [linear(pixels[i]), linear(pixels[i + 1]), linear(pixels[i + 2])];
		// To Oklab, where the same step looks as large in every hue.
		const [l, m, s] = [
			Math.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b),
			Math.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b),
			Math.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)];
		const [x, y] = [1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s];
		const chroma = Math.hypot(x, y);
		if (chroma < 0.035) continue;
		coloured++;
		const bin = bins[Math.floor((Math.atan2(y, x) / (2 * Math.PI) + 1) * HUES) % HUES];
		bin[0] += chroma; bin[1] += x * chroma; bin[2] += y * chroma;
	}
	if (coloured < Math.max(1, 0.04 * whole)) return null;
	// A colour lies across neighbouring hues, so each counts with the two beside it.
	const sums = bins.map((_, i) => [0, 1, 2].map(part => bins[(i + HUES - 1) % HUES][part] + bins[i][part] + bins[(i + 1) % HUES][part]));
	const [weight, x, y] = sums.reduce((best, sum) => sum[0] > best[0] ? sum : best);
	const hue = (Math.atan2(y, x) * 180 / Math.PI + 360) % 360;
	return `oklch(0.65 ${clamp(Math.hypot(x, y) / weight, 0.07, 0.15).toFixed(3)} ${hue.toFixed(1)})`;
}

/** The colours of the pictures read so far, by address; null for a grey one, or one its server will not lend to a drawing. */
const pictureColours = new Map();

/** How many pictures are read at once. */
const PICTURES = 4;

const PRISM = `#version 300 es
layout(location=0) in vec3 p; layout(location=1) in vec3 n; layout(location=2) in float rim;
layout(location=3) in vec4 at; layout(location=4) in vec4 size; layout(location=5) in vec4 colour;
layout(location=6) in vec2 side; layout(location=7) in vec2 bend;
uniform mat4 view; uniform float y; uniform float thick; uniform float alpha;
out vec4 vColour; out float vLight; out float vEdge; out float vTop; out float vTall; out vec2 vPlace; out vec2 vLocal;
flat out vec3 vRoom; flat out float vIs;
void main() {
	float c = cos(at.w), s = sin(at.w);
	// Round corners are as round whatever the size of what has them. The function roundness is the same.
	float round = min(0.1, 0.25 * min(size.x, size.z));
	vec2 local = dot(bend, bend) > 0.0 ? sign(p.xz) * (0.5 * size.xz - round) + bend * round : p.xz * size.xz;
	vec2 flat2 = vec2(c * local.x - s * local.y, s * local.x + c * local.y) + at.xz;
	bool slab = size.y < 0.0;
	float base = slab ? -thick : at.y, tall = slab ? thick : size.y;
	vec3 turned = vec3(c * n.x - s * n.z, n.y, s * n.x + c * n.z);
	float light = n.y > 0.5 ? 1.0 : 0.68 + 0.14 * dot(turned, normalize(vec3(-0.6, 0.0, 1.0)));
	vColour = vec4(colour.rgb * light, colour.a * alpha); vLight = light;
	vEdge = (1.0 - rim) * length(side * size.xz);
	vTop = n.y; vTall = p.y; vPlace = flat2; vLocal = local; vRoom = vec3(0.5 * size.xz, round); vIs = size.w;
	gl_Position = view * vec4(flat2.x, y + base + p.y * tall, flat2.y, 1.0);
}`;

// Lines are as wide as they are in cells, and fainter rather than thinner once that is less than a pixel.
const PRISM_INK = `#version 300 es
precision highp float;
in vec4 vColour; in float vLight; in float vEdge; in float vTop; in float vTall; in vec2 vPlace; in vec2 vLocal;
flat in vec3 vRoom; flat in float vIs;
uniform vec3 ink; uniform sampler2D above; uniform float laid; out vec4 pixel;
float line(float edge, float width) {
	float soft = fwidth(edge);
	return (1.0 - smoothstep(width - soft, width + soft, edge)) * clamp(2.0 * width / max(soft, 0.0001), 0.0, 1.0);
}
void main() {
	vec3 colour = vColour.rgb; float alpha = vColour.a;
	if (laid > 0.5) {
		// Under tile pictures the ground is as dark as they are, on the whole: the smallest copy of one is its mean colour.
		vec4 mean = textureLod(above, vec2(0.5), 16.0);
		if (mean.a > 0.0) colour = mean.rgb / mean.a * vLight * (vTop < 0.5 ? 0.8 : 1.0);
	}
	if (vTop < 0.5) colour *= mix(0.88, 1.04, vTall);
	else if (vIs == 3.0) alpha *= mix(1.0, 3.2, line(vEdge, 0.02));
	else {
		vec2 q = abs(vLocal) - vRoom.xy + vRoom.z;
		float edge = vEdge < 0.0 ? vRoom.z - length(max(q, 0.0)) - min(max(q.x, q.y), 0.0) : vEdge;
		colour = vIs == 2.0 ? mix(colour, vec3(1.0), 0.3 * line(edge, 0.03)) : mix(colour, ink, 0.2 * line(edge, 0.018));
		if (vIs == 1.0) {
			float across = (vPlace.x + vPlace.y) * 5.0, soft = fwidth(across);
			float stripe = abs(fract(across) - 0.5) * 2.0;
			colour = mix(colour, ink, 0.3 * smoothstep(0.62 - soft, 0.62 + soft, stripe) * clamp(0.5 / max(soft, 0.0001), 0.0, 1.0));
		}
	}
	pixel = vec4(min(colour, 1.0) * alpha, alpha);
}`;

const MARK = `#version 300 es
layout(location=0) in vec3 p;
layout(location=3) in vec4 at; layout(location=4) in vec4 size; layout(location=5) in vec4 colour;
uniform mat4 view; uniform float y; uniform float alpha;
out vec2 vLocal; flat out vec4 vSize; out vec4 vColour;
void main() {
	vLocal = p.xz * (size.xy + 1.2); vSize = size; vColour = vec4(colour.rgb, colour.a * alpha);
	gl_Position = view * vec4(at.x + vLocal.x, y + at.y, at.z + vLocal.y, 1.0);
}`;

// Everything is measured from the outline itself, so a corner is as clean as a side and a line is never thinner than
// two pixels however far away the map is.
const MARK_INK = `#version 300 es
precision highp float;
in vec2 vLocal; flat in vec4 vSize; in vec4 vColour;
uniform float six; uniform vec3 ink; out vec4 pixel;
float outside() {
	if (six > 0.5) {
		const vec3 k = vec3(-0.8660254, 0.5, 0.5773503);
		vec2 q = abs(six > 1.5 ? vLocal.yx : vLocal); float r = vSize.x * 0.4330127;
		q -= 2.0 * min(dot(k.xy, q), 0.0) * k.xy;
		q -= vec2(clamp(q.x, -k.z * r, k.z * r), r);
		return length(q) * sign(q.y);
	}
	vec2 q = abs(vLocal) - 0.5 * vSize.xy + vSize.z;
	return length(max(q, 0.0)) + min(max(q.x, q.y), 0.0) - vSize.z;
}
void main() {
	float d = outside(), soft = max(fwidth(d), 0.0001), is = vSize.w;
	vec3 colour = vColour.rgb; float a;
	if (is == 0.0) a = 1.0 - smoothstep(-0.06, 0.24, d);
	else if (is == 2.0) a = d < 0.0 ? 1.0 : exp(-d * 7.0) * (1.0 - smoothstep(0.35, 0.55, d));
	else {
		float width = max(is == 1.0 ? 0.055 : 0.035, (is == 1.0 ? 2.5 : 1.5) * soft);
		float in1 = 1.0 - smoothstep(-soft, 0.0, d), band = in1 * smoothstep(-width - soft, -width, d);
		// Inside the line a thin light one, so it stands out from ground of its own colour.
		float hair = is == 1.0 ? in1 * smoothstep(-1.45 * width - soft, -1.45 * width, d) * (1.0 - band) : 0.0;
		float fill = is == 1.0 ? 0.14 * in1 : 0.0;
		a = max(band, max(0.85 * hair, fill));
		colour = mix(colour, ink, hair);
	}
	a *= vColour.a;
	pixel = vec4(colour * a, a);
}`;

const BEAM = `#version 300 es
layout(location=0) in vec3 p; layout(location=1) in vec3 n;
layout(location=3) in vec4 from; layout(location=4) in vec4 to; layout(location=5) in vec4 colour;
uniform mat4 view; uniform float hidden; out vec4 vColour;
void main() {
	vec3 along = to.xyz - from.xyz;
	vec3 ahead = normalize(along + vec3(0.0, 1e-6, 0.0));
	vec3 side = normalize(abs(ahead.y) > 0.95 ? vec3(1.0, 0.0, 0.0) : cross(ahead, vec3(0.0, 1.0, 0.0)));
	vec3 up = cross(side, ahead);
	vec3 where = mix(from.xyz, to.xyz, p.x + 0.5) + side * p.z * from.w + up * (p.y - 0.5) * from.w;
	vec3 facing = up * n.y + side * n.z + ahead * n.x;
	vColour = vec4(colour.rgb * (0.86 + 0.2 * dot(facing, normalize(vec3(-0.35, 0.9, 0.35)))), 1.0) * colour.a * mix(1.0, to.w, hidden);
	gl_Position = view * vec4(where, 1.0);
}`;

const BEAM_INK = `#version 300 es
precision mediump float; in vec4 vColour; out vec4 pixel; void main() { pixel = vColour; }`;

const DECAL = `#version 300 es
layout(location=0) in vec3 p;
layout(location=3) in vec4 at; layout(location=4) in vec4 uv; layout(location=5) in vec4 colour;
uniform mat4 view; uniform float y; uniform float alpha; out vec2 vUv; out vec4 vColour;
void main() {
	vUv = uv.xy + (p.xz + 0.5) * uv.zw; vColour = vec4(colour.rgb, colour.a * alpha);
	gl_Position = view * vec4(at.x + p.x * at.w, y + at.y, at.z + p.z * at.w, 1.0);
}`;

const DECAL_INK = `#version 300 es
precision mediump float; in vec2 vUv; in vec4 vColour; uniform sampler2D icons; out vec4 pixel;
void main() { float a = texture(icons, vUv).a * vColour.a; pixel = vec4(vColour.rgb * a, a); }`;

const PICTURE = `#version 300 es
layout(location=0) in vec3 p; uniform mat4 view; uniform float y; uniform vec2 size; out vec2 vUv;
void main() { vUv = p.xz + 0.5; gl_Position = view * vec4((p.x + 0.5) * size.x, y, (p.z + 0.5) * size.y, 1.0); }`;

const PICTURE_INK = `#version 300 es
precision mediump float; in vec2 vUv; uniform sampler2D picture; out vec4 pixel; void main() { pixel = texture(picture, vUv); }`;

// The ground of a tile set: its pictures laid on a level. A pixel of a tile keeps its edges however near it is.
const GROUND = `#version 300 es
layout(location=0) in vec3 p; uniform mat4 view; uniform float y; uniform vec4 box; uniform float side; out vec2 at; out vec2 place;
void main() {
	at = (p.xz + 0.5) * side; place = box.xy + (p.xz + 0.5) * box.zw;
	gl_Position = view * vec4(place.x, y + 0.002, place.y, 1.0);
}`;

const CRISP = `
uniform float smoothed;
vec2 crisp(vec2 p, vec2 size) {
	vec2 step1 = fwidth(p);
	if (smoothed > 0.5 || max(step1.x, step1.y) >= 1.0) return p / size;
	vec2 first = floor(p - 0.5) + 0.5;
	return (first + clamp((p - first - 0.5) / max(step1, vec2(0.0001)) + 0.5, 0.0, 1.0)) / size;
}`;

const groundInk = air => `#version 300 es
precision highp float; precision highp int; in vec2 at; in vec2 place; uniform sampler2D picture, lit; uniform float side, alpha, lamplit; out vec4 pixel;
${air}${CRISP}
void main() {
	float soft = max(smoothed, step(1.0, fwidth(at.x)));
	vec2 on = place * 16.0, from = crisp(at, vec2(side));
	vec4 lamp = lampAt(on, soft), c = mix(texture(picture, from), texture(lit, from), lamplit * lamp.a);
	if (c.a < 0.004) discard;
	pixel = vec4(layered(aired(c.rgb / c.a, on, soft), on, soft, lamp, 0.0), 1.0) * c.a * alpha;
}`;

// What stands on that ground or is in the air over it, facing the camera from its foot: `size` is its width and height in places, how many frames it
// has and how far apart they are on the sheet; `cut` its part of the sheet in pixels.
const SPRITE = `#version 300 es
layout(location=0) in vec3 p;
layout(location=3) in vec4 foot; layout(location=4) in vec4 size; layout(location=5) in vec4 cut;
uniform mat4 view; uniform float y, frame; uniform vec3 right, up;
out vec2 at, next; out float vHeight; flat out vec4 part, partNext; flat out float vLamps; flat out vec2 vFoot;
void main() {
	vec2 way = p.xz + 0.5;
	float phase = floor(foot.w / 8.0), first = mod(frame + phase, size.z), second = mod(frame + phase + 1.0, size.z);
	part = cut + vec4(0.0, first * size.w, 0.0, 0.0); partNext = cut + vec4(0.0, second * size.w, 0.0, 0.0);
	at = part.xy + way * cut.zw; next = partNext.xy + way * cut.zw;
	vLamps = mod(foot.w, 8.0) / 4.0; vFoot = foot.xz * 16.0; vHeight = (foot.y + (1.0 - way.y) * size.y) * 16.0;
	gl_Position = view * vec4(vec3(foot.x, y + 0.004 + foot.y, foot.z) + right * p.x * size.x + up * (1.0 - way.y) * size.y, 1.0);
}`;

const spriteInk = air => `#version 300 es
precision highp float; precision highp int; in vec2 at, next; in float vHeight; flat in vec4 part, partNext; flat in float vLamps; flat in vec2 vFoot;
uniform sampler2D picture, lit; uniform float alpha, melt; out vec4 pixel;
${air}${CRISP}
vec4 seen(vec2 p, vec4 part, float lamps) {
	// A smaller copy of the sheet blends neighbours, so its edge is kept as far inside as that reaches.
	vec2 size = vec2(textureSize(picture, 0));
	float edge = 0.5 * exp2(clamp(ceil(log2(max(length(dFdx(p)), length(dFdy(p))))), 0.0, 3.0));
	vec2 where = clamp(crisp(p, size) * size, part.xy + min(vec2(edge), part.zw * 0.5), part.xy + part.zw - min(vec2(edge), part.zw * 0.5)) / size;
	return mix(texture(picture, where), texture(lit, where), lamps);
}
void main() {
	vec4 lamp = lampAt(vFoot, 1.0);
	float lamps = max(vLamps, lamp.a);
	vec4 c = mix(seen(at, part, lamps), seen(next, partNext, lamps), melt);
	float cover = smoothed > 0.5 ? c.a : clamp((c.a - 0.5) / max(fwidth(c.a), 0.004) + 0.5, 0.0, 1.0);
	if (cover < 0.02) discard;
	pixel = vec4(layered(aired(c.rgb / max(c.a, 0.004), vFoot, 1.0), vFoot, 1.0, lamp, vHeight), 1.0) * cover * alpha;
}`;

/** The colour of the picture at an address, or null: read small, and only when its server lets a drawing read it. */
async function colourOf(url) {
	const image = Object.assign(new Image(), { crossOrigin: 'anonymous', referrerPolicy: 'no-referrer', src: url }), side = 48;
	try {
		await image.decode();
		const pen = Object.assign(document.createElement('canvas'), { width: side, height: side }).getContext('2d', { willReadFrequently: true });
		pen.drawImage(image, 0, 0, side, side);
		return pictureColour(pen.getImageData(0, 0, side, side).data);
	} catch {
		return null;
	}
}

/**
 * A prism one cell across and one high, its corners given in turn. Each point is a position, a normal, how near the rim
 * it is, and for the top the way to the side it belongs to, as long as that side is far.
 */
function prism(corners) {
	const out = [];
	const push = (x, y, z, nx, ny, nz, rim, sx = 0, sz = 0) => out.push(x, y, z, nx, ny, nz, rim, sx, sz, 0, 0);
	corners.forEach(([ax, az], i) => {
		const [bx, bz] = corners[(i + 1) % corners.length];
		const [mx, mz] = [(ax + bx) / 2, (az + bz) / 2], length = Math.hypot(mx, mz);
		push(0, 1, 0, 0, 1, 0, 0, mx, mz); push(bx, 1, bz, 0, 1, 0, 1, mx, mz); push(ax, 1, az, 0, 1, 0, 1, mx, mz);
		const [nx, nz] = [mx / length, mz / length];
		push(ax, 0, az, nx, 0, nz, 0); push(ax, 1, az, nx, 0, nz, 0); push(bx, 1, bz, nx, 0, nz, 0);
		push(ax, 0, az, nx, 0, nz, 0); push(bx, 1, bz, nx, 0, nz, 0); push(bx, 0, bz, nx, 0, nz, 0);
	});
	return new Float32Array(out);
}

/** How round the corners of a room or a graph's place are, as its shader draws them. */
const roundness = (w, d) => Math.min(0.1, 0.25 * Math.min(w, d));

/** A box whose corners are round: each point says which corner it belongs to and which way it lies from its middle. */
function rounded(steps) {
	const out = [], rim = [];
	[[1, 1], [-1, 1], [-1, -1], [1, -1]].forEach(([x, z], corner) => {
		for (let i = 0; i <= steps; i++) {
			const angle = (corner + i / steps) * Math.PI / 2;
			rim.push([x / 2, z / 2, Math.cos(angle), Math.sin(angle)]);
		}
	});
	// A rim over 1 makes the shader measure the edge itself, round corners and all.
	const push = ([x, z, bx, bz], y, top) => out.push(x, y, z, top ? 0 : bx, top ? 1 : 0, top ? 0 : bz, top ? 2 : 0, 1, 1, bx, bz);
	rim.forEach((a, i) => {
		const b = rim[(i + 1) % rim.length];
		push([0, 0, 0, 0], 1, true); push(b, 1, true); push(a, 1, true);
		push(a, 0); push(a, 1); push(b, 1);
		push(a, 0); push(b, 1); push(b, 0);
	});
	return new Float32Array(out);
}

/** A round bar one long and one thick, with its ends closed. Its corners go round the same way seen from outside, so the far side can be left out. */
function tube(count) {
	const out = [], push = (x, [c, s], n) => out.push(x, 0.5 + c / 2, s / 2, ...n, 0, 0, 0, 0, 0);
	for (let i = 0; i < count; i++) {
		const [a, b] = [i, i + 1].map(k => [Math.cos(k * 2 * Math.PI / count), Math.sin(k * 2 * Math.PI / count)]);
		for (const [x, way] of [[-0.5, a], [0.5, b], [0.5, a], [-0.5, a], [-0.5, b], [0.5, b]]) push(x, way, [0, ...way]);
		for (const [x, ...ways] of [[-0.5, [0, 0], b, a], [0.5, [0, 0], a, b]]) for (const way of ways) push(x, way, [2 * x, 0, 0]);
	}
	return new Float32Array(out);
}

const corners = (count, radius, turn) =>
	Array.from({ length: count }, (_, i) => {
		const angle = turn + i * 2 * Math.PI / count;
		return [radius * Math.cos(angle), radius * Math.sin(angle)];
	});

const BOX = [[-0.5, -0.5], [0.5, -0.5], [0.5, 0.5], [-0.5, 0.5]];
const outline = kind => kind === 'hex' ? corners(6, 0.5, 0) : kind === 'pointy-hex' ? corners(6, 0.5, Math.PI / 6) : BOX;

/** Where the camera and the spread were left on each map, for as long as the tab lives: a walk reads the map again. */
const left = new Map();

export function open(host, canvas, overlay, dotnet, strings) {
	const gl = canvas.getContext('webgl2', { antialias: true, alpha: true, premultipliedAlpha: true });
	if (!gl) return null;
	return new Map3D(host, canvas, overlay, gl, dotnet, strings);
}

class Map3D {
	constructor(host, canvas, overlay, gl, dotnet, strings) {
		Object.assign(this, { host, canvas, overlay, gl, dotnet, strings });
		this.scene = null;
		this.levels = [];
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
			...level, index, cells: kept.get(level.level)?.cells ?? null, found: kept.get(level.level)?.found ?? new Map(), tiles: kept.get(level.level)?.tiles ?? null, flock: kept.get(level.level)?.flock ?? null,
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
		this.measure();
		this.buildLevel(target);
		this.buildJoins();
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

	/** The module that colours tile pictures: map-view.js, which the page serves. */
	async lend(address) {
		this.tools ??= await import(address);
	}

	/**
	 * A level's tile pictures: their addresses, where they go in drawing units, and the palette. What stands on the ground
	 * comes apart, to stand up from it. The level keeps the ones it has until these are all here.
	 */
	async pictures(level, given) {
		if (!this.tools || this.off.signal.aborted) return;
		this.asked = new Map(this.asked).set(level, given);
		this.palette(given.palette, given.smooth);
		const target = () => this.asked.get(level) === given && !this.off.signal.aborted ? this.levels.find(entry => entry.level === level) : null;
		const waiting = [...given.pictures], sheets = [];
		const read = async () => {
			for (let one; (one = waiting.shift()) && target();) sheets.push({ ...one, bitmap: await this.bitmap(one.address) });
		};
		const { layers } = given;
		const [standing, sky] = await Promise.all([given.standing && this.bitmap(given.standing.address), layers?.sheet && this.bitmap(layers.sheet), ...Array.from({ length: PICTURES * 2 }, read)]);
		const onto = target(), dyer = onto && this.dyer(given.smooth);
		if (!dyer) return;
		const lost = sheets.some(one => !one.bitmap) || (given.standing && !standing);
		const { side, across, down, x, y } = given, frames = sheet => sheet.width / side * (sheet.height / side);
		const made = {
			...given, types: new Set(given.types),
			pictures: sheets.filter(one => one.bitmap).map(one => {
				const sheet = dyer.sheet(one.bitmap);
				one.bitmap.close();
				return {
					sheet, frames: frames(sheet), cloth: null, lit: null,
					box: [(x + one.x * side * across) / UNIT, (y + one.y * side * down) / UNIT, side * across / UNIT, side * down / UNIT],
				};
			}),
			standing: standing ? { sheet: dyer.sheet(standing), cloths: null } : null,
			things: standing ? this.standing(given) : [],
			air: sky && layers.sky.length > 0 ? { sheet: dyer.sheet(sky), cloth: null } : null,
			over: layers ? this.tools.laid(layers, { x: x / UNIT * 16, y: y / UNIT * 16, across: across / UNIT * 16, down: down / UNIT * 16 }) : null,
		};
		standing?.close();
		sky?.close();
		for (const picture of made.pictures) picture.near = this.nearLight(made.over, picture.box);
		// Those already in the air stay there when the same creatures are read again.
		onto.flock = made.air ? this.tools.Flock.over(layers.sky, onto.flock ?? null) : null;
		this.forgetTiles(onto);
		onto.tiles = made;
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

	/** What stands on a level, in cells: where its foot is, its lamps and first frame, its size and its part of the sheet. */
	standing({ standing: { cuts, things }, x, y, across, down }) {
		const made = [];
		for (let i = 0; i < things.length; i += 5) {
			const cut = cuts[things[i]];
			made.push([(x + things[i + 2] * across) / UNIT, 0, (y + things[i + 3] * down) / UNIT, (things[i + 4] >> 2) + 8 * (things[i + 4] & 3),
				cut.width * across / UNIT, cut.height * down / UNIT, cut.frames, cut.height, cut.left + things[i + 1] * cut.width, cut.top, cut.width, cut.height]);
		}
		return made;
	}

	async bitmap(address) {
		try {
			const answer = await fetch(address, { signal: this.off.signal });
			return answer.ok ? await createImageBitmap(await answer.blob(), { colorSpaceConversion: 'none', premultiplyAlpha: 'none' }) : null;
		} catch {
			return null;
		}
	}

	/** Shows the pictures in a palette, coming over from the last one. */
	palette(palette, smoothed) {
		if (!this.tools) return;
		const { paletteRows, between, lightOf, lightBetween, unlit } = this.tools, now = performance.now();
		const rows = paletteRows(palette, smoothed), light = lightOf(unlit() ? { ...palette, light: null } : palette), was = this.shade;
		if (was?.smoothed === smoothed && was.key === JSON.stringify(palette)) return;
		const part = was?.smoothed === smoothed && !this.quiet ? this.faded(now) : null;
		this.shade = {
			key: JSON.stringify(palette), smoothed, lamps: Boolean(palette.lit), number: (was?.number ?? 0) + 1, since: part === null ? -FADE_MS : now, after: rows, light,
			before: part === null ? rows : between(was.before, was.after, part), lightBefore: part === null ? light : lightBetween(was.lightBefore, was.light, part),
		};
		this.dyer(smoothed)?.palette(this.shade.before, rows);
		this.draw();
	}

	faded(now) { return this.quiet ? 1 : clamp((now - this.shade.since) / FADE_MS, 0, 1); }

	/** What puts pictures into their colours, and the shaders that draw them; null when the browser cannot. */
	dyer(smoothed) {
		const name = smoothed ? 'smooth' : 'pixel';
		if (this.dyers[name] === undefined) {
			const { gl } = this, { AIR, LAYERS } = this.tools;
			this.dyers[name] = this.tools.dyer(gl, smoothed);
			this.programs.ground ??= program(gl, GROUND, groundInk(AIR + LAYERS));
			this.programs.sprite ??= program(gl, SPRITE, spriteInk(AIR + LAYERS));
			if (this.shade?.smoothed === smoothed) this.dyers[name]?.palette(this.shade.before, this.shade.after);
		}
		return this.dyers[name];
	}

	forgetTiles(level) {
		const { tiles } = level, dyer = tiles && this.dyers[tiles.smooth ? 'smooth' : 'pixel'];
		level.tiles = null;
		if (!dyer) return;
		for (const { sheet, cloth, lit } of tiles.pictures) for (const one of [sheet, cloth, lit]) if (one) dyer.free(one);
		for (const one of [tiles.standing?.sheet, ...tiles.standing?.cloths ?? [], tiles.air?.sheet, tiles.air?.cloth]) if (one) dyer.free(one);
		tiles.field?.free();
		tiles.falling?.free();
	}

	forgetPictures() {
		for (const level of this.levels) this.forgetTiles(level);
		this.asked = new Map();
		this.shade = null;
	}

	/** Whether a level shows its tile pictures. */
	laid(level) { return this.tiled && level.tiles !== null; }

	/** Whether the ground under a room is a picture of a tile set. */
	pictured(level, room) {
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
		if (!on) {
			this.reset();
			return;
		}
		this.auto = false;
		const at = this.indexOf(this.chosen.level), level = this.levels[at], b = level.box ?? this.box;
		const here = this.byRoom.get(this.chosen.room ?? this.scene.here ?? this.scene.hereRegion);
		const middle = here?.level === level ? { x: here.room.cx, z: here.room.cz } : { x: (b.left + b.right) / 2, z: (b.top + b.bottom) / 2 };
		const high = Math.min(SLANT_HIGH, (b.bottom - b.top) * Math.sin(SLANT.pitch));
		this.glide({ ...SLANT, ...middle, at, far: this.reach(high / (2 * Math.tan(FOV / 2))) });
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
			this.refit();
			this.buildJoins();
			this.draw();
			this.keep();
			return;
		}
		const from = this.spread_;
		this.run(520, t => {
			this.spread_ = mix(from, value, t);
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
		this.watcher?.disconnect();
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
			level.box = box.left < box.right ? box : null;
			if (level.box) take(all, (box.left + box.right) / 2, (box.top + box.bottom) / 2, box.right - box.left, box.bottom - box.top);
		}
		if (this.scene.picture) take(all, this.scene.picture.w / UNIT / 2, this.scene.picture.h / UNIT / 2, this.scene.picture.w / UNIT, this.scene.picture.h / UNIT);
		this.box = all.left < all.right ? all : { left: 0, right: 1, top: 0, bottom: 1 };
		this.gap = fullGap(this.levels.length, Math.max(this.box.right - this.box.left, this.box.bottom - this.box.top));
		this.refit();
	}

	/** Rooms alone, and the places of a graph, have no ground between them: a sheet as wide as the map says they are one level. */
	sheeted(level) {
		return !this.scene.picture && level.box !== null && (!level.cells || this.kind === 'graph');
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
		const { right, up, ahead } = this.axes();
		const tall = Math.tan(FOV / 2), wide = tall * this.aspect;
		const [w, h] = [Math.max(1, this.canvas.clientWidth), Math.max(1, this.canvas.clientHeight)];
		const [west, east] = [-1 + 2 * (this.levels.length > 1 ? Math.min(150, 0.26 * w) : 16) / w, 1 - 32 / w], [south, north] = [-1 + 40 / h, 1 - 72 / h];
		const points = this.levels.flatMap(level => {
			const b = this.extent(level), y = this.height(level.index);
			return [b.left, b.right].flatMap(x => [b.top, b.bottom].flatMap(z => [[x, y - SLAB, z], [x, y + ROOM, z]]));
		});
		const b = this.box, step = STEP + this.spread_ * this.gap;
		let target = [(b.left + b.right) / 2, this.height((this.levels.length - 1) / 2), (b.top + b.bottom) / 2];
		let far = 2 * Math.max(b.right - b.left, b.bottom - b.top, this.height(this.levels.length - 1), 2);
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
		return { x: target[0], z: target[2], at: target[1] / step, far };
	}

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
		const tops = solid.flatMap(level => [
			{
				y: this.height(level.index) + ROOM, hit: (x, z) => {
					const room = level.rooms.findLast(r => Math.abs(x - r.cx) <= r.sx / 2 && Math.abs(z - r.cz) <= r.sz / 2);
					return room && { room, level };
				},
			},
			{
				y: this.height(level.index), hit: (x, z) => {
					const [cx, cy] = placeAt(this.kind, x, z), i = level.found.get(`${cx},${cy}`);
					return i === undefined ? null : { place: { x: cx, y: cy }, kind: level.cells.palette[level.cells.cells[i + 2]], level };
				},
			},
		]);
		return nearest(this.eye(), this.ray(px, py), tops);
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
		this.programs = {
			prism: program(gl, PRISM, PRISM_INK), mark: program(gl, MARK, MARK_INK), beam: program(gl, BEAM, BEAM_INK),
			decal: program(gl, DECAL, DECAL_INK), picture: program(gl, PICTURE, PICTURE_INK),
		};
		this.shapes = {
			box: shape(gl, prism(BOX)), hex: shape(gl, prism(outline('hex'))), 'pointy-hex': shape(gl, prism(outline('pointy-hex'))),
			room: shape(gl, rounded(5)), tube: shape(gl, tube(10)),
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
		const [places, boxes, decals, sheet, shadows, rooms] = [[], [], [], [], [], []];
		const kind = this.kind, cells = level.cells;
		if (cells) {
			const size = kind === 'graph' ? GRAPH : 1;
			const drawn = this.laid(level) ? level.tiles.types : null;
			const look = cells.palette.map(entry => ({ ground: this.ground(entry.token), mark: this.mark(entry.token), icon: drawn?.has(entry.type) ? null : this.icon(entry) }));
			for (let i = 0; i < cells.cells.length; i += 4) {
				const [x, z] = placeCentre(kind, cells.cells[i], cells.cells[i + 1]);
				const { ground, mark, icon } = look[cells.cells[i + 2]], flags = cells.cells[i + 3];
				places.push(x, 0, z, 0, size, -1, size, flags & 1 ? STRIPED : kind === 'graph' ? STANDING : PLAIN, ...ground, 1);
				// A room standing on the place carries the icon instead.
				if (icon && !(flags & 2)) decals.push(x, 0.006, z, 0.46 * size, ...icon, ...mark, 0.8);
			}
			for (const wall of cells.walls) this.wall(boxes, kind, wall);
		}
		if (this.sheeted(level)) {
			const b = this.extent(level);
			sheet.push((b.left + b.right) / 2, -0.05, (b.top + b.bottom) / 2, 0, b.right - b.left, 0.04, b.bottom - b.top, GLASS,
				...this.colour('color-mix(in srgb, var(--text) 30%, var(--surface))'), 0.22);
		}
		for (const room of level.rooms) {
			// The picture shows what stands there.
			if (this.pictured(level, room)) continue;
			const here = room.id === this.scene.here || room.id === this.scene.hereRegion;
			const token = room.token ?? this.toneUnder(level, room), tint = token ? null : pictureColours.get(room.picture);
			const top = here ? this.colour('color-mix(in srgb, var(--accent) 60%, var(--surface-2))')
				: token || tint ? this.colour(`color-mix(in srgb, ${tint ?? `var(${token})`} ${tint ? 50 : 40}%, var(--surface-2))`)
					: this.colour('color-mix(in srgb, var(--text) 24%, var(--surface-2))');
			const fit = this.fit(room);
			rooms.push(room.cx, 0, room.cz, 0, fit[0], ROOM, fit[1], STANDING, ...top, room.placed ? 1 : 0.6);
			shadows.push(room.cx + 0.03, 0.004, room.cz + 0.05, 0, ...fit, 0.1, SHADOW, 0, 0, 0, 0.2);
			const icon = this.icon(room);
			if (icon) decals.push(room.cx, ROOM + 0.006, room.cz, Math.min(0.42, fit[0], fit[1]), ...icon, ...this.mark(here ? '--accent' : token), 0.9);
		}
		const gl = this.gl;
		level.places = instances(gl, this.shapes[kind === 'graph' ? 'room' : kind] ?? this.shapes.box, places, level.places);
		level.boxes = instances(gl, this.shapes.box, boxes, level.boxes);
		level.sheet = instances(gl, this.shapes.box, sheet, level.sheet);
		level.stands = instances(gl, this.shapes[kind] ?? this.shapes.room, rooms, level.stands);
		level.shadows = instances(gl, this.shapes.flat, shadows, level.shadows);
		level.decals = instances(gl, this.shapes.flat, decals, level.decals);
		level.sorted = null;
		if (this.stale) this.upload();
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
	wall(boxes, kind, { x, y, side, kind: sort }) {
		const angle = sideAngle(kind, side);
		if (angle === null) return;
		const [px, pz] = placeCentre(kind, x, y), out = kind === 'hex' || kind === 'pointy-hex' ? HEX / 2 : 0.5;
		const long = kind === 'hex' || kind === 'pointy-hex' ? 0.5 : 1;
		const [dx, dz] = [Math.cos(angle), Math.sin(angle)];
		// `along` runs beside the edge, `across` out of the place.
		const piece = (along, across, length, width, turn, tall, colour) => boxes.push(px + dx * (out + across) - dz * along, 0, pz + dz * (out + across) + dx * along,
			angle + Math.PI / 2 + turn, length, tall, width, 0, ...colour, 1);
		if (sort === 'wall') piece(0, 0, long + 0.06, 0.06, 0, WALL, this.colour('color-mix(in srgb, var(--text) 42%, var(--surface-2))'));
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
		// What joins faint levels is as faint.
		const between = (...levels) => Math.max(0.2, Math.min(...levels.map(level => this.alpha(level))));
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
		if (pin) beam(pin.foot, pin.head, 0.05, accent);
		this.joins = instances(this.gl, this.shapes.tube, beams, this.joins);
	}

	/** What a way ends at: the middle of a room or of a place, and half its size each way. */
	stop({ room, place, level }) {
		const y = this.height(level.index);
		if (room && !this.pictured(level, room)) {
			const [w, d] = this.fit(room);
			return { at: [room.cx, y + ROOM / 2, room.cz], half: [w / 2, ROOM / 2, d / 2], round: roundness(w, d), six: this.six };
		}
		const [x, z] = place ? placeCentre(this.kind, ...place) : [room.cx, room.cz];
		// Places that touch are joined from middle to middle, just over the ground; a graph's stand apart, as rooms do.
		return this.kind === 'graph'
			? { at: [x, y - this.thick / 2, z], half: [GRAPH / 2, this.thick / 2, GRAPH / 2], round: roundness(GRAPH, GRAPH) }
			: { at: [x, y + 0.03, z], half: [0, 0, 0] };
	}

	/** Where the way between two of them shows: from the side, top or bottom of the one to that of the other. */
	span(from, to) {
		const way = to.at.map((part, i) => part - from.at[i]);
		const [start, stop] = [leaves(from.half, way, from.round, from.six), 1 - leaves(to.half, way, to.round, to.six)];
		return start < stop ? [start, stop].map(t => from.at.map((part, i) => part + way[i] * t)) : null;
	}

	/** A way over the rooms between two others, from roof to roof. An even number of points, so its middle is a stretch. */
	arch(from, to) {
		const [a, b] = [from, to].map(({ room, level }) => [room.cx, this.height(level.index) + ROOM, room.cz]);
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
			const { cx, cz, size, round } = this.footprint({ level, room, place });
			const shape = [...size, Math.min(0.1, round * Math.min(...size))], list = marks[level.index];
			if (chosen) list.push(cx, 0.008, cz, 0, ...shape, GLOW, ...this.colour('var(--accent)'), 0.45);
			list.push(cx, room && !this.pictured(level, room) ? ROOM + 0.004 : 0.01, cz, 0, ...shape, chosen ? OUTLINE : UNDER, ...line, chosen ? 1 : 0.8);
		};
		const { room, place } = this.chosen, found = room ? this.byRoom.get(room) : place && { place, level: this.levels[this.indexOf(place.level)] };
		if (found?.level) add(found, true);
		if (this.hovered) add(this.hovered.found, false);
		for (const level of this.levels) level.marks = instances(this.gl, this.shapes.flat, marks[level.index], level.marks);
	}

	/** The pin over the reader's own room, taller the further off the map is seen from. */
	pinned() {
		const found = this.byRoom?.get(this.scene.here ?? this.scene.hereRegion);
		if (!found) return null;
		const y = this.height(found.level.index) + ROOM;
		return { foot: [found.room.cx, y, found.room.cz], head: [found.room.cx, y + clamp(this.camera.far * 0.045, 0.4, 1.6), found.room.cz] };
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

	draw() {
		if (this.frame || this.off.signal.aborted) return;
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
		const m = this.matrix(), { thick } = this, light = this.dyeSeen(m), shines = light !== null && (light.glow > 0 || light.blur > 0);
		const chosen = this.levels.find(level => level.index === this.indexOf(this.chosen.level)), dark = chosen && this.laid(chosen) && chosen.tiles.over?.dark || [0, 0, 0, 0];
		// Made the first time a palette glows or blurs; null where the browser cannot.
		if (shines) this.lit ??= this.lit === undefined ? this.tools.stage(gl, { solid: true }) : null;
		if (shines && this.lit) this.lit.begin(width, height);
		else gl.bindFramebuffer(gl.FRAMEBUFFER, null);
		gl.viewport(0, 0, width, height);
		// Past the edge of a slanted map lies the sky, as dark as the land.
		const veils = [dark, ...(chosen && this.laid(chosen) && chosen.tiles.over?.weathers || []).filter(weather => weather.everywhere).map(weather => weather.veil)];
		if (light && this.slanted) gl.clearColor(...light.haze.map((part, i) => veils.reduce((left, veil) => left * (1 - veil[3] + veil[i] * veil[3]), part)), 1);
		else gl.clearColor(0, 0, 0, 0);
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
		const solid = this.levels.filter(level => this.alpha(level) > 0.995), faint = this.levels.filter(level => !solid.includes(level) && this.alpha(level) > 0);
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
		this.ask();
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

	/** Whether any of a box of ground, in cells, is in view. */
	inView(m, y, [x, z, w, d]) {
		const points = [[x, z], [x + w, z], [x, z + d], [x + w, z + d]].map(([px, pz]) => [0, 1, 3].map(row => m[row] * px + m[4 + row] * y + m[8 + row] * pz + m[12 + row]));
		return [0, 1].every(axis => [-1, 1].every(way => points.some(at => way * at[axis] <= at[2])));
	}

	/** Colours the tile pictures in view for the frame and the palette they are at. Gives the light to draw them in, or null when none are shown. */
	dyeSeen(m) {
		const shown = this.shade ? this.levels.filter(level => this.laid(level) && this.alpha(level) > 0) : [];
		if (shown.length === 0) return null;
		const { gl, tools, shade } = this, now = performance.now(), part = this.faded(now), dyer = this.dyer(shade.smoothed);
		const step = this.quiet ? 0 : shade.smoothed ? Math.floor(now / tools.MELT_MS * 6) / 6 : Math.floor(now / tools.FRAME_MS), first = Math.floor(step), melt = step - first;
		const fade = Math.round(part * 12) / 12, colours = `${shade.number}:${fade}`;
		this.step = { first, melt };
		let moves = false, airs = false, bolt = Infinity;
		for (const { index, tiles } of shown) {
			if (tiles.smooth !== shade.smoothed) continue;
			const y = this.height(index), corner = frame => [frame % 2 * tiles.side, (frame >> 1) * tiles.side];
			for (const picture of tiles.pictures) {
				picture.seen = this.inView(m, y, picture.box);
				if (!picture.seen) continue;
				moves ||= picture.frames > 1;
				const stamp = picture.frames > 1 ? `${colours}:${step}` : colours;
				if (picture.stamp === stamp) continue;
				picture.stamp = stamp;
				picture.cloth ??= dyer.cloth(tiles.side, tiles.side);
				const at = { from: corner(first % picture.frames), next: corner((first + 1) % picture.frames), melt, fade };
				dyer.dye(picture.cloth, picture.sheet, at);
				// Under a light the ground is in the colours lamps give it, where the palette has any.
				if (!picture.near || !(shade.lamps || part < 1)) continue;
				picture.lit ??= dyer.cloth(tiles.side, tiles.side);
				dyer.dye(picture.lit, picture.sheet, { ...at, lamps: 1 });
			}
			if (tiles.over) {
				tiles.field ??= tools.fields(gl);
				tiles.field?.show(tiles.over);
				tiles.field?.waver(this.quiet ? 0 : now);
				airs ||= tools.stirs(tiles.over);
				if (!this.quiet && tools.flashes(tiles.over)) bolt = Math.min(bolt, Math.max(FLY_MS, tools.lightning(now).next - now));
			}
			if (tiles.air && tiles.air.stamp !== colours) {
				tiles.air.stamp = colours;
				tiles.air.cloth ??= dyer.cut(tiles.air.sheet);
				dyer.dye(tiles.air.cloth, tiles.air.sheet, { fade });
			}
			const { standing } = tiles;
			if (standing) moves ||= tiles.standingMoves ??= tiles.things.some(thing => thing[6] > 1);
			if (!standing || standing.stamp === colours) continue;
			standing.stamp = colours;
			standing.cloths ??= [0, 1].map(() => dyer.cut(standing.sheet));
			standing.cloths.forEach((cloth, lamps) => dyer.dye(cloth, standing.sheet, { fade, lamps }));
		}
		const light = tools.lightBetween(shade.lightBefore, shade.light, part), air = !this.quiet && (airs || tools.drifts(light)), flies = Math.min(bolt, this.fly(shown, now));
		if (part < 1) this.draw();
		else if (!this.quiet && (moves || air || flies < Infinity)) {
			clearTimeout(this.timer);
			const wait = air ? 90 : shade.smoothed ? tools.MELT_MS / 6 : tools.FRAME_MS;
			this.timer = setTimeout(() => {
				this.timer = 0;
				this.draw();
			}, Math.min(wait - now % wait, flies));
		}
		return this.light = { ...light, blur: this.slanted ? light.blur : 0 };
	}

	/** Moves on what is in the air over the levels on show. Gives how long until it is to be drawn again, in milliseconds. */
	fly(shown, now) {
		let wait = Infinity;
		const { x, z } = this.camera, reach = Math.max(6, 0.6 * this.across() * Math.max(1, this.aspect));
		for (const level of shown) {
			level.flying = [];
			if (!this.quiet && this.alpha(level) >= TRACE && level.tiles.over?.weathers.length) wait = FLY_MS;
			if (!level.flock || !level.tiles.air || this.quiet || this.alpha(level) < TRACE) continue;
			const b = level.box ?? this.box;
			const view = { left: Math.max(b.left, x - reach), right: Math.min(b.right, x + reach), top: Math.max(b.top, z - reach), bottom: Math.min(b.bottom, z + reach), upright: true };
			if (view.left >= view.right || view.top >= view.bottom) continue;
			level.flying = level.flock.step(now, view);
			wait = Math.min(wait, level.flying.length > 0 ? FLY_MS : Math.max(FLY_MS, level.flock.next - now));
		}
		return wait;
	}

	/** Rain, snow or whatever falls over a level, behind what stands in front of it. */
	renderWeather({ index, tiles, box }, m, alpha) {
		if (!tiles.over?.weathers.length || !tiles.field || this.quiet) return;
		const { gl, camera } = this, base = this.height(index), above = this.levels[index + 1], b = box ?? this.box;
		const seen = Math.max(6, 1.2 * this.across() * Math.max(1, this.aspect)), land = 1.5 * Math.max(b.right - b.left, b.bottom - b.top);
		tiles.falling ??= this.tools.weathers(gl);
		gl.depthMask(false);
		tiles.falling?.draw(tiles.over, {
			view: m, base, canvas: [this.canvas.width, this.canvas.height], scale: this.canvas.height / (2 * Math.tan(FOV / 2)),
			// A view wider than the land needs drops over the land alone.
			...(seen < land ? { middle: [camera.x, camera.z], reach: seen } : { middle: [(b.left + b.right) / 2, (b.top + b.bottom) / 2], reach: land }),
			room: above ? 0.75 * (this.height(above.index) - base) : Infinity,
			bounds: [b.left, b.top, b.right, b.bottom], round: 1, alpha, smooth: tiles.smooth, light: this.light, field: tiles.field, now: performance.now(),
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
			return [one.x, 0.006, one.y, 0, w, h * 0.6, 0.3 * Math.min(w, h), SHADOW, 0, 0, 0, 0.32];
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
			return [one.x, Math.min(one.height, room), one.y, 0, one.west ? -w : w, h, 1, 0, ...one.cut];
		}), level.airborne);
		this.sprites(level, m, alpha, [tiles.air.cloth, tiles.air.cloth], level.airborne);
		gl.depthMask(true);
	}

	/** A level's ground in the pictures of its tile set. */
	renderGround(level, m, alpha) {
		const { gl, tiles } = { gl: this.gl, tiles: level.tiles }, p = this.use('ground', m);
		this.airOf(p, tiles);
		gl.uniform1i(p.lit, 1);
		gl.uniform1f(p.y, this.height(level.index));
		gl.uniform1f(p.alpha, alpha);
		gl.uniform1f(p.side, tiles.side);
		gl.uniform1f(p.smoothed, tiles.smooth ? 1 : 0);
		gl.bindVertexArray(this.shapes.flat.bare);
		for (const { cloth, lit, box, seen } of tiles.pictures) {
			if (!seen || !cloth) continue;
			gl.uniform4f(p.box, ...box);
			gl.uniform1f(p.lamplit, lit ? 1 : 0);
			gl.activeTexture(gl.TEXTURE1);
			gl.bindTexture(gl.TEXTURE_2D, (lit ?? cloth).texture);
			gl.activeTexture(gl.TEXTURE0);
			gl.bindTexture(gl.TEXTURE_2D, cloth.texture);
			gl.drawArrays(gl.TRIANGLES, 0, this.shapes.flat.count);
		}
	}

	/** The palette's light, and the level's own, for a shader that draws its pictures. */
	airOf(p, tiles) {
		const { gl, tools, light } = this;
		tools.setAir(gl, p, light, this.quiet ? 0 : performance.now());
		if (tiles.field) tiles.field.set(p, light.haze[2]);
		else for (const name of tools.LAYER_UNIFORMS) CLEAR[name]?.(gl, p[name]);
	}

	/** What stands on it: the furthest first, so each one's soft edge lies on what is behind it. */
	renderStanding(level, m, alpha) {
		const { gl } = this, { tiles } = level, { yaw } = this.camera;
		if (!tiles.standing?.cloths) return;
		if (level.sorted === null || Math.abs(level.sorted - yaw) > 0.02) {
			level.sorted = yaw;
			const [ax, az] = [-Math.sin(yaw), -Math.cos(yaw)], far = thing => thing[0] * ax + thing[2] * az;
			level.things = instances(gl, this.shapes.flat, tiles.things.toSorted((a, b) => far(b) - far(a)).flat(), level.things);
		}
		this.sprites(level, m, alpha, tiles.standing.cloths, level.things);
	}

	/** Pictures cut from a sheet, dark and lit, that face the camera. */
	sprites({ index, tiles }, m, alpha, cloths, many) {
		const { gl } = this, { yaw } = this.camera, p = this.use('sprite', m), { right } = this.axes(), pitch = Math.min(this.camera.pitch, LEAN);
		this.airOf(p, tiles);
		gl.uniform1f(p.y, this.height(index));
		gl.uniform1f(p.alpha, alpha);
		gl.uniform1f(p.smoothed, tiles.smooth ? 1 : 0);
		gl.uniform1f(p.frame, this.step.first % 4);
		gl.uniform1f(p.melt, this.step.melt);
		gl.uniform3f(p.right, ...right);
		gl.uniform3f(p.up, -Math.sin(yaw) * Math.sin(pitch), Math.cos(pitch), -Math.cos(yaw) * Math.sin(pitch));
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
			for (const part of [level.places, level.stands, level.boxes]) this.paint(part);
			gl.colorMask(true, true, true, true);
		}
		// Under tile pictures the plain ground is further by a hair, most of all the sides seen edge-on, which would show as slivers.
		const dyed = this.laid(level) ? level.tiles.pictures.filter(one => one.cloth) : [], cloth = dyed[dyed.length >> 1]?.cloth;
		if (cloth) {
			gl.enable(gl.POLYGON_OFFSET_FILL);
			gl.uniform1i(p.above, 0);
			gl.uniform1f(p.laid, 1);
			gl.bindTexture(gl.TEXTURE_2D, cloth.texture);
		}
		gl.polygonOffset(1, 1);
		this.paint(level.places);
		gl.disable(gl.POLYGON_OFFSET_FILL);
		gl.uniform1f(p.laid, 0);
		for (const part of [level.stands, level.boxes]) this.paint(part);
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
		this.renderStanding(level, m, alpha);
		this.renderFlying(level, m, alpha);
		this.renderWeather(level, m, alpha);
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
		const { cx, cz, size: [w, d] } = this.footprint({ level, room, place }), y = this.height(level.index) + (room && !this.pictured(level, room) ? ROOM : 0);
		const middle = this.project(m, cx, y, cz);
		const corners = [[-1, -1], [1, -1], [1, 1], [-1, 1]].map(([i, j]) => this.project(m, cx + i * w / 2, y, cz + j * d / 2)).filter(Boolean);
		return middle && [middle[0], Math.min(middle[1], ...corners.map(at => at[1])) - 7];
	}

	/** The names over the drawing, most telling first: where you are, what is chosen, the levels, then rooms and places. */
	wanted(m) {
		const list = [], chosen = this.chosen;
		const add = (key, text, look, point, shift = [-0.5, -1]) => point && list.push({ key, text, look, point, shift });
		const hovered = this.hovered;
		if (hovered) add('hover', hovered.text, 'hover', this.above(m, hovered.found));
		const pin = this.pinned();
		if (pin) add('here', this.strings.here, 'here', this.project(m, ...pin.head));
		if (this.levels.length > 1) {
			// Closed up, the names would lie on the ground of wider levels: beside the whole map there is room for the chosen one's.
			const names = this.levels.toSorted((one, other) => (other.level === chosen.level) - (one.level === chosen.level));
			for (const level of names) {
				const y = this.height(level.index);
				const ends = this.edges(level).map(([x, z]) => this.project(m, x, y, z)).filter(Boolean);
				const end = ends.reduce((best, at) => !best || at[0] < best[0] ? at : best, null);
				add(`level:${level.level}`, level.name, level.level === chosen.level ? 'level m3d-label--on' : 'level', end && [Math.max(end[0] - 10, 0), end[1]], [-1, -0.5]);
			}
		}
		const near = this.camera.far < 60;
		for (const level of [...this.levels].sort((a, b) => (b.level === chosen.level) - (a.level === chosen.level))) {
			const front = level.level === chosen.level;
			if (!front && (this.spread_ < 0.3 || !near || this.alpha(level) <= TRACE)) continue;
			const y = this.height(level.index), look = front ? 'place' : 'place m3d-label--back';
			const name = (key, text, on, found, [x, up, z], lift) => add(key, text, on ? `${look} m3d-label--chosen` : look, ...on ? [this.above(m, { level, ...found })] : [this.project(m, x, up, z), [-0.5, lift]]);
			// The name of what is chosen comes first, so no other takes its room.
			const first = (list, on) => list.map(entry => [entry, on(entry)]).sort(([, one], [, other]) => other - one);
			for (const [room, on] of first(level.rooms, room => room.id === chosen.room)) name(room.id, room.people ? `${room.name} · ${room.people}` : room.name, on, { room }, [room.cx, y + ROOM, room.cz], -1.25);
			for (const [{ x, y: py, text }, on] of first(level.cells?.names ?? [], ({ x, y }) => front && chosen.place?.x === x && chosen.place.y === y)) {
				// From far off, only the name of what is chosen.
				if (!near && !on) break;
				const [cx, cz] = placeCentre(this.kind, x, py);
				name(`${level.level}:${x},${py}`, text, on, { place: { x, y: py } }, [cx, y, cz], -1.1);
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
		let pressed = null;
		on(canvas, 'contextmenu', event => event.preventDefault());
		on(canvas, 'pointerdown', event => {
			canvas.setPointerCapture(event.pointerId);
			this.pointers.set(event.pointerId, at(event));
			pressed = this.pointers.size === 1 ? { from: at(event), drags: false, pans: event.button === 2 || event.button === 1 || event.shiftKey } : null;
			this.hover(null);
		});
		on(canvas, 'pointermove', event => {
			const now = at(event), was = this.pointers.get(event.pointerId);
			if (!was) {
				if (event.pointerType === 'mouse') this.hover(this.under(...now));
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
			pressed.drags = true;
			this.pointers.set(event.pointerId, now);
			(pressed.pans ? this.pan : this.orbit).call(this, now[0] - was[0], now[1] - was[1]);
			this.moved();
		});
		const lift = event => {
			this.pointers.delete(event.pointerId);
			if (event.type === 'pointerup' && pressed && !pressed.drags && event.button === 0) this.pick(this.under(...at(event)));
			pressed = null;
		};
		on(canvas, 'pointerup', lift);
		on(canvas, 'pointercancel', lift);
		on(canvas, 'pointerleave', () => this.hover(null));
		// The page keeps its own scrolling: the wheel zooms with Ctrl, as on the flat map, or once the drawing has the focus.
		on(canvas, 'wheel', event => {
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
			for (const level of this.levels) level.places = level.boxes = level.stands = level.shadows = level.marks = level.decals = level.sheet = level.things = level.shades = level.airborne = level.tiles = null;
			this.detail = 0;
			if (!this.scene) return;
			this.loadPicture();
			this.build();
			void this.dotnet.invokeMethodAsync('Restored');
		});
		this.watcher = new MutationObserver(() => this.retheme());
		this.watcher.observe(document.documentElement, { attributes: true });
		this.watcher.observe(document.head, { childList: true });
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

const dot = (a, b) => a[0] * b[0] + a[1] * b[1] + a[2] * b[2];


/** What a shader reads for a level with no light, fog or darkness of its own. Two kinds of texture may not share a unit. */
const none4 = (gl, at) => gl.uniform4f(at, 0, 0, 0, 0);
const CLEAR = {
	lamps: (gl, at) => gl.uniform1i(at, 2), fogs: (gl, at) => gl.uniform1i(at, 3), wets: (gl, at) => gl.uniform1i(at, 4), wetAll: none4, field: none4, dark: none4, fogAll: none4,
	fogInk: (gl, at) => gl.uniform4fv(at, new Float32Array(16)), veils: (gl, at) => gl.uniform4fv(at, new Float32Array(16)), flash: (gl, at) => gl.uniform1f(at, 0),
};

function program(gl, vertex, fragment) {
	const made = gl.createProgram();
	for (const [type, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) {
		const shader = gl.createShader(type);
		gl.shaderSource(shader, source);
		gl.compileShader(shader);
		if (!gl.getShaderParameter(shader, gl.COMPILE_STATUS) && !gl.isContextLost()) throw new Error(gl.getShaderInfoLog(shader));
		gl.attachShader(made, shader);
	}
	gl.linkProgram(made);
	const uniforms = Array.from({ length: gl.getProgramParameter(made, gl.ACTIVE_UNIFORMS) ?? 0 }, (_, at) => gl.getActiveUniform(made, at).name.replace('[0]', ''));
	return Object.fromEntries([['program', made], ...uniforms.map(name => [name, gl.getUniformLocation(made, name)])]);
}

/** A shape's own corners, and an array that draws it once with nothing beside them. */
function shape(gl, data) {
	const buffer = gl.createBuffer(), bare = gl.createVertexArray();
	gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
	gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
	const made = { buffer, count: data.length / 11, bare };
	gl.bindVertexArray(bare);
	shapeAttributes(gl, made);
	return made;
}

function shapeAttributes(gl, { buffer }) {
	gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
	for (const [slot, size, offset] of [[0, 3, 0], [1, 3, 12], [2, 1, 24], [6, 2, 28], [7, 2, 36]]) {
		gl.enableVertexAttribArray(slot);
		gl.vertexAttribPointer(slot, size, gl.FLOAT, false, 44, offset);
	}
}

/** Many of one shape, twelve numbers each: three groups of four, as the shaders read them. */
function instances(gl, of, data, before) {
	const array = before?.array ?? gl.createVertexArray(), buffer = before?.buffer ?? gl.createBuffer();
	gl.bindVertexArray(array);
	shapeAttributes(gl, of);
	gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
	gl.bufferData(gl.ARRAY_BUFFER, new Float32Array(data), gl.DYNAMIC_DRAW);
	for (let group = 0; group < 3; group++) {
		gl.enableVertexAttribArray(3 + group);
		gl.vertexAttribPointer(3 + group, 4, gl.FLOAT, false, 48, group * 16);
		gl.vertexAttribDivisor(3 + group, 1);
	}
	gl.bindVertexArray(null);
	return { array, buffer, count: of.count, many: data.length / 12 };
}
