// The shaders of the 3D view.

/** What an instance of a prism is, as its shader reads it: plain ground, ground a lock closes, a room, a pane of glass. */
export const PLAIN = 0, STRIPED = 1, STANDING = 2, GLASS = 3;

/** What a mark on a level is, as its shader reads it: a shadow, the outline of what is chosen, the glow around it, the outline under the pointer. */
export const SHADOW = 0, OUTLINE = 1, GLOW = 2, UNDER = 3;

export const PRISM = `#version 300 es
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
	// Raised ground goes down to the underside of its level.
	float base = slab ? -thick : at.y, tall = slab ? thick + at.y : size.y;
	vec3 turned = vec3(c * n.x - s * n.z, n.y, s * n.x + c * n.z);
	float light = n.y > 0.5 ? 1.0 : 0.68 + 0.14 * dot(turned, normalize(vec3(-0.6, 0.0, 1.0)));
	vColour = vec4(colour.rgb * light, colour.a * alpha); vLight = light;
	vEdge = (1.0 - rim) * length(side * size.xz);
	vTop = n.y; vTall = p.y; vPlace = flat2; vLocal = local; vRoom = vec3(0.5 * size.xz, round); vIs = size.w;
	gl_Position = view * vec4(flat2.x, y + base + p.y * tall, flat2.y, 1.0);
}`;

// Lines are as wide as they are in cells, and fainter rather than thinner once that is less than a pixel.
export const PRISM_INK = `#version 300 es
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
		// Under tile pictures the ground is as dark as they are, on the whole: the mean of the smallest copy of one, which
		// may be empty where the land ends.
		vec4 mean = vec4(0.0);
		for (int i = 0; i < 16; i++) mean += textureLod(above, (vec2(i & 3, i >> 2) + 0.5) / 4.0, 16.0);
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

export const MARK = `#version 300 es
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
export const MARK_INK = `#version 300 es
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

export const BEAM = `#version 300 es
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

export const BEAM_INK = `#version 300 es
precision mediump float; in vec4 vColour; out vec4 pixel; void main() { pixel = vColour; }`;

export const DECAL = `#version 300 es
layout(location=0) in vec3 p;
layout(location=3) in vec4 at; layout(location=4) in vec4 uv; layout(location=5) in vec4 colour;
uniform mat4 view; uniform float y; uniform float alpha; out vec2 vUv; out vec4 vColour;
void main() {
	vUv = uv.xy + (p.xz + 0.5) * uv.zw; vColour = vec4(colour.rgb, colour.a * alpha);
	gl_Position = view * vec4(at.x + p.x * at.w, y + at.y, at.z + p.z * at.w, 1.0);
}`;

export const DECAL_INK = `#version 300 es
precision mediump float; in vec2 vUv; in vec4 vColour; uniform sampler2D icons; out vec4 pixel;
void main() { float a = texture(icons, vUv).a * vColour.a; pixel = vec4(vColour.rgb * a, a); }`;

export const PICTURE = `#version 300 es
layout(location=0) in vec3 p; uniform mat4 view; uniform float y; uniform vec2 size; out vec2 vUv;
void main() { vUv = p.xz + 0.5; gl_Position = view * vec4((p.x + 0.5) * size.x, y, (p.z + 0.5) * size.y, 1.0); }`;

export const PICTURE_INK = `#version 300 es
precision mediump float; in vec2 vUv; uniform sampler2D picture; out vec4 pixel; void main() { pixel = texture(picture, vUv); }`;

// The ground of a tile set: its pictures laid on a level. A pixel of a tile keeps its edges however near it is.
export const GROUND = `#version 300 es
layout(location=0) in vec3 p; uniform mat4 view; uniform float y; uniform vec4 box; uniform float side; out vec2 at, place; out float vHeight;
void main() {
	vHeight = 0.0; at = (p.xz + 0.5) * side; place = box.xy + (p.xz + 0.5) * box.zw;
	gl_Position = view * vec4(place.x, y + 0.002, place.y, 1.0);
}`;

// Gives a point of something that leans back by `up`, `high` above its foot, the depth it has standing upright, so that it does not go into what is behind it.
const UPRIGHT = `uniform vec3 ahead; uniform float nearer;
vec4 upright(vec3 point, float high) {
	vec4 leans = view * vec4(point, 1.0), stands = view * vec4(point - ahead * (high * nearer), 1.0);
	return vec4(leans.xy, stands.z / stands.w * leans.w, leans.w);
}`;

