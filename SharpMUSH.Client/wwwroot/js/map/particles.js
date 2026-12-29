// Rain, snow, smoke and whatever else is made of many small things in the air over a level, for every view that draws a map with
// WebGL 2. Each is numbers alone, the settings of an effect's `particles`, and maybe a small picture, so one shader draws them all. Nothing is kept from one frame to the
// next: where a drop is follows from its number and the time, over ground that it stays with as the view moves.

import { program, squares, texture } from './gl.js';
import { LYING, OVER } from './effects.js';
import { scripts } from './scripts.js';

/** The tiles across and down that drops are strewn over before they repeat, at their own size, and the least the view leaves of them. */
const FIELD = 64, ROOM = 46;
/** The tiles an effect's count is for. */
const COUNTED = 48 * 32;
/** The least that drops shrink to as the view comes nearer. */
const NEAREST = 0.5;
const SHAPES = { streak: 0, grain: 1, flake: 2, spark: 3, picture: 4, shaft: 5 };
/** The texture unit that a picture is on: the first are the pictures', the palette's and the effects'. */
const UNIT = 4;

/** How much larger than their own size drops are over a view this many tiles across or down, so they are as many and as large on the screen however far it is. */
export const strewn = tiles => Math.max(NEAREST, 2 ** Math.ceil(Math.log2(Math.max(tiles, 1) / ROOM)));

// `view` takes tiles to the canvas, `scale` is the pixels of a tile one away, and `shone` gives a colour the light at a place on the ground, `high` over it.
const AIR = `
uniform mat4 view; uniform float base, time, scale, pale; uniform vec2 canvas;${LYING}
vec3 shone(vec3 colour, vec2 ground, Covers over, float high) {
    // Lamps light only what is near the ground.
    vec4 lamp = lampOn(ground * 16.) * (1. - smoothstep(1., 5., high));
    vec3 dim = mix(tinted(over) * pale, vec3(1.), .45);
    return colour * mix(mix(dim, vec3(1.), .6 * lamp.a) + .5 * lamp.rgb, vec3(1.1), .7 * flash);
}`;

// `size` is a drop's width and length in tiles and how far it sways; `goes` its wind, its fall, how high it starts and how long it
// takes to come down; `cut` a picture's height for its width, its frames and how many of them a second. `strewn` is the middle of the view, how far drops are strewn and how much larger they are.
const DROP = `#version 300 es
precision highp float; precision highp int;
uniform float seed, ring, round; uniform int shape, on;
uniform vec3 size, strewn, colour; uniform vec4 goes, bounds; uniform vec3 cut;${AIR}
out vec2 way; flat out vec4 ink; flat out float wide; flat out float frame;
vec4 chance(uint one, uint turn) {
    uvec4 v = uvec4(one, turn, uint(seed), 77u) * 1664525u + 1013904223u;
    v += v.yzwx * v.wxyz; v ^= v >> 16u; v += v.yzwx * v.wxyz;
    return vec4(v >> 8u) / 16777216.;
}
void hide() { gl_Position = vec4(2., 2., 2., 1.); }
void main() {
    vec2 corner = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1.;
    way = corner; ink = vec4(0.); wide = 1.; frame = 0.;
    uint one = uint(gl_InstanceID);
    vec4 own = chance(one, 0u);
    float turns = time / goes.w + own.x, turn = floor(turns), gone = turns - turn, age = gone * goes.w;
    // A ring lies where the drop before this one came down.
    vec4 spot = chance(one, uint(turn) + (ring > .5 ? 0u : 1u));
    float high = goes.y > 0. ? goes.z * (1. - gone) : goes.y < 0. ? goes.z * gone : goes.z * (.25 + .75 * own.y);
    vec2 ground = spot.xy * strewn.z + vec2(goes.x * (goes.y > 0. ? age - goes.w : age), 0.);
    ground += size.z * vec2(sin(age * 1.7 + own.z * 6.28), .6 * sin(age * 1.1 + own.w * 6.28));
    if (ring > .5) { ground = spot.xy * strewn.z; high = 0.; }
    ground += strewn.z * floor((strewn.xy - ground) / strewn.z + .5);
    if (ground.x < bounds.x || ground.y < bounds.y || ground.x > bounds.z || ground.y > bounds.w) { hide(); return; }
    Covers over = coversOn(ground * 16.);
    float here = lies(over, on);
    float shows = smoothstep(.1 + .7 * spot.z, .2 + .7 * spot.z, here);
    vec3 foot = vec3(ground.x, base + high, ground.y);
    vec4 at = view * vec4(foot, 1.);
    if (shows <= 0. || at.w <= 0.) { hide(); return; }
    if (ring > .5) {
        float part = age / .38;
        if (part > 1. || own.y > .55) { hide(); return; }
        float reach = size.x * (1.5 + 5. * part);
        wide = part;
        ink = vec4(1., 1., 1., .55 * (1. - part) * shows);
        gl_Position = view * vec4(foot + vec3(corner.x, 0., corner.y * round) * reach, 1.);
    } else {
        float across = size.x * (.7 + .6 * own.w) * scale / at.w, thin = max(across, 1.2);
        shows *= min(1., across / thin) * min(1., gone * 6.);
        if (goes.y <= 0. || shape != 0) shows *= min(1., (1. - gone) * 6.);
        ink = vec4(1., 1., 1., shows);
        wide = thin;
        if (shape == 5) {
            // It fades towards the edge of the land, so none of it falls on the page beside.
            vec2 inside = min(ground - bounds.xy, bounds.zw - ground - vec2(size.y, 0.));
            ink.a *= clamp(min(inside.x, inside.y) * .5, 0., 1.);
            // It stands on the ground and leans over by its length.
            vec4 head = view * vec4(foot + vec3(size.y, goes.z - high, 0.), 1.), end = corner.y > 0. ? head : view * vec4(foot - vec3(0., high, 0.), 1.);
            gl_Position = end + vec4(corner.x * thin / canvas.x * end.w, 0., 0., 0.);
            ink.a *= pow(.5 + .5 * sin(time * .35 + own.w * 6.28), 1.5);
        } else if (shape == 0) {
            vec3 speed = vec3(goes.x, -goes.y, 0.);
            vec4 tail = view * vec4(foot - normalize(speed) * size.y * (.7 + .6 * own.w), 1.);
            vec2 along = (at.xy / at.w - tail.xy / tail.w) * canvas;
            along = length(along) < .001 ? vec2(0., 1.) : normalize(along);
            vec4 end = corner.y > 0. ? at : tail;
            gl_Position = end + vec4(vec2(-along.y, along.x) * corner.x * thin / canvas * end.w, 0., 0.);
        } else {
            float reach = shape == 3 ? 2.6 : 1.;
            if (goes.y == 0.) ink.a *= pow(.5 + .5 * sin(time * (.9 + .8 * own.z) + own.w * 6.28), 2.);
            vec2 tall = vec2(1.);
            if (shape == 4) {
                tall.y = cut.x;
                frame = mod(floor(time * cut.z * (.8 + .4 * own.w) + own.y * cut.y), cut.y);
                // Half of them are seen from the other side.
                if (own.z > .5) way.x = -way.x;
            }
            gl_Position = at + vec4(corner * tall * thin * reach / canvas * at.w, 0., 0.);
        }
    }
    ink.rgb = shape == 3 || shape == 5 ? colour : shone(colour, ground, over, high);
}`;

