// The layers over a map's tile pictures, for every view that draws them with WebGL 2: places that give off light, darkness that
// they open, fog that lies on the ground, weather, and creatures in the air. A level has its own, and the game says which places
// each lies on (MapLayersDto).
//
// Light and fog are drawn small into two textures over the part of the map that has any, and the shader that draws the land
// looks them up there, so a hundred torches cost no more than one. Places are in sixteenths of a tile, as map-light.js has them.

import { compile } from './map-light.js';
import { lightning } from './map-weather.js';

/** The most fogs on a level, and the most weathers. */
const FOGS = 4, WEATHERS = 4;
/** Texels of light and fog to a tile, and the most either way. */
const FINE = 8, WIDEST = 1536;

/**
 * GLSL for a shader that draws the land, after AIR: `lampAt(place, soft)` is the light that falls on a place, its colour as
 * strong as it is and its strength, and `layered(colour, place, soft, lamp, height)` a colour with the fog, the darkness and
 * that light over it. `height` is how far over the ground it is.
 */
export const LAYERS = `
uniform sampler2D lamps, fogs, wets; uniform vec4 field, dark, fogMove, fogAll; uniform vec4 fogInk[${FOGS}]; uniform float fogPale;
uniform vec4 wetAll, veils[${WEATHERS}]; uniform float flash;
vec4 lampAt(vec2 place, float soft) {
    if (field.z <= 0.) return vec4(0.);
    vec2 p = mix(floor(place) + .5, place, soft);
    vec4 c = texture(lamps, (p - field.xy) * field.zw);
    return c.a <= 0. ? vec4(0.) : c * (airSteps(c.a, p, 7., soft) / c.a);
}
vec3 layered(vec3 colour, vec2 place, float soft, vec4 lamp, float height) {
    vec2 p = mix(floor(place) + .5, place, soft);
    // In the dark a light brings its own colour more than the land's.
    vec3 round = mix(vec3(1.), dark.rgb, dark.a);
    vec4 wet = field.z > 0. ? max(wetAll, texture(wets, (p - field.xy) * field.zw)) : wetAll;
    for (int i = 0; i < ${WEATHERS}; i++) round *= mix(vec3(1.), veils[i].rgb, veils[i].a * wet[i]);
    round = mix(round, vec3(1.1, 1.16, 1.28), flash);
    vec3 shine = mix(round, vec3(1.), .35 * lamp.a) + mix(.5, .9, dark.a) * lamp.rgb;
    colour *= shine;
    // The edge of a fog wanders, so it does not show the places it lies on.
    vec2 edge = p + (vec2(airNoise(p / 19.), airNoise(p / 19. + 50.)) - .5) * 26.;
    vec4 lies = field.z > 0. ? max(fogAll, texture(fogs, (edge - field.xy) * field.zw)) : fogAll;
    float time = mix(floor(airTime / AIR_STEP) * AIR_STEP, airTime, soft);
    for (int i = 0; i < ${FOGS}; i++) {
        if (fogInk[i].a <= 0. || lies[i] <= 0.) continue;
        vec2 drift = vec2(9., 2.) * fogMove[i] * time;
        drift = mix(floor(drift), drift, soft);
        float wisps = smoothstep(.2, .75, airField((p - drift) / vec2(110., 60.) + float(i) * 37.));
        float thick = fogInk[i].a * smoothstep(.45 - .45 * wisps, 1., lies[i]) * mix(.35, 1.15, wisps) * (1. - smoothstep(1., 20., height)) * (1. - .4 * lamp.a);
        // Fog is a little paler than the dark round it.
        vec3 ink = fogInk[i].rgb * mix(fogPale, 1., lamp.a) * mix(shine, vec3(1.), .22 * dark.a);
        colour = mix(colour, ink, airSteps(min(thick, .96), p, 7., soft));
    }
    return colour;
}`;

/** The names of LAYERS's uniforms. */
export const LAYER_UNIFORMS = ['lamps', 'fogs', 'field', 'dark', 'fogMove', 'fogAll', 'fogInk', 'fogPale', 'wets', 'wetAll', 'veils', 'flash'];

const ink = colour => { const c = parseInt(colour, 16); return [(c >> 16) / 255, (c >> 8 & 255) / 255, (c & 255) / 255]; };

/** How a light at a place wavers: apart from its neighbours, and the same each time. */
const phase = (x, y) => Math.abs(Math.sin(x * 12.9898 + y * 78.233) * 43758.5453) % 1 * 6.2832;