// The top of a wall: a part of the ground's picture, its left, top, width and depth in places, lifted as high as the wall is and the ground under it, leaning as `up` does.
export const WALL_TOP = `#version 300 es
layout(location=0) in vec3 p; layout(location=3) in vec4 wall; layout(location=4) in vec4 ground;
uniform mat4 view; uniform float y, side, tall; uniform vec4 box; uniform vec3 up; out vec2 at, place; out float vHeight; ${UPRIGHT}
void main() {
	place = wall.xy + (p.xz + 0.5) * wall.zw; at = (place - box.xy) / box.zw * side; vHeight = (ground.x + tall) * 16.0;
	gl_Position = upright(vec3(place.x, y + ground.x + 0.003, place.y) + up * tall, tall);
}`;

// The same on raised places, each drawn by itself: `at` is its middle and how high it is, `size` its width and depth.
export const RAISED = `#version 300 es
layout(location=0) in vec3 p; layout(location=3) in vec4 lift; layout(location=4) in vec4 size;
uniform mat4 view; uniform float y; uniform vec4 box; uniform float side; out vec2 at, place; out float vHeight;
void main() {
	vHeight = 0.0; place = lift.xz + p.xz * size.xz; at = (place - box.xy) / box.zw * side;
	gl_Position = view * vec4(place.x, y + lift.y + p.y * size.y + 0.002, place.y, 1.0);
}`;

const CRISP = `
uniform float smoothed;
vec2 crisp(vec2 p, vec2 size) {
	vec2 step1 = fwidth(p);
	if (smoothed > 0.5 || max(step1.x, step1.y) >= 1.0) return p / size;
	vec2 first = floor(p - 0.5) + 0.5;
	return (first + clamp((p - first - 0.5) / max(step1, vec2(0.0001)) + 0.5, 0.0, 1.0)) / size;
}`;

export const groundInk = (air, raised = false) => `#version 300 es
precision highp float; precision highp int; in vec2 at, place; in float vHeight; uniform sampler2D picture, lit; uniform float side, alpha, lamplit; out vec4 pixel;
${air}${CRISP}
void main() {
	float soft = max(smoothed, step(1.0, fwidth(at.x)));
	vec2 on = place * 16.0, from = crisp(at, vec2(side));
	vec4 lamp = lampAt(on, soft), c = mix(texture(picture, from), texture(lit, from), lamplit * lamp.a);
	if (c.a < 0.004${raised ? ' || at.x < 0.0 || at.y < 0.0 || at.x >= side || at.y >= side' : ''}) discard;
	pixel = vec4(layered(aired(c.rgb / c.a, on, soft), on, soft, lamp, vHeight), 1.0) * c.a * alpha;
}`;

// A side of high ground, in the strip its tile set has for cliffs: `foot` is its middle, `wall` its length, its height at one end and the way it faces, `cut`
// the strip on its sheet in pixels, and `grain` how many of those there are to a place. At the other end the foot is `foot.w` higher and the side `wall.w` higher.
export const CLIFF = `#version 300 es
layout(location=0) in vec3 p;
layout(location=3) in vec4 foot; layout(location=4) in vec4 wall; layout(location=5) in vec4 cut;
uniform mat4 view; uniform float y, grain; out vec2 along; out float tall; flat out float light; flat out vec4 part; flat out vec2 vFoot;
void main() {
	float c = cos(wall.z), s = sin(wall.z), down = p.z + 0.5;
	vec2 side = vec2(-s, c), at = foot.xz + side * p.x * wall.x;
	float end = p.x + 0.5, high = wall.y + wall.w * end;
	along = vec2(dot(at, side), down * high) * grain; tall = high * grain; part = cut; vFoot = foot.xz * 16.0;
	// The south side is lit, those to the east and north are not.
	light = 0.8 + 0.2 * s - 0.08 * c;
	gl_Position = view * vec4(at.x, y + foot.y + foot.w * end + (1.0 - down) * high, at.y, 1.0);
}`;

