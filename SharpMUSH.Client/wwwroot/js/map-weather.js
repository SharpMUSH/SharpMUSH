// Rain, snow and whatever else is made of many small things in the air over a level, for every view that draws a map with
// WebGL 2. An effect is numbers alone (MapWeatherDto), so one shader draws them all. Nothing is kept from one frame to the
// next: where a drop is follows from its number and the time, over ground that it stays with as the view moves.

import { compile } from './map-light.js';

/** The tiles across and down that drops are strewn over before they repeat, at their own size, and the least the view leaves of them. */
const FIELD = 64, ROOM = 46;
/** The tiles an effect's count is for. */
const COUNTED = 48 * 32;
/** The least that drops shrink to as the view comes nearer. */
const NEAREST = 0.5;
/** The most tiles high that weather over a few places starts, so it is seen to be over them. */
const OVER = 3;
const SHAPES = { streak: 0, grain: 1, flake: 2, spark: 3 };
/** Lightning: once in this long, and how it comes and goes, in milliseconds. It never flickers. */
const BOLT_MS = 17000, RISE_MS = 130, FALL_MS = 850;

/** How bright lightning is at a time, 0 to 1, and when that next changes, both for every view alike. */
export function lightning(now) {
    const turn = Math.floor(now / BOLT_MS), start = turn * BOLT_MS + 2000 + Math.abs(Math.sin(turn * 78.233) * 43758.5453) % 1 * (BOLT_MS - 6000), since = now - start;
    if (since < 0) return { bright: 0, next: start };
    if (since < RISE_MS) return { bright: since / RISE_MS, next: now + 40 };
    if (since < RISE_MS + FALL_MS) return { bright: (1 - (since - RISE_MS) / FALL_MS) ** 2, next: now + 40 };
    return { bright: 0, next: (turn + 1) * BOLT_MS };
}

/** How much larger than their own size drops are over a view this many tiles across or down, so they are as many and as large on the screen however far it is. */
export const strewn = tiles => Math.max(NEAREST, 2 ** Math.ceil(Math.log2(Math.max(tiles, 1) / ROOM)));

// `size` is a drop's width and length in tiles and how far it sways; `goes` its wind, its fall, how high it starts and how long it
// takes to come down. `strewn` is the middle of the view, how far drops are strewn and how much larger they are.
const DROP = `#version 300 es
precision highp float; precision highp int;
uniform mat4 view; uniform float base, time, seed, ring, scale, round, lies, pale, flash; uniform int shape;
uniform vec2 canvas; uniform vec3 size, strewn, colour; uniform vec4 goes, bounds, field, dark, veil, which;
uniform sampler2D lamps, wets;
out vec2 way; flat out vec4 ink; flat out float wide;
vec4 chance(uint one, uint turn) {
    uvec4 v = uvec4(one, turn, uint(seed), 77u) * 1664525u + 1013904223u;
    v += v.yzwx * v.wxyz; v ^= v >> 16u; v += v.yzwx * v.wxyz;
    return vec4(v >> 8u) / 16777216.;
}
void hide() { gl_Position = vec4(2., 2., 2., 1.); }
void main() {
    vec2 corner = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1.;
    way = corner; ink = vec4(0.); wide = 1.;
    uint one = uint(gl_InstanceID);
    vec4 own = chance(one, 0u);
    float turns = time / goes.w + own.x, turn = floor(turns), gone = turns - turn, age = gone * goes.w;
    // A ring lies where the drop before this one came down.
    vec4 spot = chance(one, uint(turn) + (ring > .5 ? 0u : 1u));
    float high = goes.y > 0. ? goes.z * (1. - gone) : goes.y < 0. ? goes.z * gone : goes.z * (.25 + .75 * own.y);
    vec2 on = spot.xy * strewn.z + vec2(goes.x * (goes.y > 0. ? age - goes.w : age), 0.);
    on += size.z * vec2(sin(age * 1.7 + own.z * 6.28), .6 * sin(age * 1.1 + own.w * 6.28));
    if (ring > .5) { on = spot.xy * strewn.z; high = 0.; }
    on += strewn.z * floor((strewn.xy - on) / strewn.z + .5);
    if (on.x < bounds.x || on.y < bounds.y || on.x > bounds.z || on.y > bounds.w) { hide(); return; }
    vec2 under = (on * 16. - field.xy) * field.zw;
    float here = field.z > 0. ? max(lies, dot(textureLod(wets, under, 0.), which)) : lies;
    float shows = smoothstep(.1 + .7 * spot.z, .2 + .7 * spot.z, here);
    vec3 foot = vec3(on.x, base + high, on.y);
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
        if (shape == 0) {
            vec3 speed = vec3(goes.x, -goes.y, 0.);
            vec4 tail = view * vec4(foot - normalize(speed) * size.y * (.7 + .6 * own.w), 1.);
            vec2 along = (at.xy / at.w - tail.xy / tail.w) * canvas;
            along = length(along) < .001 ? vec2(0., 1.) : normalize(along);
            vec4 end = corner.y > 0. ? at : tail;
            gl_Position = end + vec4(vec2(-along.y, along.x) * corner.x * thin / canvas * end.w, 0., 0.);
        } else {
            float reach = shape == 3 ? 2.6 : 1.;
            if (goes.y == 0.) ink.a *= pow(.5 + .5 * sin(time * (.9 + .8 * own.z) + own.w * 6.28), 2.);
            gl_Position = at + vec4(corner * thin * reach / canvas * at.w, 0., 0.);
        }
    }
    // Lamps light only what is near the ground.
    vec4 lamp = field.z > 0. ? textureLod(lamps, under, 0.) * (1. - smoothstep(1., 5., high)) : vec4(0.);
    vec3 dim = mix(vec3(1.), dark.rgb, dark.a) * mix(vec3(1.), veil.rgb, .5 * veil.a) * pale;
    dim = mix(dim, vec3(1.), .45);
    ink.rgb = colour * (shape == 3 ? vec3(1.) : mix(mix(dim, vec3(1.), .6 * lamp.a) + .5 * lamp.rgb, vec3(1.1), .7 * flash));
}`;