/**
 * A level's layers ready to draw: `to` says where the pictures' pixels fall, their corner 0, 0 at place (x, y) and each
 * `across` by `down`. `box` is the part of the map that light, fog or weather lies on, or null when each is everywhere or nowhere.
 */
export function laid(layers, { x = 0, y = 0, across, down }) {
    const lights = [], fogs = [], wets = [], box = { left: Infinity, top: Infinity, right: -Infinity, bottom: -Infinity };
    const take = (px, py, reach) => {
        box.left = Math.min(box.left, px - reach); box.right = Math.max(box.right, px + reach);
        box.top = Math.min(box.top, py - reach); box.bottom = Math.max(box.bottom, py + reach);
    };
    for (const { colour, reach, strength, flicker, points } of layers.lights) {
        for (let i = 0; i < points.length; i += 2) {
            const px = x + points[i] * across, py = y + points[i + 1] * down;
            take(px, py, reach * 16 + 2);
            lights.push(px, py, reach * 16, phase(points[i], points[i + 1]), ...ink(colour), strength / 100, flicker / 100);
        }
    }
    const [ax, ay, bx, by] = layers.step;
    for (const [list, made] of [[layers.fogs, fogs], [layers.weathers ?? [], wets]]) list.forEach(({ places }, which) => {
        for (let i = 0; i < (places?.length ?? 0); i += 3) {
            for (let on = 0; on < places[i + 2]; on++) {
                const px = x + ((places[i] + on) * ax + places[i + 1] * bx) * across, py = y + ((places[i] + on) * ay + places[i + 1] * by) * down;
                take(px, py, 30);
                made.push(px, py, which);
            }
        }
    });
    const each = value => Array.from({ length: FOGS }, (_, i) => layers.fogs[i] ? value(layers.fogs[i]) : 0);
    const weathers = (layers.weathers ?? []).slice(0, WEATHERS).map(weather => ({
        effect: weather, strength: weather.strength / 100, ink: ink(weather.colour), everywhere: weather.places ? 0 : 1, bright: weather.lightning * weather.strength / 10000,
        veil: weather.veil ? [...ink(weather.veil.colour), weather.veil.strength * weather.strength / 10000] : [0, 0, 0, 0],
    }));
    return {
        lights: new Float32Array(lights), fogs: new Float32Array(fogs), wets: new Float32Array(wets), weathers, box: box.left < box.right ? box : null,
        dark: layers.dark ? [...ink(layers.dark.colour), layers.dark.strength / 100] : [0, 0, 0, 0],
        inks: Array.from({ length: FOGS }, (_, i) => layers.fogs[i] ? [...ink(layers.fogs[i].colour), layers.fogs[i].strength / 100] : [0, 0, 0, 0]).flat(),
        moves: each(fog => fog.drift / 100), everywhere: each(fog => fog.places ? 0 : 1),
        wavers: layers.lights.some(light => light.flicker > 0),
    };
}

/** Whether a level's weather has lightning in it. */
export const flashes = made => made !== null && made.weathers.some(weather => weather.bright > 0);

/** Whether a level's light or fog moves. */
export const stirs = made => made !== null && (made.wavers || made.moves.some((move, i) => move > 0 && made.inks[i * 4 + 3] > 0));

const SPOT = `
in vec2 corner; uniform vec4 field;
vec4 spot(vec2 at, float reach) { return vec4((at + corner * reach - field.xy) * field.zw * 2. - 1., 0., 1.); }`;

const LAMP = `#version 300 es
${SPOT}
in vec4 at; in vec4 colour; in float flicker; uniform float time; out vec2 way; out vec4 shine;
void main() {
    float t = time + at.w * 9., wave = .5 * sin(t * 4.1 + at.w) + .3 * sin(t * 7.3) + .2 * sin(t * 11.9 + at.w * 2.);
    float now = 1. - flicker * (.16 + .16 * wave);
    way = corner; shine = vec4(colour.rgb, 1.) * colour.a * now;
    gl_Position = spot(at.xy, at.z * (1. - .08 * flicker * wave));
}`;

const LAMP_INK = `#version 300 es
precision highp float; in vec2 way; in vec4 shine; out vec4 shown;
void main() { float near = max(0., 1. - length(way)); shown = shine * min(1., near * near * (3. - 2. * near) * 1.15); }`;

const FOG = `#version 300 es
${SPOT}
in vec3 at; out vec2 way; flat out vec4 which;
void main() { way = corner; which = vec4(equal(vec4(at.z), vec4(0., 1., 2., 3.))); gl_Position = spot(at.xy, 27.); }`;

