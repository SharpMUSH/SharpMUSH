// The effects over a map's tile pictures, for every view that draws them with WebGL 2. The game says what each effect draws and
// which places it lies on (MapEffectsDto). An effect is made of parts, and each kind of part is drawn one way: `glow` lights the
// places it is on, `haze` lies on the ground as fog does, `tint` gives the land a colour, `particles`, `plume` and `flock` are in the
// air (particles.js, flock.js), `flash` is lightning, `backdrop` is behind the whole drawing, and `script` is a plugin's (scripts.js).
//
// Light, and how much of each effect lies on a place, are drawn small into two textures over the part of the map that has any,
// and the shader that draws the land looks them up there, so a hundred torches cost no more than one. Places are in
// sixteenths of a tile, as air.js has them.

import { ink, program, release, squares, texture } from './gl.js';
import { lightning } from './lightning.js';

/**
 * @typedef {{ sheet: string, cut: { left: number, top: number, width: number, height: number, frames: number }, variants: number, motion: string, speed: number, height: number }} Sprite
 * @typedef {{ address: string, width: number, height: number, frames: number, speed: number }} Picture
 * @typedef {{ draw: string, settings: Record<string, any>, sprite?: Sprite | null, picture?: Picture | null, script?: string | null }} Part
 * @typedef {{ parts: Part[], places?: number[] | null, points?: number[] | null }} Effect
 * @typedef {{ step: number[], effects: Effect[] }} Effects
 */

/** The most effects of a level that lie on some of its places, light aside, and the most hazes and tints among all of them. */
const COVERS = 8, HAZES = 4, TINTS = 8;
/** How many puffs a column of smoke is made of. */
const PUFFS = 9;
/** Texels of light and cover to a tile, and the most either way. */
const FINE = 8, WIDEST = 1536;
/** The most tiles high that weather over a few places starts, so it is seen to be over them. */
export const OVER = 3;
/** The colour of the land under lightning. */
const FLASH = 'vec3(1.1, 1.16, 1.28)';

/**
 * GLSL for any shader that asks what lies on a place: `lampOn(place)` is the light there, its colour as strong as it is and its
 * strength; `coversOn(place)` how much of each effect lies there, for `lies` to give one of; and `tinted` what the land's colour
 * is multiplied by.
 */
export const LYING = `
uniform highp sampler2D lamps; uniform highp sampler2DArray covers; uniform highp vec4 field; uniform highp vec3 tint; uniform highp float flash;
uniform highp vec4 tints[${TINTS}]; uniform highp int tintOn[${TINTS}], tintMany, coverMany;
struct Covers { highp vec4 first, second; };
vec4 lampOn(highp vec2 place) { return field.z > 0. ? textureLod(lamps, (place - field.xy) * field.zw, 0.) : vec4(0.); }
Covers coversOn(highp vec2 place) {
    highp vec3 at = vec3((place - field.xy) * field.zw, 0.);
    return Covers(coverMany > 0 ? textureLod(covers, at, 0.) : vec4(0.), coverMany > 4 ? textureLod(covers, at + vec3(0., 0., 1.), 0.) : vec4(0.));
}
float lies(Covers c, int on) { return on < 0 ? 1. : on < 4 ? c.first[on] : c.second[on - 4]; }
vec3 tinted(Covers c) {
    vec3 all = tint;
    for (int i = 0; i < tintMany; i++) all *= mix(vec3(1.), tints[i].rgb, tints[i].a * lies(c, tintOn[i]));
    return all;
}`;

/**
 * GLSL for a shader that draws the land, after AIR: `lampAt(place, soft)` is lampOn in the steps of pixel art unless `soft`, and
 * `layered(colour, place, soft, lamp, height)` a colour with every effect over it. `height` is how far over the ground it is.
 */
