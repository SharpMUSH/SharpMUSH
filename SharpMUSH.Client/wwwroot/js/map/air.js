// The light a palette adds over the land: how bright a colour must be to shine, and the cloud shadows and mist that drift over it.
// Clouds and mist belong to the land, so a view adds AIR to the shader that draws it; glow and blur are stage.js's.

/** How often drifting air moves on, in milliseconds: by whole pixels of a tile, as sprites of the time did. */
export const AIR_MS = 172;

const PARTS = ['glow', 'clouds', 'mist', 'blur'];

/** Someone who asked their system for more contrast or less transparency gets the pictures without light over them. */
const plain = ['(prefers-contrast: more)', '(prefers-reduced-transparency: reduce)'];

/** Whether the reader's system asks for pictures without light over them. */
export const unlit = () => plain.some(query => globalThis.matchMedia?.(query).matches);

/** A palette as the reader's system asks for it: without light over it, and without the night an effect brings, or as it is. */
export const seen = palette => unlit() ? { ...palette.day ?? palette, light: null } : palette;

/**
 * A palette's light as the shaders take it: each part from 0 to 1, how bright a colour must be to shine, and the colour of
 * mist, which is as dark as the land it lies on.
 */
export function lightOf(palette) {
    const light = Object.fromEntries(PARTS.map(part => [part, Math.min(100, Math.max(0, palette.light?.[part] ?? 0)) / 100]));
    let sum = 0, count = 0;
    for (let at = 6; at + 6 <= palette.colours.length; at += 6) {
        const colour = parseInt(palette.colours.slice(at, at + 6), 16);
        sum += (0.299 * (colour >> 16) + 0.587 * (colour >> 8 & 255) + 0.114 * (colour & 255)) / 255;
        count++;
    }
    const mean = count === 0 ? 0.5 : sum / count, pale = Math.min(1, mean * 1.8);
    return { ...light, bright: Math.min(0.93, mean + 0.4), haze: [0.88 * pale, 0.94 * pale, pale] };
}

/** The light part of the way from one palette's to another's. */
export const lightBetween = (from, to, part) => Object.fromEntries(Object.entries(to).map(([name, value]) => [name,
    Array.isArray(value) ? value.map((one, i) => from[name][i] + (one - from[name][i]) * part) : from[name] + (value - from[name]) * part]));

/** Whether a light has anything that drifts. */
export const drifts = light => light.clouds > 0 || light.mist > 0;

/**
 * GLSL for a shader that draws the land: `aired(colour, place, soft)` is a colour with the clouds and mist over it, `place`
 * where it is on the map in sixteenths of a tile, and `soft` 1 for even shades instead of the steps of pixel art.
 */
export const AIR = `
uniform vec2 air; uniform vec3 haze; uniform float airTime;
const float AIR_STEP = ${(AIR_MS / 1000).toFixed(3)};
const int AIR_ORDER[16] = int[16](0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5);
float airHash(ivec2 p) {
    uint n = uint(p.x) * 1597334677u ^ uint(p.y) * 3812015801u;
    n = (n ^ n >> 15) * 2246822519u;
    return float((n ^ n >> 13) & 65535u) / 65535.;
}
float airNoise(vec2 p) {
    vec2 f = fract(p); ivec2 i = ivec2(floor(p));
    f = f * f * (3. - 2. * f);
    return mix(mix(airHash(i), airHash(i + ivec2(1, 0)), f.x), mix(airHash(i + ivec2(0, 1)), airHash(i + ivec2(1, 1)), f.x), f.y);
}
float airField(vec2 p) { return .5 * airNoise(p) + .3 * airNoise(p * 2.03 + 17.) + .2 * airNoise(p * 4.11 + 41.); }
float airSteps(float part, vec2 p, float steps, float soft) {
    ivec2 i = ivec2(p) & 3;
    float order = float(AIR_ORDER[i.y * 4 + i.x]) / 16.;
    return mix(min(floor(part * steps + order), steps) / steps, part, soft);
}
vec3 aired(vec3 colour, vec2 place, float soft) {
    vec2 p = mix(floor(place), place, soft);
    float time = mix(floor(airTime / AIR_STEP) * AIR_STEP, airTime, soft);
    if (air.x > 0.) {
        vec2 drift = vec2(7., 2.5) * time;
        drift = mix(floor(drift), drift, soft);
        colour *= 1. - .5 * air.x * airSteps(smoothstep(.5, .62, airField((p - drift) / vec2(150., 105.))), p, 2., soft);
    }
    if (air.y > 0.) {
        vec2 drift = vec2(-4., 1.) * time;
        drift = mix(floor(drift), drift, soft);
        float thick = smoothstep(.62 - .34 * air.y, .92, airField((p - drift) / vec2(170., 62.) + 90.));
        colour = mix(colour, haze, .85 * sqrt(air.y) * airSteps(thick, p, 5., soft));
    }
    return colour;
}`;

/** Sets what AIR reads on the program in use. `now` is in milliseconds; 0 keeps the air still. */
export function setAir(gl, at, light, now) {
    gl.uniform2f(at.air, light.clouds, light.mist);
    gl.uniform3fv(at.haze, light.haze);
    gl.uniform1f(at.airTime, now / 1000 % 36000);
}