// Those of neighbouring places add up to an even cover, and the outermost thin out over a tile.
const FOG_INK = `#version 300 es
precision highp float; in vec2 way; flat in vec4 which; out vec4 shown;
void main() { float near = max(0., 1. - length(way)); shown = which * min(1., near * near * (3. - 2. * near) * .62); }`;

/**
 * Where a level's light and fog are looked up. `show(made)` takes what laid() gives; `waver(now)` draws the lights as they are
 * at a time in milliseconds, 0 for still; `set(at, pale, unit)` gives a shader with LAYERS what it reads, in texture units
 * `unit` and the next two, or nothing at all when `made` is null, and `wet(at, unit)` one that draws weather the light and where it falls. show() and waver() leave another framebuffer bound. Null when
 * the browser cannot.
 */
export function fields(gl) {
    const lamp = compile(gl, LAMP, LAMP_INK, ['field', 'time'], ['corner', 'at', 'colour', 'flicker']), fog = compile(gl, FOG, FOG_INK, ['field'], ['corner', 'at']);
    if (!lamp || !fog) return null;
    const square = gl.createBuffer();
    gl.bindBuffer(gl.ARRAY_BUFFER, square);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 1, -1, -1, 1, 1, 1]), gl.STATIC_DRAW);
    const many = (...parts) => {
        const array = gl.createVertexArray(), buffer = gl.createBuffer(), stride = parts.reduce((sum, part) => sum + part) * 4;
        gl.bindVertexArray(array);
        gl.bindBuffer(gl.ARRAY_BUFFER, square);
        gl.enableVertexAttribArray(0);
        gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
        gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
        parts.reduce((offset, size, i) => {
            gl.enableVertexAttribArray(i + 1);
            gl.vertexAttribPointer(i + 1, size, gl.FLOAT, false, stride, offset);
            gl.vertexAttribDivisor(i + 1, 1);
            return offset + size * 4;
        }, 0);
        gl.bindVertexArray(null);
        return { array, buffer, stride };
    };
    const lamps = many(4, 4, 1), places = many(3), blank = texture(1, 1);
    gl.texSubImage2D(gl.TEXTURE_2D, 0, 0, 0, 1, 1, gl.RGBA, gl.UNSIGNED_BYTE, new Uint8Array(4));
    const buffer = gl.createFramebuffer();
    let made = null, lit = null, fogged = null, wetted = null, flash = 0, size = [1, 1], field = [0, 0, 0, 0], drawn = null;

    function texture(width, height) {
        const one = gl.createTexture();
        gl.activeTexture(gl.TEXTURE0);
        gl.bindTexture(gl.TEXTURE_2D, one);
        gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, width, height);
        for (const filter of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, filter, gl.LINEAR);
        for (const wrap of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, wrap, gl.CLAMP_TO_EDGE);
        return one;
    }

    /** Draws spots into a texture, each keeping the most of what lies on a place or adding to it. */
    function draw(program, onto, { array, stride }, data, how, time) {
        gl.bindFramebuffer(gl.FRAMEBUFFER, buffer);
        gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, onto, 0);
        gl.viewport(0, 0, ...size);
        gl.colorMask(true, true, true, true);
        gl.clearColor(0, 0, 0, 0);
        gl.clear(gl.COLOR_BUFFER_BIT);
        gl.disable(gl.DEPTH_TEST);
        gl.enable(gl.BLEND);
        gl.blendEquation(how);
        gl.blendFunc(gl.ONE, gl.ONE);
        gl.useProgram(program.program);
        gl.uniform4fv(program.field, field);
        if (program.time) gl.uniform1f(program.time, time);
        gl.bindVertexArray(array);
        gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, data.length * 4 / stride);
        gl.bindVertexArray(null);
        gl.blendEquation(gl.FUNC_ADD);
        gl.disable(gl.BLEND);
    }

    function drop() {
        for (const one of [lit, fogged, wetted]) if (one) gl.deleteTexture(one);
        lit = fogged = wetted = null;
    }

    return {
        show(next) {
            if (next === made) return;
            drop();
            [made, field, drawn] = [next, [0, 0, 0, 0], null];
            const box = made?.box;
            if (!box) return;
            const width = box.right - box.left, height = box.bottom - box.top, fine = Math.min(FINE / 16, WIDEST / width, WIDEST / height);
            size = [Math.max(1, Math.ceil(width * fine)), Math.max(1, Math.ceil(height * fine))];
            field = [box.left, box.top, 1 / width, 1 / height];
            if (made.lights.length > 0) {
                lit = texture(...size);
                gl.bindBuffer(gl.ARRAY_BUFFER, lamps.buffer);
                gl.bufferData(gl.ARRAY_BUFFER, made.lights, gl.STATIC_DRAW);
            }
            [fogged, wetted] = [made.fogs, made.wets].map(lying => {
                if (lying.length === 0) return null;
                const onto = texture(...size);
                gl.bindBuffer(gl.ARRAY_BUFFER, places.buffer);
                gl.bufferData(gl.ARRAY_BUFFER, lying, gl.STATIC_DRAW);
                draw(fog, onto, places, lying, gl.FUNC_ADD);
                return onto;
            });
        },
        waver(now) {
            flash = now > 0 && made ? Math.max(0, ...made.weathers.map(weather => weather.bright)) * lightning(now).bright : 0;
            if (!lit || drawn === (made.wavers ? now : 0)) return;
            drawn = made.wavers ? now : 0;
            draw(lamp, lit, lamps, made.lights, gl.MAX, drawn / 1000 % 36000);
        },
        set(at, pale, unit = 2) {
            [[at.lamps, lit], [at.fogs, fogged], [at.wets, wetted]].forEach(([name, one], i) => {
                gl.uniform1i(name, unit + i);
                gl.activeTexture(gl.TEXTURE0 + unit + i);
                gl.bindTexture(gl.TEXTURE_2D, one ?? blank);
            });
            gl.activeTexture(gl.TEXTURE0);
            gl.uniform4fv(at.field, field);
            gl.uniform4fv(at.dark, made?.dark ?? [0, 0, 0, 0]);
            gl.uniform4fv(at.fogInk, made?.inks ?? new Array(FOGS * 4).fill(0));
            gl.uniform4fv(at.fogMove, made?.moves ?? [0, 0, 0, 0]);
            gl.uniform4fv(at.fogAll, made?.everywhere ?? [0, 0, 0, 0]);
            gl.uniform1f(at.fogPale, pale);
            const veiled = Array.from({ length: WEATHERS }, (_, i) => made?.weathers[i]);
            gl.uniform4fv(at.wetAll, veiled.map(weather => weather?.everywhere ?? 0));
            gl.uniform4fv(at.veils, veiled.flatMap(weather => weather?.veil ?? [0, 0, 0, 0]));
            gl.uniform1f(at.flash, flash);
        },
        wet(at, unit = 2) {
            [[at.lamps, lit], [at.wets, wetted]].forEach(([name, one], i) => {
                gl.uniform1i(name, unit + i);
                gl.activeTexture(gl.TEXTURE0 + unit + i);
                gl.bindTexture(gl.TEXTURE_2D, one ?? blank);
            });
            gl.activeTexture(gl.TEXTURE0);
            gl.uniform4fv(at.field, field);
        },
        free() {
            drop();
            for (const one of [lamps, places]) {
                gl.deleteVertexArray(one.array);
                gl.deleteBuffer(one.buffer);
            }
            gl.deleteTexture(blank);
            gl.deleteBuffer(square);
            gl.deleteFramebuffer(buffer);
            for (const one of [lamp, fog]) gl.deleteProgram(one.program);
        },
    };
}