// The top and the foot of the strip stay as they are, and its middle is repeated or left out to fit.
export const cliffInk = air => `#version 300 es
precision highp float; precision highp int; in vec2 along; in float tall; flat in float light; flat in vec4 part; flat in vec2 vFoot;
uniform sampler2D picture; uniform float alpha; out vec4 pixel;
${air}
uniform float smoothed, frame;
vec4 strip(vec2 at, vec2 size) { return textureLod(picture, (part.xy + clamp(floor(at) + 0.5, vec2(0.5), size - 0.5)) / vec2(textureSize(picture, 0)), 0.0); }
// Water that falls: part.w is how many frames it has, less than 0. Each is a tile of streaks that repeats, and a quarter of one with the spray at the foot.
vec4 falling() {
	float side = part.z, spray = floor(0.25 * side), first = mod(frame, -part.w) * (side + spray), x = mod(along.x, side), up = tall - along.y;
	vec2 size = vec2(side, (side + spray) * -part.w);
	if (along.y < max(1.0, floor(side / 24.0))) return strip(vec2(x, first + side + spray - 1.0), size);
	vec4 foam = up < spray ? strip(vec2(x, first + side + spray - 1.0 - floor(up)), size) : vec4(0.0);
	return foam + strip(vec2(x, first + mod(along.y, side)), size) * (1.0 - foam.a);
}
void main() {
	float rows = min(tall, part.w), top = 0.5 * rows, row = along.y;
	if (row > tall - top) row = part.w - (tall - row);
	else if (row > top) row = 0.25 * part.w + mod(row - top, 0.5 * part.w);
	vec4 c = part.w < 0.0 ? falling() : strip(vec2(mod(along.x, part.z), clamp(row, 0.0, part.w - 0.5)), part.zw);
	if (c.a < 0.5) discard;
	pixel = vec4(layered(aired(c.rgb / c.a * light, vFoot, 1.0), vFoot, 1.0, lampAt(vFoot, 1.0), 0.0), 1.0) * alpha;
}`;

// The road on a high bridge, level over its place: `at` is its middle and how high it is, `size` its width and depth, and `cut` its part of the sheet.
export const DECK = `#version 300 es
layout(location=0) in vec3 p; layout(location=3) in vec4 lift; layout(location=4) in vec4 size; layout(location=5) in vec4 cut;
uniform mat4 view; uniform float y;
out vec2 at, next; out float vHeight, vOver; flat out vec4 part, partNext; flat out float vShade; out float vLamps; out vec2 vFoot;
void main() {
	vec2 way = p.xz + 0.5, on = lift.xz + p.xz * size.xz;
	part = partNext = cut; at = next = cut.xy + way * cut.zw;
	vLamps = 0.0; vOver = vShade = 1.0; vFoot = on * 16.0; vHeight = 0.0;
	gl_Position = view * vec4(on.x, y + lift.y + 0.003, on.y, 1.0);
}`;

// What stands on that ground or is in the air over it, facing the camera from its foot: `size` is its width and height in places, how many frames it
// has and how far apart they are on the sheet; `cut` its part of the sheet in pixels; `off` moves a slice to the right, up and back, in places.
export const SPRITE = `#version 300 es
layout(location=0) in vec3 p;
layout(location=3) in vec4 foot; layout(location=4) in vec4 size; layout(location=5) in vec4 cut; layout(location=8) in vec4 off; layout(location=9) in vec4 lamps;
uniform mat4 view; uniform float y, frame, turned, solid, shade; uniform vec3 right, up, back; ${UPRIGHT}
out vec2 at, next; out float vHeight, vOver; flat out vec4 part, partNext; flat out float vShade; out float vLamps; out vec2 vFoot;
void main() {
	vec2 way = p.xz + 0.5; vShade = 1.0;
	float phase = floor(foot.w / 8.0), first = mod(frame + phase, size.z), second = mod(frame + phase + 1.0, size.z);
	part = cut + vec4(0.0, first * size.w, 0.0, 0.0); partNext = cut + vec4(0.0, second * size.w, 0.0, 0.0);
	at = part.xy + way * cut.zw; next = partNext.xy + way * cut.zw;
	vLamps = mod(foot.w, 8.0) / 4.0; vFoot = foot.xz * 16.0;
	float high = (1.0 - way.y) * size.y;
	vec3 stands = vec3(foot.x, y + 0.004 + foot.y, foot.z);
	if (solid > 0.5) {
		// A part of a building: off holds how much higher the far side of a slope is, or how high the roof is over the left and right edges, and lamps the light at its corners.
		vec3 point = stands + right * (p.x * size.x) + up * high + vec3(0.0, off.z * (1.0 - way.y), 0.0);
		// The lamps light each part of a building by how near it is to them, as they do the ground.
		vFoot = point.xz * 16.0; vLamps = mix(mix(lamps.z, lamps.w, way.x), mix(lamps.x, lamps.y, way.x), way.y) / 4.0;
		vShade = shade; vHeight = (point.y - y) * 16.0; vOver = off.x == 0.0 && off.y == 0.0 ? 1.0 : mix(off.x, off.y, way.x) - high;
		gl_Position = view * vec4(point, 1.0);
		return;
	}
	float lying = max(off.w, 0.0), above = off.y + high * (1.0 - lying);
	vHeight = (foot.y + off.y + high) * 16.0; vOver = 1.0;
	// How far what does not face the camera is turned.
	float turn = off.w < -1.5 ? turned : 0.0;
	vec3 along = off.w < 0.0 ? vec3(cos(turn), 0.0, -sin(turn)) : right, behind = off.w < 0.0 ? vec3(-sin(turn), 0.0, -cos(turn)) : back;
	gl_Position = upright(stands + behind * (off.z + high * lying) + along * (off.x + p.x * size.x) + up * above, above);
}`;