const DROP_INK = `#version 300 es
precision highp float; precision highp int; uniform int shape; uniform float ring, soft, alpha;
in vec2 way; flat in vec4 ink; flat in float wide; out vec4 shown;
void main() {
    float part, r = length(way);
    if (ring > .5) part = smoothstep(.55, .8, r) * (1. - smoothstep(.85, 1., r));
    else if (shape == 0) part = .85 * (way.y * .5 + .5) * (soft > .5 ? 1. - way.x * way.x : 1.);
    // Over pixel art a flake is a few pixels, with its corners off once it has any to spare.
    else if (shape == 3) { float near = max(0., 1. - r); part = min(1., near * near * .6 + smoothstep(.45, .25, r)); }
    else if (soft < .5) part = wide > 5. && abs(way.x) > .34 && abs(way.y) > .34 ? 0. : 1.;
    else part = shape == 1 ? smoothstep(1., .75, r) : 1. - smoothstep(.2, 1., r);
    part *= ink.a * alpha;
    if (part < .004) discard;
    // A light covers what is behind it less than it adds to it.
    shown = vec4(ink.rgb * part, shape == 3 ? part * .9 : part);
}`;

/**
 * What draws a level's weather: `draw(made, at)` with what laid() gives, and where: `view` the matrix from tiles east, up and south to
 * the canvas, `base` how high the ground is, `canvas` its size in pixels, `scale` the pixels of a tile one away, `middle` of the view and
 * its `reach` across or down in tiles, `room` how high the air is, `bounds` of the land, `round` how round a ring on the ground looks,
 * `alpha`, `smooth`, `light` the palette's, `field` the level's from fields(), `now` in milliseconds. It leaves blending as it was given, for
 * a view to choose what lies under. Null when the browser cannot.
 */
export function weathers(gl) {
    const drop = compile(gl, DROP, DROP_INK, ['view', 'base', 'time', 'seed', 'ring', 'scale', 'round', 'lies', 'pale', 'flash', 'shape', 'canvas', 'size', 'strewn', 'colour',
        'goes', 'bounds', 'field', 'dark', 'veil', 'which', 'lamps', 'wets', 'soft', 'alpha']);
    if (!drop) return null;
    const empty = gl.createVertexArray();
    return {
        draw(made, { view, base = 0, canvas, scale, middle, reach, room = Infinity, bounds = null, round, alpha = 1, smooth, light, field, now }) {
            const larger = strewn(reach), wide = FIELD * larger;
            gl.useProgram(drop.program);
            gl.bindVertexArray(empty);
            gl.uniformMatrix4fv(drop.view, false, view);
            gl.uniform1f(drop.base, base);
            gl.uniform1f(drop.time, now / 1000 % 3600);
            gl.uniform2f(drop.canvas, ...canvas);
            gl.uniform1f(drop.scale, scale);
            gl.uniform1f(drop.round, round);
            gl.uniform1f(drop.alpha, alpha);
            gl.uniform1f(drop.soft, smooth ? 1 : 0);
            gl.uniform1f(drop.pale, light.haze[2]);
            gl.uniform4f(drop.dark, ...made.dark);
            gl.uniform4f(drop.bounds, ...(bounds ?? [-1e6, -1e6, 1e6, 1e6]));
            field.wet(drop);
            made.weathers.forEach((weather, i) => {
                const { ink, veil, everywhere, bright } = weather, { shape, size, length, fall, sway, wind, count, splash } = weather.effect;
                const height = Math.min(weather.effect.height * larger, room, everywhere ? Infinity : OVER), life = fall === 0 ? 8 : height / (Math.abs(fall) * larger);
                gl.uniform1i(drop.shape, SHAPES[shape] ?? SHAPES.flake);
                gl.uniform1f(drop.seed, i + 1);
                gl.uniform3f(drop.size, size / 16 * larger, length / 16 * larger, sway * larger);
                gl.uniform4f(drop.goes, wind * larger, fall * larger, height, life);
                gl.uniform3f(drop.strewn, ...middle, wide);
                gl.uniform3f(drop.colour, ...ink);
                gl.uniform4f(drop.veil, ...veil);
                gl.uniform1f(drop.lies, everywhere);
                gl.uniform1f(drop.flash, bright > 0 ? bright * lightning(now).bright : 0);
                gl.uniform4f(drop.which, ...[0, 1, 2, 3].map(at => at === i ? 1 : 0));
                const many = Math.round(count * weather.strength * FIELD * FIELD / COUNTED);
                for (const ring of splash ? [1, 0] : [0]) {
                    gl.uniform1f(drop.ring, ring);
                    gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, many);
                }
            });
            gl.bindVertexArray(null);
        },
        free() {
            gl.deleteVertexArray(empty);
            gl.deleteProgram(drop.program);
        },
    };
}