/** How long a wing takes from one frame to the next, and how long a bird flaps and then glides, in milliseconds. */
const FLAP_MS = 130, FLAPS_MS = 2100, GLIDE_MS = 1700;
/** How far past the view a creature comes from and leaves to, in tiles. */
const MARGIN = 3;
/** How long after a view opens the first may come, in milliseconds. */
const FIRST_MS = 3500;

/**
 * What is in the air over a level. `step(now, view)` moves it on to a time in milliseconds and gives what is there, each with
 * the point of the ground it is over and its height, in tiles, which `cut` of the sheet it is, whether it heads west, and how much of it
 * shows; `view` is the part of the map in view, in tiles, `upright` where height is not drawn as a way north. Creatures come from outside that view, cross it and are gone; snow and
 * leaves come down anywhere in it.
 */
export class Flock {
    constructor(sky, random = Math.random) {
        this.random = random;
        this.kinds = sky.map(flight => ({ flight, flying: [], next: null }));
        this.last = null;
    }

    /** What is over a level: the flock that was there with its pictures at another size, when it is the same kinds; else another. */
    static over(sky, before) {
        if (before?.kinds.length !== sky.length || before.kinds.some(({ flight }, i) => flight.motion !== sky[i].motion || flight.count !== sky[i].count)) return new Flock(sky);
        before.kinds.forEach((kind, i) => { kind.flight = sky[i]; });
        return before;
    }