const DROP_INK = `#version 300 es
precision highp float; precision highp int; precision highp sampler2DArray; uniform int shape; uniform float ring, soft, alpha; uniform sampler2DArray art;
in vec2 way; flat in vec4 ink; flat in float wide; flat in float frame; out vec4 shown;
void main() {
    if (shape == 4 && ring < .5) {
        shown = texture(art, vec3(way.x * .5 + .5, .5 - way.y * .5, frame)) * vec4(ink.rgb, 1.) * ink.a * alpha;
        if (shown.a < .004) discard;
        return;
    }
    float part, r = length(way);
    if (shape == 0 && ring < .5 && wide > 2.5) {
        // One wide enough to have a shape runs from a point to a round head.
        float along = way.y * .5 + .5, head = max(0., along - .92) / .08;
        if (abs(way.x) > min(along / .92, 1.) * sqrt(1. - head * head)) discard;
    }
    if (ring > .5) part = smoothstep(.55, .8, r) * (1. - smoothstep(.85, 1., r));
    else if (shape == 0) part = .85 * (way.y * .5 + .5) * (soft > .5 ? 1. - way.x * way.x : 1.);
    else if (shape == 5) part = pow(1. - way.x * way.x, 1.6) * smoothstep(-1., -.4, way.y) * (1. - smoothstep(-.2, 1., way.y));
    // Over pixel art a flake is a few pixels, with its corners off once it has any to spare.
    else if (shape == 3) { float near = max(0., 1. - r); part = min(1., near * near * .6 + smoothstep(.45, .25, r)); }
    else if (soft < .5) part = wide > 5. && abs(way.x) > .34 && abs(way.y) > .34 ? 0. : 1.;
    else part = shape == 1 ? smoothstep(1., .75, r) : 1. - smoothstep(.2, 1., r);
    part *= ink.a * alpha;
    if (part < .004) discard;
    // A light covers what is behind it less than it adds to it.
    shown = vec4(ink.rgb * part, shape == 3 ? part * .9 : shape == 5 ? part * .4 * max(ink.r, max(ink.g, ink.b)) : part);
}`;