export const EFFECTS = `${LYING}
uniform vec4 hazes[${HAZES}]; uniform float hazeMove[${HAZES}], hazePale; uniform int hazeOn[${HAZES}], hazeMany;
vec4 lampAt(vec2 place, float soft) {
    vec2 p = mix(floor(place) + .5, place, soft);
    vec4 c = lampOn(p);
    return c.a <= 0. ? vec4(0.) : c * (airSteps(c.a, p, 7., soft) / c.a);
}
vec3 layered(vec3 colour, vec2 place, float soft, vec4 lamp, float height) {
    vec2 p = mix(floor(place) + .5, place, soft);
    // In the dark a light brings its own colour more than the land's.
    vec3 round = tinted(coversOn(p));
    float deep = clamp(1.1 * (1. - dot(round, vec3(.299, .587, .114))), 0., 1.);
    round = mix(round, ${FLASH}, flash);
    vec3 shine = mix(round, vec3(1.), .35 * lamp.a) + mix(.5, .9, deep) * lamp.rgb;
    colour *= shine;
    if (hazeMany == 0) return colour;
    // The edge of a haze wanders, so it does not show the places it lies on.
    Covers wandering = coversOn(p + (vec2(airNoise(p / 19.), airNoise(p / 19. + 50.)) - .5) * 26.);
    float time = mix(floor(airTime / AIR_STEP) * AIR_STEP, airTime, soft);
    for (int i = 0; i < hazeMany; i++) {
        float here = lies(wandering, hazeOn[i]);
        if (here <= 0.) continue;
        vec2 drift = vec2(9., 2.) * hazeMove[i] * time;
        drift = mix(floor(drift), drift, soft);
        float wisps = smoothstep(.2, .75, airField((p - drift) / vec2(110., 60.) + float(i) * 37.));
        float thick = hazes[i].a * smoothstep(.45 - .45 * wisps, 1., here) * mix(.35, 1.15, wisps) * (1. - smoothstep(1., 20., height)) * (1. - .4 * lamp.a);
        // Haze is a little paler than the dark round it.
        vec3 pale = hazes[i].rgb * mix(hazePale, 1., lamp.a) * mix(shine, vec3(1.), .22 * deep);
        colour = mix(colour, pale, airSteps(min(thick, .96), p, 14., soft));
    }
    return colour;
}`;

/** How a light at a place wavers: apart from its neighbours, and the same each time. */
const phase = (x, y) => Math.abs(Math.sin(x * 12.9898 + y * 78.233) * 43758.5453) % 1 * 6.2832;

/**
 * The middles of the places or points an effect lies on, in the pictures' pixels; null for everywhere.
 * @param {Effect} effect
 */
function spots({ places, points }, step) {
    const [ax, ay, bx, by] = step;
    if (points) return Array.from({ length: points.length / 2 }, (_, i) => [points[i * 2], points[i * 2 + 1]]);
    if (!places) return null;
    const found = [];
    for (let i = 0; i < places.length; i += 3) {
        for (let x = places[i]; x < places[i] + places[i + 2]; x++) found.push([x * ax + places[i + 1] * bx, x * ay + places[i + 1] * by]);
    }
    return found;
}

/**
 * A level's effects ready to draw: `to` says where the pictures' pixels fall, their corner 0, 0 at place (x, y) and each
 * `across` by `down`. `box` is the part of the map that any light or effect lies on, or null when each is everywhere or nowhere.
 * `on` is which cover a haze, a tint or particles lie on, -1 for everywhere.
 * @param {Effects} effects
 */