    /** When the next one comes, for a view that has nothing to draw until then. */
    get next() { return Math.min(...this.kinds.map(kind => kind.next ?? 0)); }

    between(low, high) { return low + (high - low) * this.random(); }

    step(now, view) {
        // A tab that was left goes on from where it was.
        const passed = this.last === null ? 0 : Math.min(200, Math.max(0, now - this.last)) / 1000, seen = [];
        this.last = now;
        for (const kind of this.kinds) {
            const { flight } = kind, falls = flight.motion === 'fall';
            const wide = view.right - view.left, high = view.bottom - view.top, pace = Math.max(1, wide / 40);
            for (const one of kind.flying) {
                one.age += passed;
                one.x += one.vx * passed * (falls ? 1 : pace);
                one.y += one.vy * passed * (falls ? 1 : pace);
            }
            const inside = one => falls ? one.age < one.life
                : one.x > view.left - MARGIN - 1 && one.x < view.right + MARGIN + 1 && one.y > view.top - MARGIN - 1 && one.y < view.bottom + flight.height + MARGIN + 1;
            kind.flying = kind.flying.filter(inside);
            const crossing = falls ? flight.height / flight.speed : (wide + 2 * MARGIN) / (flight.speed * pace), gap = () => 1000 * crossing / flight.count * this.between(0.6, 1.8);
            if (kind.next === null) {
                kind.next = falls ? now : now + this.between(0, Math.min(FIRST_MS, gap()));
                // Snow is falling already when the map opens.
                if (falls) for (let i = 0; i < flight.count * 0.7; i++) kind.flying.push(this.fall(flight, view, this.random()));
            }
            if (now >= kind.next && kind.flying.length < flight.count) {
                kind.flying.push(falls ? this.fall(flight, view, 0) : this.cross(flight, view, high));
                kind.next = now + gap();
            }
            for (const one of kind.flying) seen.push(this.shown(flight, one, now));
        }
        return seen;
    }

    cross({ speed, height, variants }, view, high) {
        const west = this.random() < 0.5, way = this.between(-0.4, 0.4), fast = speed * this.between(0.85, 1.15);
        return {
            x: west ? view.right + MARGIN : view.left - MARGIN, y: view.top + (view.upright ? 0 : height) + high * this.between(0.05, 0.95),
            vx: Math.cos(way) * fast * (west ? -1 : 1), vy: Math.sin(way) * fast, age: 0, phase: this.random() * 6.2832, variant: Math.floor(this.random() * variants),
        };
    }

    fall({ speed, height, variants }, view, part) {
        const life = height / speed;
        return {
            x: this.between(view.left, view.right), y: this.between(view.top, view.bottom + (view.upright ? 0 : height)), vx: speed * 0.3, vy: 0,
            age: part * life, life, phase: this.random() * 6.2832, variant: Math.floor(this.random() * variants),
        };
    }

    shown({ cut, motion, height }, { x, y, vx, age, life, phase, variant }, now) {
        const turn = now + phase * 1000;
        const beat = motion === 'fly' ? (turn % (FLAPS_MS + GLIDE_MS) < FLAPS_MS ? Math.floor(turn / FLAP_MS) : 0) : Math.floor(turn / (motion === 'flutter' ? FLAP_MS * 0.7 : FLAP_MS * 3));
        const left = cut.left + variant * cut.width, top = cut.top + beat % cut.frames * cut.height;
        const at = { cut: [left, top, cut.width, cut.height], west: vx < 0, shows: 1, shadow: true };
        switch (motion) {
            case 'fall': {
                const part = age / life;
                return { ...at, x: x + 0.35 * Math.sin(age * 1.7 + phase), y, height: height * (1 - part), west: false, shadow: false, shows: Math.min(1, part * 6, (1 - part) * 6) };
            }
            case 'flutter':
                return {
                    ...at, x: x + 0.7 * Math.sin(age * 2.3 + phase), y: y + 0.6 * Math.sin(age * 3.1 + phase * 2),
                    height: height * (1 + 0.25 * Math.sin(age * 4.3 + phase)),
                };
            default:
                return { ...at, x, y, height: height * (1 + 0.06 * Math.sin(age * 1.3 + phase)) };
        }
    }
}