// A puff of smoke, `at` the foot of what it rises from, how high it starts and how far it goes; `like` how wide it gets, how it leans, and when it and its column set out.
// One close to the reader is large, and shows less.
const PUFF = `#version 300 es
precision highp float; precision highp int;
in vec2 corner; in vec4 at; in vec4 colour; in vec4 like; uniform float room, blows;${AIR}
out vec2 way; flat out vec4 ink; flat out vec2 kind;
void main() {
    float rise = min(at.w, max(room - at.z, .1)), life = 2.5 + 2. * rise, own = fract(like.z * 7. + like.w * 5.3);
    float age = fract(time / life + like.z + like.w), lean = clamp(like.y + blows, -1.5, 1.5);
    vec3 spot = vec3(at.x + rise * lean * age * age + .16 * like.x * age * sin(time * .7 + own * 6.28), base + at.z + rise * age * (1. - .25 * abs(lean) * age), at.y);
    vec4 to = view * vec4(spot, 1.);
    float across = like.x * mix(.22, 1., age) * (.8 + .4 * own) * scale / to.w;
    way = corner; kind = vec2(across, own);
    ink = vec4(shone(colour.rgb, at.xy, coversOn(at.xy * 16.), at.z), colour.a * smoothstep(0., .1, age) * (1. - age) * min(1., across / 1.5) * (1. - smoothstep(.16, .4, across / canvas.y)));
    gl_Position = to.w <= 0. || ink.a <= 0. ? vec4(2., 2., 2., 1.) : to + vec4(corner * max(across, 1.5) / canvas * to.w, 0., 0.);
}`;

const PUFF_INK = `#version 300 es
precision highp float; uniform float soft, alpha; in vec2 way; flat in vec4 ink; flat in vec2 kind; out vec4 shown;
void main() {
    float turn = atan(way.y, way.x), r = length(way) * (1. + .1 * sin(turn * 3. + kind.y * 40.) + .07 * sin(turn * 5. - kind.y * 23.));
    // Over pixel art a puff thins towards its edge in three steps.
    float body = 1. - smoothstep(.1, 1., r), part = ink.a * (soft > .5 ? 1.1 * body : ceil(body * 3. - .15) / 3. * .8);
    part *= alpha;
    if (part < .004) discard;
    shown = vec4(ink.rgb * part, part);
}`;

/** How long a picture that could not be read waits to be asked for again, in milliseconds: twice as long each time. */
const AGAIN = 15000;

/**
 * What draws a level's particles, and over them what plugins draw: `draw(made, at)` with what laid() gives, and where: `view` the matrix from tiles east, up and south to
 * the canvas, `base` how high the ground is, `canvas` its size in pixels, `scale` the pixels of a tile one away, `middle` of the view and
 * its `reach` across or down in tiles, `room` how high the air is, `bounds` of the land, `round` how round a ring on the ground looks,
 * `alpha`, `smooth`, `light` the palette's, `field` the level's from fields(), `now` in milliseconds, and `seen` what sighted() gives,
 * to leave out what is out of view, or null to draw all. It leaves blending as it was given, for
 * a view to choose what lies under. Null when the browser cannot.
 */