export function laid({ step, effects }, { x = 0, y = 0, across, down }) {
    const box = { left: Infinity, top: Infinity, right: -Infinity, bottom: -Infinity }, lights = [], covers = [], plumes = [];
    const made = { tint: [1, 1, 1], tints: [], hazes: [], particles: [], scripts: [], flocks: [], flash: 0, wind: 0, wavers: false, backdrop: false };
    let coverMany = 0;
    const take = (px, py, reach) => {
        box.left = Math.min(box.left, px - reach); box.right = Math.max(box.right, px + reach);
        box.top = Math.min(box.top, py - reach); box.bottom = Math.max(box.bottom, py + reach);
    };
    for (const effect of effects) {
        const lying = spots(effect, step);
        let cover = null;
        /** Which cover this effect lies on: its own, made for the first part that asks. */
        const on = () => {
            if (cover !== null || !lying) return cover ?? -1;
            for (const [px, py] of lying) {
                const at = [x + px * across, y + py * down];
                take(at[0], at[1], 30);
                covers.push(...at, coverMany);
            }
            return cover = coverMany++;
        };
        for (const { draw, settings, sprite, picture, script } of effect.parts) {
            const strength = settings.strength / 100;
            switch (draw) {
                case 'glow':
                    for (const [px, py] of lying ?? []) {
                        const at = [x + px * across, y + py * down], reach = settings.reach * 16;
                        take(at[0], at[1], reach + 2);
                        lights.push(...at, reach, phase(px, py), ...ink(settings.colour), strength, settings.flicker / 100);
                    }
                    made.wavers ||= settings.flicker > 0;
                    break;
                case 'tint':
                    if (lying) made.tints.push({ ink: [...ink(settings.colour), strength], on: on() });
                    // What lies everywhere is worked out here, once.
                    else made.tint = made.tint.map((part, i) => part * (1 + (ink(settings.colour)[i] - 1) * strength));
                    break;
                case 'haze':
                    made.hazes.push({ ink: [...ink(settings.colour), strength], move: settings.drift / 100, on: on() });
                    break;
                case 'particles': {
                    // The wind that is everywhere takes smoke along.
                    if (!lying && Math.abs(settings.wind) > Math.abs(made.wind * 100)) made.wind = settings.wind / 100;
                    // Less rain is fewer drops, and a weaker shaft of light is a dimmer one.
                    const beams = settings.shape === 'shaft' && !picture;
                    made.particles.push({
                        ...settings, picture, wind: settings.carry * settings.wind / 100, count: settings.count * (beams ? 1 : strength),
                        ink: ink(settings.colour).map(part => beams ? part * strength : part), on: on(),
                    });
                    break;
                }
                case 'plume':
                    for (const [px, py] of lying ?? []) {
                        const at = [(x + px * across) / 16, (y + py * down) / 16], start = phase(px, py) / 6.2832;
                        for (let puff = 0; puff < PUFFS; puff++) {
                            plumes.push(...at, settings.from, settings.rise, ...ink(settings.colour), strength, settings.size, settings.wind / 100, start, puff / PUFFS);
                        }
                    }
                    break;
                case 'script':
                    if (script) made.scripts.push({ address: script, settings, places: lying && new Float32Array(lying.flatMap(([px, py]) => [(x + px * across) / 16, (y + py * down) / 16])) });
                    break;
                case 'flock':
                    if (sprite) made.flocks.push({ ...sprite, count: Math.max(1, Math.round(settings.count * strength)) });
                    break;
                case 'backdrop':
                    // The page's to show, behind the drawing.
                    made.backdrop = true;
                    break;
                case 'flash':
                    made.flash = Math.max(made.flash, strength);
                    break;
            }
        }
    }
    const flat = (list, most, value, size) => new Float32Array(Array.from({ length: most }, (_, i) => list[i] ? value(list[i]) : new Array(size).fill(0)).flat());
    const whole = (list, most) => new Int32Array(Array.from({ length: most }, (_, i) => list[i]?.on ?? -1));
    return {
        ...made, lights: new Float32Array(lights), covers: new Float32Array(covers), plumes: new Float32Array(plumes), coverMany, box: box.left < box.right ? box : null,
        uniforms: {
            tints: flat(made.tints, TINTS, one => one.ink, 4), tintOn: whole(made.tints, TINTS), hazes: flat(made.hazes, HAZES, one => one.ink, 4),
            hazeMove: flat(made.hazes, HAZES, one => [one.move], 1), hazeOn: whole(made.hazes, HAZES),
        },
    };
}

/** Whether a level's effects have anything that particles.js draws. */
export const falls = made => made !== null && made.particles.length + made.plumes.length + made.scripts.length > 0;

/** Whether a level's effects have lightning in them. */
export const flashes = made => made !== null && made.flash > 0;

/** Whether a level's light or haze moves. */
export const stirs = made => made !== null && (made.wavers || made.hazes.some(haze => haze.move > 0));

/** How far from the middle of a place what lies on it reaches, and how far the edge of a haze wanders from there, in sixteenths of a tile. */
const LIES = 27, WANDERS = 13;
/** How many times its own length and size a drop can reach from where it is: a ring grows the most. */
const LONG = 1.3, LARGE = 6.5;
/** How far smoke leans over for how far it rises. */
const LEANS = 1.5;

/** How far the drops of one kind reach around where they are and over the ground, in sixteenths of a tile. */
const dropped = ({ size, length, height, picture }, larger) => ({
    around: larger * (LONG * length + LARGE * size * Math.max(1, picture ? picture.height / picture.width : 1)), up: 16 * height * larger,
});
/** The same of a column of smoke, by the first number of its first puff. */
const smoked = (plumes, i) => {
    const [from, rise] = plumes.subarray(i + 2, i + 4), wide = plumes[i + 8];
    return { around: 16 * (LEANS * rise + 2 * wide), up: 16 * (from + rise + wide) };
};