// A part of a wall's side: `wall` is where it starts on the floor and how far it goes east and south, `is` how high it is, how light and how high the ground under it is, and `cut` its
// part of the sheet.
export const WALL_SIDE = `#version 300 es
layout(location=0) in vec3 p; layout(location=3) in vec4 wall; layout(location=4) in vec4 is; layout(location=5) in vec4 cut;
uniform mat4 view; uniform float y; uniform vec3 up; ${UPRIGHT}
out vec2 at, next; out float vHeight, vOver; flat out vec4 part, partNext; flat out float vShade; out float vLamps; out vec2 vFoot;
void main() {
	vec2 way = p.xz + 0.5, on = wall.xy + way.x * wall.zw;
	part = partNext = cut; at = next = cut.xy + way * cut.zw;
	float high = (1.0 - way.y) * is.x;
	vLamps = 0.0; vOver = 1.0; vShade = is.y; vFoot = on * 16.0; vHeight = (is.z + high) * 16.0;
	gl_Position = upright(vec3(on.x, y + is.z + 0.003, on.y) + up * high, high);
}`;

// A solid thing: `p` is a point of it, to the east, up and to the north, in pixels of its picture, `sheet` the part of the sheet its picture is in, `uv` where on the
// sheet the point is, and `size` how many places a pixel is across and up, and how many frames it has.
export const BLOCK = `#version 300 es
layout(location=0) in vec3 p; layout(location=1) in vec3 n; layout(location=2) in float tall; layout(location=6) in vec2 uv; layout(location=7) in vec2 light;
layout(location=3) in vec4 foot; layout(location=4) in vec4 size;
uniform mat4 view; uniform float y, frame;
out vec2 at, next; out float vHeight, vOver; flat out vec4 part, partNext; flat out float vShade; out float vLamps; out vec2 vFoot;
void main() {
	float phase = floor(foot.w / 8.0), first = mod(frame + phase, size.z), second = mod(frame + phase + 1.0, size.z);
	part = vec4(n, tall) + vec4(0.0, first * tall, 0.0, 0.0); partNext = vec4(n, tall) + vec4(0.0, second * tall, 0.0, 0.0);
	at = uv + vec2(0.0, first * tall); next = uv + vec2(0.0, second * tall);
	vec3 point = vec3(foot.x + p.x * size.x, y + 0.004 + foot.y + p.y * size.y, foot.z - p.z * size.y);
	vLamps = mod(foot.w, 8.0) / 4.0; vOver = 1.0; vShade = light.x; vFoot = point.xz * 16.0; vHeight = p.y * size.y * 16.0;
	gl_Position = view * vec4(point, 1.0);
}`;

export const spriteInk = air => `#version 300 es
precision highp float; precision highp int; in vec2 at, next; in float vHeight, vOver; flat in vec4 part, partNext; flat in float vShade; in float vLamps; in vec2 vFoot;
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
	if (vOver < 0.0) discard;
	vec4 lamp = lampAt(vFoot, 1.0);
	float lamps = max(vLamps, lamp.a);
	vec4 c = mix(seen(at, part, lamps), seen(next, partNext, lamps), melt);
	float cover = smoothed > 0.5 ? c.a : clamp((c.a - 0.5) / max(fwidth(c.a), 0.004) + 0.5, 0.0, 1.0);
	if (cover < 0.02) discard;
	pixel = vec4(layered(aired(vShade * c.rgb / max(c.a, 0.004), vFoot, 1.0), vFoot, 1.0, lamp, vHeight), 1.0) * cover * alpha;
}`;