export function particles(gl) {
    const drop = program(gl, DROP, DROP_INK), puff = program(gl, PUFF, PUFF_INK, ['corner', 'at', 'colour', 'like']);
    if (!drop || !puff) return null;
    const empty = gl.createVertexArray(), puffs = squares(gl, 4, 4, 4), arts = new Map(), missed = new Map(), drawing = scripts(gl);
    let gone = false, smoking = null;

    /** A picture's frames, each a sheet of its own so that none shows at another's edge; null until they are here. */
    function art({ address, width, height, frames }) {
        if (missed.get(address)?.until < performance.now() && !arts.get(address)) arts.delete(address);
        if (!arts.has(address)) {
            arts.set(address, null);
            fetch(address).then(answer => answer.ok ? answer.blob() : Promise.reject(new Error(String(answer.status))))
                .then(blob => Promise.all(Array.from({ length: frames }, (_, at) => createImageBitmap(blob, 0, at * height, width, height, { premultiplyAlpha: 'premultiply' }))))
                .then(sheets => {
                    if (!gone && !gl.isContextLost()) arts.set(address, upload(sheets, width, height));
                    for (const sheet of sheets) sheet.close();
                }).catch(error => {
                    const wait = Math.min(AGAIN * 2 ** (missed.get(address)?.times ?? 0), 64 * AGAIN);
                    missed.set(address, { times: (missed.get(address)?.times ?? 0) + 1, until: performance.now() + wait });
                    console.error(`The picture ${address} of a map effect cannot be read:`, error);
                });
        }
        return arts.get(address);
    }

    function upload(sheets, width, height) {
        const kind = gl.TEXTURE_2D_ARRAY, made = texture(gl, { unit: UNIT, kind });
        gl.texStorage3D(kind, Math.floor(Math.log2(Math.max(width, height))) + 1, gl.RGBA8, width, height, sheets.length);
        sheets.forEach((sheet, at) => gl.texSubImage3D(kind, 0, 0, 0, at, width, height, 1, gl.RGBA, gl.UNSIGNED_BYTE, sheet));
        gl.generateMipmap(kind);
        gl.texParameteri(kind, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
        gl.activeTexture(gl.TEXTURE0);
        return made;
    }

    return {
        draw(made, { view, base = 0, canvas, scale, middle, reach, room = Infinity, bounds = null, round, alpha = 1, smooth, light, field, now, seen = null }) {
            if (seen ? seen.particles.includes(true) : made.particles.length > 0) this.strew(made, { view, base, canvas, scale, middle, reach, room, bounds, round, alpha, smooth, light, field, now, seen });
            if (seen ? seen.plumes : made.plumes.length > 0) this.smoke(made, { view, base, canvas, scale, room, alpha, smooth, light, field, now });
            drawing.draw(made.scripts, { matrix: view, base, canvas, middle, reach, bounds, alpha, now });
        },
        /** Ends the plugins' scripts, once nothing is left in the air. */
        rest() { drawing.draw([], {}); },
        /** What every program here is told. */
        tell(at, { view, base, canvas, scale, alpha, smooth, light, field, now }) {
            gl.useProgram(at.program);
            gl.uniformMatrix4fv(at.view, false, view);
            gl.uniform1f(at.base, base);
            gl.uniform1f(at.time, now / 1000 % 3600);
            gl.uniform2f(at.canvas, ...canvas);
            gl.uniform1f(at.scale, scale);
            gl.uniform1f(at.alpha, alpha);
            gl.uniform1f(at.soft, smooth ? 1 : 0);
            gl.uniform1f(at.pale, light.haze[2]);
            field.set(at, light.haze[2]);
        },
        smoke(made, at) {
            this.tell(puff, at);
            gl.uniform1f(puff.room, Math.min(at.room, 1000));
            gl.uniform1f(puff.blows, made.wind);
            if (smoking !== made.plumes) puffs.fill(smoking = made.plumes);
            puffs.draw();
        },
        strew(made, { view, base, canvas, scale, middle, reach, room, bounds, round, alpha, smooth, light, field, now, seen }) {
            const larger = strewn(reach), wide = FIELD * larger;
            this.tell(drop, { view, base, canvas, scale, alpha, smooth, light, field, now });
            gl.bindVertexArray(empty);
            gl.uniform1f(drop.round, round);
            gl.uniform3f(drop.strewn, ...middle, wide);
            gl.uniform4f(drop.bounds, ...(bounds ?? [-1e6, -1e6, 1e6, 1e6]));
            gl.uniform1i(drop.art, UNIT);
            made.particles.forEach(({ shape, ink, on, size, length, fall, sway, wind, count, splash, picture, ...one }, i) => {
                if (seen && !seen.particles[i]) return;
                const sheet = picture && art(picture);
                if (picture && !sheet) return;
                if (sheet) {
                    gl.activeTexture(gl.TEXTURE0 + UNIT);
                    gl.bindTexture(gl.TEXTURE_2D_ARRAY, sheet);
                    gl.texParameteri(gl.TEXTURE_2D_ARRAY, gl.TEXTURE_MAG_FILTER, smooth ? gl.LINEAR : gl.NEAREST);
                    gl.activeTexture(gl.TEXTURE0);
                    gl.uniform3f(drop.cut, picture.height / picture.width, picture.frames, picture.speed);
                }
                const height = Math.max(0.05, Math.min(one.height * larger, room, on < 0 ? Infinity : OVER)), life = fall === 0 ? 8 : height / (Math.abs(fall) * larger);
                gl.uniform1i(drop.shape, sheet ? SHAPES.picture : SHAPES[shape] ?? SHAPES.flake);
                gl.uniform1i(drop.on, on);
                gl.uniform1f(drop.seed, i + 1);
                gl.uniform3f(drop.size, size / 16 * larger, length / 16 * larger, sway * larger);
                gl.uniform4f(drop.goes, wind * larger, fall * larger, height, life);
                gl.uniform3f(drop.colour, ...ink);
                const many = Math.round(count * FIELD * FIELD / COUNTED);
                for (const ring of splash ? [1, 0] : [0]) {
                    gl.uniform1f(drop.ring, ring);
                    gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, many);
                }
            });
            gl.bindVertexArray(null);
        },
        free() {
            gone = true;
            drawing.free();
            for (const sheet of arts.values()) if (sheet) gl.deleteTexture(sheet);
            gl.deleteVertexArray(empty);
            puffs.free();
            for (const one of [drop, puff]) gl.deleteProgram(one.program);
        },
    };
}