/** How far at most what is in the air reaches past the places it is over (`around`) and over the ground (`up`), in sixteenths of a tile. `larger` is strewn() of the view. */
export function reaches(made, larger = 1) {
    const most = { around: 0, up: 0 };
    const add = ({ around, up }) => {
        most.around = Math.max(most.around, around);
        most.up = Math.max(most.up, up);
    };
    for (const one of made?.particles ?? []) add(dropped(one, larger));
    for (let i = 0; i < (made?.plumes.length ?? 0); i += 12 * PUFFS) add(smoked(made.plumes, i));
    return most;
}

/**
 * What of a level's effects is in view, for a view to leave out the rest and to stand still when none of it moves. `made` is what
 * laid() gives, or null. `shows(x, y, around, up)` says whether anything is in view that is less than `around` from a place and
 * up to `up` over its ground, in sixteenths of a tile. `larger` is strewn() of the view. What is everywhere counts as in view, and so do
 * plugins' scripts, as only they know how far they draw. Gives whether light or haze moves (`stirs`), whether there is anything
 * for particles.js to draw (`falls`), and of that which `particles` and whether any `plumes`.
 */
export function sighted(made, shows, larger = 1) {
    if (!made) return { stirs: false, falls: false, particles: [], plumes: false };
    const { lights, covers, plumes, box } = made;
    // On a large map a texel of light and cover is wider than a pixel of a tile, and blurs that much further.
    const blur = 2 + (box ? 2 * Math.max(box.right - box.left, box.bottom - box.top) / WIDEST : 0);
    const some = (list, each, found) => {
        for (let i = 0; i < list.length; i += each) if (found(i)) return true;
        return false;
    };
    const lying = (on, around, up) => on < 0 || some(covers, 3, i => covers[i + 2] === on && shows(covers[i], covers[i + 1], LIES + blur + around, up));
    const particles = made.particles.map(one => {
        const { around, up } = dropped(one, larger);
        return lying(one.on, around, Math.min(up, 16 * OVER));
    });
    // The puffs of one column stand one after another, all with the same foot.
    const smokes = some(plumes, 12 * PUFFS, i => {
        const { around, up } = smoked(plumes, i);
        return shows(16 * plumes[i], 16 * plumes[i + 1], around, up);
    });
    return {
        particles, plumes: smokes, falls: smokes || particles.includes(true) || made.scripts.length > 0,
        stirs: made.hazes.some(({ on, move }) => move > 0 && lying(on, WANDERS, 0))
            || made.wavers && some(lights, 9, i => lights[i + 8] > 0 && shows(lights[i], lights[i + 1], 1.1 * lights[i + 2] + blur, 0)),
    };
}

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

const COVER = `#version 300 es
${SPOT}
in vec3 at; uniform float first; out vec2 way; flat out vec4 which;
void main() { way = corner; which = vec4(equal(vec4(at.z - first), vec4(0., 1., 2., 3.))); gl_Position = spot(at.xy, ${LIES}.); }`;

// Those of neighbouring places add up to an even cover, and the outermost thin out over a tile.
const COVER_INK = `#version 300 es
precision highp float; in vec2 way; flat in vec4 which; out vec4 shown;
void main() { float near = max(0., 1. - length(way)); shown = which * min(1., near * near * (3. - 2. * near) * .62); }`;

/** Gives a shader with EFFECTS or LYING a level that has none, on texture units `unit` and the next. */
export function bare(gl, at, unit = 2) {
    // What a shader is not told is 0, but no two kinds of texture may share a unit.
    gl.uniform1i(at.lamps, unit);
    gl.uniform1i(at.covers, unit + 1);
    gl.uniform4f(at.field, 0, 0, 0, 0);
    gl.uniform3f(at.tint, 1, 1, 1);
    gl.uniform1f(at.flash, 0);
    for (const many of [at.tintMany, at.coverMany, at.hazeMany]) if (many) gl.uniform1i(many, 0);
}

/**
 * Where a level's effects are looked up. `show(made)` takes what laid() gives, or null for none; `waver(now)` draws the lights
 * as they are at a time in milliseconds, 0 for still; `set(at, pale, unit)` gives a shader with EFFECTS or LYING what it reads,
 * in texture units `unit` and the next. show() and waver() leave another framebuffer bound. Null when the browser cannot.
 */
export function fields(gl) {
    const lamp = program(gl, LAMP, LAMP_INK, ['corner', 'at', 'colour', 'flicker']), cover = program(gl, COVER, COVER_INK, ['corner', 'at']);
    if (!lamp || !cover) return null;
    const lamps = squares(gl, 4, 4, 1), places = squares(gl, 3), buffer = gl.createFramebuffer();
    let made = null, lit = null, covered = null, flash = 0, size = [1, 1], field = [0, 0, 0, 0], drawn = null;

    /** Draws spots into the texture that is attached, each keeping the most of what lies on a place or adding to it. */
    function draw(many, how) {
        gl.viewport(0, 0, ...size);
        gl.colorMask(true, true, true, true);
        gl.clearColor(0, 0, 0, 0);
        gl.clear(gl.COLOR_BUFFER_BIT);
        gl.disable(gl.DEPTH_TEST);
        gl.enable(gl.BLEND);
        gl.blendEquation(how);
        gl.blendFunc(gl.ONE, gl.ONE);
        many.draw();
        gl.blendEquation(gl.FUNC_ADD);
        gl.disable(gl.BLEND);
    }

    function start({ program: one, field: at }) {
        gl.bindFramebuffer(gl.FRAMEBUFFER, buffer);
        gl.useProgram(one);
        gl.uniform4fv(at, field);
    }

    function drop() {
        for (const one of [lit, covered]) release(gl, one && { texture: one });
        lit = covered = null;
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
            lit = texture(gl);
            gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, ...size);
            lamps.fill(made.lights);
            if (made.coverMany === 0) return;
            covered = texture(gl, { kind: gl.TEXTURE_2D_ARRAY });
            const sheets = Math.ceil(Math.min(made.coverMany, COVERS) / 4);
            gl.texStorage3D(gl.TEXTURE_2D_ARRAY, 1, gl.RGBA8, ...size, sheets);
            places.fill(made.covers);
            start(cover);
            for (let sheet = 0; sheet < sheets; sheet++) {
                gl.framebufferTextureLayer(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, covered, 0, sheet);
                gl.uniform1f(cover.first, sheet * 4);
                draw(places, gl.FUNC_ADD);
            }
        },
        waver(now) {
            flash = now > 0 && made ? made.flash * lightning(now).bright : 0;
            if (!lit || drawn === (made.wavers ? now : 0)) return;
            drawn = made.wavers ? now : 0;
            start(lamp);
            gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, lit, 0);
            gl.uniform1f(lamp.time, drawn / 1000 % 36000);
            draw(lamps, gl.MAX);
        },
        set(at, pale, unit = 2) {
            bare(gl, at, unit);
            if (!made) return;
            gl.activeTexture(gl.TEXTURE0 + unit);
            gl.bindTexture(gl.TEXTURE_2D, lit);
            gl.activeTexture(gl.TEXTURE0 + unit + 1);
            gl.bindTexture(gl.TEXTURE_2D_ARRAY, covered);
            gl.activeTexture(gl.TEXTURE0);
            const { uniforms } = made;
            gl.uniform4fv(at.field, field);
            gl.uniform3fv(at.tint, made.tint);
            gl.uniform1f(at.flash, flash);
            gl.uniform1i(at.coverMany, made.coverMany);
            gl.uniform1i(at.tintMany, made.tints.length);
            gl.uniform4fv(at.tints, uniforms.tints);
            gl.uniform1iv(at.tintOn, uniforms.tintOn);
            if (!at.hazeMany) return;
            gl.uniform1i(at.hazeMany, made.hazes.length);
            gl.uniform4fv(at.hazes, uniforms.hazes);
            gl.uniform1fv(at.hazeMove, uniforms.hazeMove);
            gl.uniform1iv(at.hazeOn, uniforms.hazeOn);
            gl.uniform1f(at.hazePale, pale);
        },
        free() {
            drop();
            for (const one of [lamps, places]) one.free();
            gl.deleteFramebuffer(buffer);
            for (const one of [lamp, cover]) gl.deleteProgram(one.program);
        },
    };
}
