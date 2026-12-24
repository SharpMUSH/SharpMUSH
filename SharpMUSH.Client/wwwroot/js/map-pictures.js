// The World map's pictures (MapPictures.razor): a canvas behind the map's drawing, over the part of it in view.
//
// A picture holds palette numbers, not colours: red is a pixel's number, green how much lamp light reaches it, 0 to 4, and
// its frames stand two to a row. The colours are looked up as it is drawn, so water moves and evening falls without another
// picture. Each pixel of a tile keeps a sharp edge at any zoom. The palette's light (map-light.js) and the level's own light,
// fog, darkness and creatures (map-layers.js) go over them. Without WebGL the first frame is coloured once and stands still,
// with nothing over it.
//
// A smooth set's pictures hold colours, with the lamp light in what is missing from their alpha, and a palette holds what
// evenly spread colours become: each colour is graded by those around it. Their frames melt into each other.

import { NUMBERS, STEPS, DRAWN, dyer } from './map-dye.js';
import { Flock, LAYER_UNIFORMS, LAYERS, fields, flashes, laid, stirs } from './map-layers.js';
import { lightning, weathers } from './map-weather.js';
import { AIR, AIR_MS, AIR_UNIFORMS, compile, drifts, lightBetween, lightOf, setAir, stage, unlit } from './map-light.js';

const GRADES = STEPS ** 3;
const FRAME_MS = 345;
// A smooth set's frames each melt into the next over this long, in steps this far apart.
const MELT_MS = 700, SMOOTH_MS = 70;
const FADE_MS = 900;
// How far past the view the canvas reaches, in CSS pixels: a short scroll shows what is already drawn.
const MARGIN = 200;
// The most pictures kept once out of view, for scrolling back.
const KEPT = 24;
const TRIES = 3;
// How often what is in the air moves on, over pixel art and over a smooth set.
const FLY_MS = 60, GLIDE_MS = 33;
// How often the land is drawn again while lightning lights it.
const FLASH_MS = 40;
// How much of the ground a shadow takes away.
const SHADE = 0.3;
// How far a bright spot shines, in pixels of a tile, and at the most in those of the canvas.
const SHINE = 14, SHINE_MOST = 90;

/** The part of a figure a canvas covers: what the frame shows of it and a margin, in the figure's pixels. */
export function cover(frame, figure, margin = MARGIN) {
    const offset = Math.max(0, (frame.clientWidth - figure.offsetWidth) / 2);
    const left = Math.max(0, frame.scrollLeft - offset), top = Math.max(0, frame.scrollTop);
    const right = Math.min(figure.offsetWidth, left + frame.clientWidth), bottom = Math.min(figure.offsetHeight, top + frame.clientHeight);
    const x = Math.max(0, Math.floor(left - margin)), y = Math.max(0, Math.floor(top - margin));
    return {
        view: { left, top, right, bottom },
        box: { left: x, top: y, right: Math.min(figure.offsetWidth, Math.ceil(right + margin)), bottom: Math.min(figure.offsetHeight, Math.ceil(bottom + margin)) },
    };
}

/** Where a picture falls in the figure, in its pixels. */
export function placed(state, picture) {
    const width = state.side * state.scaleX * state.zoom, height = state.side * state.scaleY * state.zoom;
    return {
        left: (state.originX - state.left) * state.zoom + picture.x * width,
        top: (state.originY - state.top) * state.zoom + picture.y * height,
        width, height,
    };
}

export const overlaps = (place, box) =>
    place.left < box.right && place.top < box.bottom && place.left + place.width > box.left && place.top + place.height > box.top;

/**
 * A palette's two rows, dark then lit, as red, green, blue and 255 for each number; 0 is see-through. A smooth set's rows
 * start at its first colour.
 */
export function paletteRows(palette, smooth = false) {
    const count = smooth ? GRADES : NUMBERS, skipped = smooth ? 1 : 0;
    const rows = new Uint8Array(count * 2 * 4);
    [palette.colours, palette.lit ?? palette.colours].forEach((colours, row) => {
        for (let i = 1; i * 6 < colours.length && i - skipped < count; i++) {
            const colour = parseInt(colours.slice(i * 6, i * 6 + 6), 16), at = (row * count + i - skipped) * 4;
            rows[at] = colour >> 16; rows[at + 1] = colour >> 8 & 255; rows[at + 2] = colour & 255; rows[at + 3] = 255;
        }
    });
    return rows;
}

/** The rows part of the way from one palette to another. */
export const between = (from, to, part) => from.map((value, i) => Math.round(value + (to[i] - value) * part));

/** A smooth picture's colour in one of a palette's rows, blended from the evenly spread colours around it. */
export function graded(red, green, blue, rows, row) {
    const at = [red, green, blue].map(part => part * (STEPS - 1) / 255), first = at.map(part => Math.min(STEPS - 2, Math.floor(part)));
    const sum = [0, 0, 0];
    for (let corner = 0; corner < 8; corner++) {
        let weight = 1, number = 0;
        for (let c = 0; c < 3; c++) {
            const next = corner >> c & 1, part = at[c] - first[c];
            weight *= next ? part : 1 - part;
            number = number * STEPS + first[c] + next;
        }
        for (let c = 0; c < 3; c++) sum[c] += weight * rows[(row * GRADES + number) * 4 + c];
    }
    return sum;
}

/** The first frame of a sheet's pixels in a palette's colours, for a browser that draws it without WebGL. */
export function coloured(pixels, width, side, rows, smooth = false) {
    const out = new Uint8ClampedArray(side * side * 4);
    for (let y = 0; y < side; y++) {
        for (let x = 0; x < side; x++) {
            const from = (y * width + x) * 4, to = (y * side + x) * 4;
            if (smooth) {
                if (pixels[from + 3] < DRAWN) continue;
                const given = [pixels[from], pixels[from + 1], pixels[from + 2]], light = (255 - pixels[from + 3]) / 100;
                const dark = graded(...given, rows, 0), lit = light > 0 ? graded(...given, rows, 1) : dark;
                for (let c = 0; c < 3; c++) out[to + c] = dark[c] * (1 - light) + lit[c] * light;
                out[to + 3] = 255;
                continue;
            }
            const number = pixels[from], light = Math.min(4, pixels[from + 1]) / 4;
            if (number === 0) continue;
            for (let c = 0; c < 3; c++) out[to + c] = rows[number * 4 + c] * (1 - light) + rows[(NUMBERS + number) * 4 + c] * light;
            out[to + 3] = 255;
        }
    }
    return out;
}

const VERTEX = `#version 300 es
in vec2 corner; uniform vec4 box; uniform float side; out vec2 at;
void main() { at = corner * side; gl_Position = vec4(box.xy + corner * box.zw, 0., 1.); }`;

const FRAGMENT = `#version 300 es
precision highp float; precision highp int;
uniform sampler2D sheet, colours; uniform ivec2 frame; uniform float side, fade, unit; uniform vec2 texels, corner0;
in vec2 at; out vec4 shown;
${AIR}${LAYERS}
float lamplight = 0.;
vec4 tile(ivec2 p) {
    vec2 s = texelFetch(sheet, clamp(p, ivec2(0), ivec2(int(side) - 1)) + frame, 0).rg * 255. + .5;
    int n = int(s.r);
    if (n == 0) return vec4(0.);
    float light = max(lamplight, min(floor(s.g), 4.) / 4.);
    vec3 before = mix(texelFetch(colours, ivec2(n, 0), 0).rgb, texelFetch(colours, ivec2(n, 1), 0).rgb, light);
    vec3 after = mix(texelFetch(colours, ivec2(n, 2), 0).rgb, texelFetch(colours, ivec2(n, 3), 0).rgb, light);
    return vec4(mix(before, after, fade), 1.);
}
// A tile's pixel is one flat colour, blended with the next over the one screen pixel they share.
vec4 pixel(vec2 p) {
    p -= .5;
    vec2 first = floor(p), part = clamp((p - first - .5) / min(texels, vec2(1.)) + .5, 0., 1.);
    ivec2 i = ivec2(first);
    return mix(mix(tile(i), tile(i + ivec2(1, 0)), part.x), mix(tile(i + ivec2(0, 1)), tile(i + ivec2(1, 1)), part.x), part.y);
}
vec4 land() {
    if (texels.x <= 1. && texels.y <= 1.) return pixel(at);
    vec2 q = texels / 4.;
    return (pixel(at - q) + pixel(at + q) + pixel(at + vec2(q.x, -q.y)) + pixel(at + vec2(-q.x, q.y))) / 4.;
}
void main() {
    vec2 place = (corner0 + at) * unit;
    float soft = step(1.01, texels.x);
    vec4 lamp = lampAt(place, soft);
    lamplight = lamp.a;
    shown = land();
    if (shown.a > 0.) shown.rgb = layered(aired(shown.rgb / shown.a, place, soft), place, soft, lamp, 0.) * shown.a;
}`;

// A smooth set's: `next` is the frame that follows and `melt` how far towards it the water has come. A palette's rows are four
// blocks of the colours, one behind another: before and after a change, each dark then lit.
const SMOOTH = `#version 300 es
precision highp float; precision highp sampler3D;
uniform sampler2D sheet; uniform sampler3D colours; uniform vec4 frame; uniform float side, fade, melt; uniform vec2 texels, corner0; uniform float unit;
in vec2 at; out vec4 shown;
${AIR}${LAYERS}
vec3 graded(vec3 c, float row) {
    vec3 p = c.bgr * ${STEPS - 1}. + .5;
    return texture(colours, vec3(p.xy, p.z + row * ${STEPS}.) / vec3(${STEPS}., ${STEPS}., ${STEPS * 4}.)).rgb;
}
// What was taken so far: colour and how much of it is drawn, and lamp light.
vec4 sum = vec4(0.); float lamp = 0.;
void take(vec2 p, vec2 corner, float weight) {
    vec4 c = textureLod(sheet, (p + corner) / vec2(textureSize(sheet, 0)), 0.);
    if (c.a > .998) { sum += vec4(c.rgb, 1.) * weight; return; }
    // Lit, or beside nothing. An alpha between two pixels cannot tell which, so each of the four is asked.
    ivec2 first = ivec2(floor(p - .5)), last = ivec2(int(side) - 1);
    vec2 part = fract(p - .5);
    for (int k = 0; k < 4; k++) {
        ivec2 step = ivec2(k & 1, k >> 1);
        c = texelFetch(sheet, clamp(first + step, ivec2(0), last) + ivec2(corner), 0);
        if (c.a < ${DRAWN}. / 255.) continue;
        float share = weight * (step.x == 1 ? part.x : 1. - part.x) * (step.y == 1 ? part.y : 1. - part.y);
        sum += vec4(c.rgb, 1.) * share;
        lamp += clamp((1. - c.a) * 2.55, 0., 1.) * share;
    }
}
void see(vec2 p, float weight) {
    p = clamp(p, vec2(.5), vec2(side - .5));
    take(p, frame.xy, weight * (1. - melt));
    if (melt > 0.) take(p, frame.zw, weight * melt);
}
void main() {
    if (texels.x > 1.2) {
        vec2 q = texels / 4.;
        see(at - q, .25); see(at + q, .25); see(at + vec2(q.x, -q.y), .25); see(at + vec2(-q.x, q.y), .25);
    } else see(at, 1.);
    if (sum.a < .5) discard;
    vec3 c = sum.rgb / sum.a;
    vec2 place = (corner0 + at) * unit;
    vec4 placed = lampAt(place, 1.);
    float light = max(lamp / sum.a, placed.a);
    vec3 before = mix(graded(c, 0.), graded(c, 1.), light), after = mix(graded(c, 2.), graded(c, 3.), light);
    shown = vec4(layered(aired(mix(before, after, fade), place, 1.), place, 1., placed, 0.), 1.);
}`;

// Something in the air, or its shadow: a picture on a sheet that has its colours already, over the land and nowhere else.
const FLYER = `#version 300 es
in vec2 corner; uniform vec4 box, cut; out vec2 at;
void main() { at = cut.xy + corner * cut.zw; gl_Position = vec4(box.xy + corner * box.zw, 0., 1.); }`;

const FLYER_INK = `#version 300 es
precision highp float; precision highp int;
uniform sampler2D colours; uniform vec4 cut; uniform vec2 whole, over; uniform float height, shows, shade, soft; in vec2 at; out vec4 shown;
${AIR}${LAYERS}
void main() {
    vec2 step1 = fwidth(at), low = min(cut.xy, cut.xy + cut.zw), first = floor(at - .5) + .5, p = at;
    if (soft < .5 && max(step1.x, step1.y) < 1.) p = first + clamp((at - first - .5) / max(step1, vec2(.0001)) + .5, 0., 1.);
    vec4 c = texture(colours, clamp(p, low + .5, low + abs(cut.zw) - .5) / whole) * shows;
    if (c.a < .004) discard;
    if (shade > 0.) shown = vec4(0., 0., 0., c.a * shade);
    else shown = vec4(layered(c.rgb / c.a, over, 1., lampAt(over, 1.), height) * c.a, c.a);
}`;

/** Draws with WebGL; null where the browser has none. */
function shaded(canvas) {
    const gl = canvas.getContext('webgl2', { alpha: true, antialias: false, depth: false, premultipliedAlpha: true });
    if (!gl) return null;
    // The stage that lets the picture glow is made the first time a palette asks for it, and what the layers and the creatures
    // need the first time a level has them; null where the browser cannot.
    let lit, field, kept = null, flyers, falling, rows = null;
    const styles = {};

    function texture(unit, filter = gl.NEAREST, kind = gl.TEXTURE_2D) {
        const made = gl.createTexture();
        gl.activeTexture(gl.TEXTURE0 + unit);
        gl.bindTexture(kind, made);
        for (const name of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(kind, name, filter);
        for (const wrap of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T, gl.TEXTURE_WRAP_R]) gl.texParameteri(kind, wrap, gl.CLAMP_TO_EDGE);
        return made;
    }

    /** The program that draws a style, and the texture its palette is in; null when the browser cannot. */
    function style(smooth) {
        const name = smooth ? 'smooth' : 'pixel';
        if (styles[name]) return styles[name];
        const made = compile(gl, VERTEX, smooth ? SMOOTH : FRAGMENT, ['box', 'side', 'frame', 'fade', 'melt', 'texels', 'corner0', 'unit', 'sheet', 'colours', ...AIR_UNIFORMS, ...LAYER_UNIFORMS], ['corner']);
        if (!made) return null;
        gl.useProgram(made.program);
        gl.uniform1i(made.sheet, 0);
        gl.uniform1i(made.colours, 1);
        made.kind = smooth ? gl.TEXTURE_3D : gl.TEXTURE_2D;
        made.palette = texture(1, smooth ? gl.LINEAR : gl.NEAREST, made.kind);
        return styles[name] = made;
    }

    function start() {
        for (const name of Object.keys(styles)) delete styles[name];
        lit = field = flyers = falling = undefined;
        kept = null;
        if (!style(false)) return false;
        gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
        gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([0, 0, 1, 0, 0, 1, 1, 1]), gl.STATIC_DRAW);
        gl.enableVertexAttribArray(0);
        gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
        gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, gl.NONE);
        gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
        return true;
    }

    if (!start()) return null;

    /** Somewhere to keep the land while creatures cross it. */
    function keep(width, height) {
        if (kept?.width === width && kept.height === height) return kept;
        if (kept) {
            gl.deleteTexture(kept.texture);
            gl.deleteFramebuffer(kept.buffer);
        }
        const buffer = gl.createFramebuffer();
        kept = { texture: texture(0), buffer, width, height };
        gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, width, height);
        gl.bindFramebuffer(gl.FRAMEBUFFER, buffer);
        gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, kept.texture, 0);
        return kept;
    }

    /** Gives a shader the level's layers, or none. */
    function over(uniforms, light) {
        if (field) return field.set(uniforms, light.haze[2]);
        // Nothing to look up: what a shader reads is 0 until it is set, but no two kinds of texture may share a unit.
        gl.uniform1i(uniforms.lamps, 2);
        gl.uniform1i(uniforms.fogs, 3);
        gl.uniform1i(uniforms.wets, 4);
    }

    function flying(smooth) {
        if (flyers === undefined) {
            const made = compile(gl, FLYER, FLYER_INK, ['box', 'cut', 'whole', 'over', 'height', 'shows', 'shade', 'soft', 'colours', ...AIR_UNIFORMS, ...LAYER_UNIFORMS], ['corner']);
            flyers = made && { ...made, dyers: {}, sheet: null, cloth: null };
        }
        if (flyers && flyers.dyers[smooth] === undefined) {
            flyers.dyers[smooth] = dyer(gl, smooth);
            if (rows?.smooth === smooth) flyers.dyers[smooth]?.palette(rows.before, rows.after);
        }
        return flyers?.dyers[smooth] ? flyers : null;
    }

    return {
        moves: true,
        restart: start,
        make(bitmap, { side, smooth }) {
            const made = { texture: texture(0, smooth ? gl.LINEAR : gl.NEAREST), frames: bitmap.width / side * (bitmap.height / side) };
            const [inner, format] = smooth ? [gl.RGBA8, gl.RGBA] : [gl.RG8, gl.RG];
            gl.texImage2D(gl.TEXTURE_2D, 0, inner, format, gl.UNSIGNED_BYTE, bitmap);
            return made;
        },
        free: made => gl.deleteTexture(made.texture),
        /** What is in the air is cut from this sheet; null for none. */
        sheet(bitmap, { smooth }) {
            const made = (bitmap || flyers) && flying(smooth);
            if (!made) return;
            const dye = made.dyers[smooth];
            for (const one of [made.sheet, made.cloth]) if (one) dye.free(one);
            made.sheet = bitmap && dye.sheet(bitmap);
            made.cloth = bitmap && dye.cloth(bitmap.width, bitmap.height, 3);
            made.stamp = null;
        },
        colour(before, after, smooth) {
            rows = { before, after, smooth };
            if (flyers) {
                flyers.stamp = null;
                flyers.dyers[smooth]?.palette(before, after);
            }
            const { kind, palette } = style(smooth) ?? {};
            if (!palette) return;
            const both = new Uint8Array(before.length * 2);
            both.set(before);
            both.set(after, before.length);
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(kind, palette);
            if (smooth) gl.texImage3D(kind, 0, gl.RGBA, STEPS, STEPS, STEPS * 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, both);
            else gl.texImage2D(kind, 0, gl.RGBA, NUMBERS, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, both);
        },
        /**
         * Draws the land. `step` is the frame to show, and how far it has gone towards the next; `layers` what laid() gives for the
         * level, or null. With `under` it is kept for fly() to put on the canvas.
         */
        draw(items, { side, smooth }, step, fade, light, now, layers, under) {
            const { width, height } = canvas, glows = light.glow > 0 && items.length > 0 && (lit ??= stage(gl) ?? null);
            const uniforms = style(smooth), onto = under ? keep(width, height) : null;
            if (layers) field ??= fields(gl);
            field?.show(layers);
            field?.waver(now);
            if (glows) glows.begin(width, height);
            else gl.bindFramebuffer(gl.FRAMEBUFFER, onto?.buffer ?? null);
            gl.viewport(0, 0, width, height);
            gl.clearColor(0, 0, 0, 0);
            gl.clear(gl.COLOR_BUFFER_BIT);
            if (!uniforms) return;
            gl.useProgram(uniforms.program);
            gl.uniform1f(uniforms.side, side);
            gl.uniform1f(uniforms.fade, fade);
            setAir(gl, uniforms, light, now);
            over(uniforms, light);
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(uniforms.kind, uniforms.palette);
            gl.activeTexture(gl.TEXTURE0);
            for (const { made, x, y, size, left, top, right, bottom } of items) {
                const corner = frame => [frame % 2 * side, (frame >> 1) * side], first = Math.floor(step) % made.frames;
                if (smooth) {
                    gl.uniform4f(uniforms.frame, ...corner(first), ...corner((first + 1) % made.frames));
                    gl.uniform1f(uniforms.melt, step % 1);
                } else gl.uniform2i(uniforms.frame, ...corner(first));
                gl.uniform2f(uniforms.corner0, x * side, y * side);
                gl.uniform1f(uniforms.unit, 16 / size);
                gl.bindTexture(gl.TEXTURE_2D, made.texture);
                gl.uniform2f(uniforms.texels, side / (right - left), side / (bottom - top));
                gl.uniform4f(uniforms.box, left / width * 2 - 1, 1 - top / height * 2, (right - left) / width * 2, -(bottom - top) / height * 2);
                gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
            }
            // The flat map is seen from straight above, so none of it is out of focus.
            const { size, left, right } = items[0] ?? {};
            if (glows) glows.end({ ...light, blur: 0 }, Math.min(SHINE_MOST, SHINE * (right - left) / side * size / 16), 0.5, onto);
        },
        /** Puts the land on the canvas, and over it what is in the air: `creatures` as Flock gives them, each with its `box` on the canvas and its shadow's; `weather` what
         * laid() gives with where weathers() is to draw it, or null. */
        fly(creatures, { size, smooth }, fade, light, now, weather) {
            const { width, height } = canvas, made = creatures.length > 0 ? flying(smooth) : null;
            if (!kept) return;
            if (made?.sheet && made.stamp !== fade) {
                made.dyers[smooth].dye(made.cloth, made.sheet, { fade });
                gl.bindVertexArray(null);
                made.stamp = fade;
            }
            // Chromium takes a canvas that was only copied to for one that was not drawn.
            gl.bindFramebuffer(gl.FRAMEBUFFER, null);
            gl.clearColor(0, 0, 0, 0);
            gl.clear(gl.COLOR_BUFFER_BIT);
            gl.bindFramebuffer(gl.READ_FRAMEBUFFER, kept.buffer);
            gl.blitFramebuffer(0, 0, width, height, 0, 0, width, height, gl.COLOR_BUFFER_BIT, gl.NEAREST);
            gl.bindFramebuffer(gl.FRAMEBUFFER, null);
            gl.viewport(0, 0, width, height);
            if (made?.sheet) cross(made, creatures, smooth, light, now);
            if (!weather || !field) return;
            falling ??= weathers(gl);
            gl.enable(gl.BLEND);
            gl.blendFunc(gl.DST_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
            falling?.draw(weather.made, { ...weather.at, canvas: [width, height], round: 0.5, smooth, light, field, now });
            gl.disable(gl.BLEND);
        },
        end() { gl.getExtension('WEBGL_lose_context')?.loseContext(); },
    };

    /** Draws the creatures over the land that is on the canvas. */
    function cross(made, creatures, smooth, light, now) {
        const { width, height } = canvas;
        gl.useProgram(made.program);
        setAir(gl, made, light, now);
        over(made, light);
        gl.uniform1i(made.colours, 0);
        gl.uniform2f(made.whole, made.sheet.width, made.sheet.height);
        gl.uniform1f(made.soft, smooth ? 1 : 0);
        gl.activeTexture(gl.TEXTURE0);
        gl.bindTexture(gl.TEXTURE_2D, made.cloth.texture);
        gl.enable(gl.BLEND);
        // Where there is no land there is nothing to fly over.
        gl.blendFunc(gl.DST_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
        const put = ({ left, top, right, bottom }, shade) => {
            gl.uniform1f(made.shade, shade);
            gl.uniform4f(made.box, left / width * 2 - 1, 1 - top / height * 2, (right - left) / width * 2, -(bottom - top) / height * 2);
            gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
        };
        for (const pass of ['under', 'box']) {
            for (const one of creatures) {
                const [left, top, across, down] = one.cut;
                if (!one[pass]) continue;
                gl.uniform4f(made.cut, one.west ? left + across : left, top, one.west ? -across : across, down);
                gl.uniform2f(made.over, one.x * 16, one.y * 16);
                gl.uniform1f(made.height, one.height * 16);
                gl.uniform1f(made.shows, one.shows);
                put(one[pass], pass === 'under' ? SHADE : 0);
            }
        }
        gl.disable(gl.BLEND);
    }
}

/** Draws the first frame with a plain canvas. */
function painted(canvas, side) {
    const context = canvas.getContext('2d');
    if (!context) return null;
    const drawn = new Set();
    let rows = null;

    function colour(made) {
        made.canvas.getContext('2d').putImageData(new ImageData(coloured(made.pixels, made.width, side, rows, made.smooth), side, side), 0, 0);
    }

    return {
        moves: false,
        make(bitmap, { smooth }) {
            const sheet = document.createElement('canvas');
            [sheet.width, sheet.height] = [bitmap.width, side];
            const reader = sheet.getContext('2d', { willReadFrequently: true });
            reader.drawImage(bitmap, 0, 0);
            const made = { smooth, width: bitmap.width, pixels: reader.getImageData(0, 0, bitmap.width, side).data, canvas: document.createElement('canvas') };
            made.canvas.width = made.canvas.height = side;
            colour(made);
            drawn.add(made);
            return made;
        },
        free: made => drawn.delete(made),
        sheet() {},
        fly() {},
        colour(_, after, smooth) {
            rows = after;
            for (const made of drawn) if (made.smooth === smooth) colour(made);
        },
        draw(items) {
            context.clearRect(0, 0, canvas.width, canvas.height);
            for (const { made, left, top, right, bottom } of items) {
                context.imageSmoothingEnabled = right - left < side;
                context.drawImage(made.canvas, left, top, right - left, bottom - top);
            }
        },
        end() {},
    };
}

/**
 * Draws a map's pictures on a canvas in its figure. `update` takes what to draw: the pictures ({ x, y, address }) with
 * their side and frames, the size of a tile in them and whether they are smooth, the palette to show, and where they go: the drawing unit (originX, originY) their corner 0, 0 is
 * at, the units a pixel of them takes (scaleX, scaleY), the units at the figure's corner (left, top), and the zoom; and
 * `layers`, the level's (MapLayersDto) or null.
 * The figure has data-pictured while the pictures in view are drawn. `Gone` is called on .NET when the game no longer has a
 * picture it listed: the list it then gives has another address for it.
 */
export function mount(canvas, dotNet) {
    const frame = canvas.closest('.map-frame'), figure = canvas.closest('.map-figure');
    const pictures = new Map();
    const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
    let state = null, painter = null, before = null, after = null, faded = 0, box = null, zoom = 0, asked = 0, timer = 0, told = null, over = false, lost = false;
    let lightBefore = null, lightAfter = null, last = null;
    // What lies over the land, what flies over it and the sheet that is cut from; whether the land is to be drawn again, and else when.
    let laidOver = null, flock = null, sheet = null, dirty = true, due = Infinity, shownLight = null, shownPart = 1;

    const still = () => motion.matches || document.documentElement.dataset.reduceMotion === 'on';
    const fade = now => still() ? 1 : Math.min(1, (now - faded) / FADE_MS);
    const ask = () => { if (!asked && !over) asked = requestAnimationFrame(draw); };
    const soon = () => { dirty = true; ask(); };

    function load(address) {
        const picture = { made: null, bitmap: null, tries: 0, failed: false, used: 0 };
        pictures.set(address, picture);
        fetchInto(address, picture);
        return picture;
    }

    async function fetchInto(address, picture) {
        picture.tries++;
        picture.failed = false;
        try {
            const answer = await fetch(address);
            if (!answer.ok) throw new Error(String(answer.status));
            const bitmap = await createImageBitmap(await answer.blob(), { colorSpaceConversion: 'none', premultiplyAlpha: 'none' });
            if (over || pictures.get(address) !== picture) return bitmap.close();
            picture.bitmap = bitmap;
        } catch {
            picture.failed = true;
            // A list asks for its lost pictures once, however many there are.
            if (!over && picture.tries < TRIES && told !== state) {
                told = state;
                dotNet.invokeMethodAsync('Gone').catch(() => {});
            }
        }
        soon();
    }

    /** Puts the canvas over the view when the view has left it, or the map was zoomed or resized. */
    function cast() {
        const now = cover(frame, figure);
        const { view } = now;
        const holds = box && zoom === state.zoom && view.left >= box.left && view.top >= box.top && view.right <= box.right && view.bottom <= box.bottom
            && box.right <= figure.offsetWidth && box.bottom <= figure.offsetHeight;
        if (holds) return false;
        [box, zoom] = [now.box, state.zoom];
        const density = Math.min(2, window.devicePixelRatio || 1), width = Math.max(1, box.right - box.left), height = Math.max(1, box.bottom - box.top);
        canvas.style.left = box.left + 'px';
        canvas.style.top = box.top + 'px';
        canvas.style.width = width + 'px';
        canvas.style.height = height + 'px';
        [canvas.width, canvas.height] = [Math.round(width * density), Math.round(height * density)];
        return true;
    }

    /** Takes the sheet of what is in the air; until it is here, nothing is. */
    async function fetchSheet(address) {
        const mine = sheet = { address, ready: false };
        painter.sheet(null, state);
        if (!address) return;
        try {
            const answer = await fetch(address);
            if (!answer.ok) return;
            const bitmap = await createImageBitmap(await answer.blob(), { colorSpaceConversion: 'none', premultiplyAlpha: 'none' });
            if (!over && sheet === mine && !lost) {
                painter.sheet(bitmap, state);
                mine.ready = true;
                soon();
            }
            bitmap.close();
        } catch {
            // The land is drawn without it.
        }
    }

    /** The part of the map in view, in tiles, and where a creature and its shadow come on the canvas. */
    function airspace(across, down) {
        const { originX, originY, scaleX, scaleY, left, top, size, smooth } = state, zoomed = state.zoom;
        const tile = (x, y) => [((x / zoomed + left - originX) / scaleX) / size, ((y / zoomed + top - originY) / scaleY) / size];
        const { view } = cover(frame, figure, 0), [x0, y0] = tile(view.left, view.top), [x1, y1] = tile(view.right, view.bottom);
        const whole = smooth ? value => value : value => Math.round(value * size) / size;
        const at = (x, y, width, height) => {
            const middle = [((originX + x * size * scaleX - left) * zoomed - box.left) * across, ((originY + y * size * scaleY - top) * zoomed - box.top) * down];
            const half = [width * scaleX * zoomed * across / 2, height * scaleY * zoomed * down / 2];
            return { left: middle[0] - half[0], top: middle[1] - half[1], right: middle[0] + half[0], bottom: middle[1] + half[1] };
        };
        const wide = size * scaleX * zoomed * across, high = size * scaleY * zoomed * down;
        const east = (originX - left) * zoomed - box.left, south = (originY - top) * zoomed - box.top;
        return {
            view: { left: x0, top: y0, right: x1, bottom: y1 },
            weather: {
                // Height is drawn as a way north.
                view: [2 * wide / canvas.width, 0, 0, 0, 0, 2 * high / canvas.height, 0, 0, 0, -2 * high / canvas.height, 0, 0, 2 * east * across / canvas.width - 1, 1 - 2 * south * down / canvas.height, 0, 1],
                scale: wide, middle: [(x0 + x1) / 2, (y0 + y1) / 2 + 3], reach: Math.max(x1 - x0, y1 - y0),
            },
            put: one => ({
                ...one, box: at(whole(one.x), whole(one.y - one.height), one.cut[2], one.cut[3]),
                under: one.shadow ? at(whole(one.x), whole(one.y), one.cut[2] * 0.8, one.cut[3] * 0.45) : null,
            }),
        };
    }

    function draw() {
        asked = 0;
        if (!state || over || lost) return;
        const now = performance.now(), recast = cast(), moving = painter.moves && !still(), crossed = moving && flock !== null && sheet?.ready === true;
        const rains = moving && laidOver !== null && laidOver.weathers.length > 0, flies = crossed || rains;
        const across = canvas.width / (box.right - box.left), down = canvas.height / (box.bottom - box.top);
        if (dirty || recast || now >= due) land(now, across, down, moving, flies);
        let wait = due - now;
        if (flies) {
            const { view, put, weather } = airspace(across, down), creatures = crossed ? flock.step(now, view).map(put) : [];
            painter.fly(creatures, state, shownPart, shownLight, now, rains ? { made: laidOver, at: weather } : null);
            wait = Math.min(wait, rains ? GLIDE_MS : creatures.length > 0 ? (state.smooth ? GLIDE_MS : FLY_MS) : Math.max(FLY_MS, flock.next - now));
        }
        clearTimeout(timer);
        if (wait < Infinity) timer = setTimeout(ask, Math.max(0, wait));
    }

    /** Draws the land; `flies` when creatures are to go over it. */
    function land(now, across, down, moving, flies) {
        dirty = false;
        const items = [], under = [];
        let waiting = false, failed = false;
        // Edges on whole pixels, worked out from where they are, so neighbours meet.
        const item = (made, entry, size, place) => ({
            made, x: entry.x, y: entry.y, size,
            left: Math.round((place.left - box.left) * across), top: Math.round((place.top - box.top) * down),
            right: Math.round((place.left + place.width - box.left) * across), bottom: Math.round((place.top + place.height - box.top) * down),
        });
        for (const entry of state.pictures) {
            const place = placed(state, entry);
            if (!overlaps(place, box)) continue;
            const picture = pictures.get(entry.address) ?? load(entry.address);
            picture.used = now;
            if (picture.bitmap) {
                picture.made = painter.make(picture.bitmap, state);
                picture.bitmap.close();
                picture.bitmap = null;
            }
            let { made } = picture;
            if (!made) {
                if (picture.failed) failed = true; else waiting = true;
                // Until a changed picture is here, the one it replaces stays.
                made = pictures.get(entry.before)?.made;
            }
            if (made) items.push(item(made, entry, state.size, place));
        }
        // Until every picture of another size is here, those of the last one lie under them.
        if (last && waiting) {
            for (const entry of last.pictures) {
                const place = placed({ ...state, scaleX: last.scaleX, scaleY: last.scaleY }, entry), picture = pictures.get(entry.address);
                if (!picture?.made || !overlaps(place, box)) continue;
                picture.used = now;
                under.push(item(picture.made, entry, last.size, place));
            }
        } else last = null;
        const part = fade(now), light = lightBetween(lightBefore, lightAfter, part);
        painter.draw([...under, ...items], state, moving ? now / (state.smooth ? MELT_MS : FRAME_MS) % state.frames : 0, part, light, moving ? now : 0, laidOver, flies);
        [shownLight, shownPart] = [light, part];
        if (failed && !waiting) delete figure.dataset.pictured;
        else if (!waiting) figure.dataset.pictured = '';
        forget();
        if (part < 1) soon();
        const airy = drifts(light) || stirs(laidOver), step = state.smooth ? SMOOTH_MS : airy ? AIR_MS : FRAME_MS;
        due = moving && (state.frames > 1 || airy) ? now + step - now % step : Infinity;
        if (moving && flashes(laidOver)) due = Math.min(due, Math.max(now + FLASH_MS, lightning(now).next));
    }

    /** Drops the pictures longest out of view. */
    function forget() {
        const listed = new Set([...state.pictures, ...last?.pictures ?? []].flatMap(entry => [entry.address, entry.before]));
        const idle = [...pictures].filter(([address, picture]) => picture.used < performance.now() - 1000 && (picture.made || !listed.has(address)))
            .sort((a, b) => b[1].used - a[1].used);
        for (const [address, picture] of idle.slice(KEPT)) {
            if (picture.made) painter.free(picture.made);
            pictures.delete(address);
        }
    }

    function update(next) {
        if (over) return;
        painter ??= shaded(canvas) ?? painted(canvas, next.side);
        if (!painter) return;
        const rows = paletteRows(next.palette, next.smooth), light = lightOf(unlit() ? { ...next.palette, light: null } : next.palette), another = state?.set !== next.set;
        if (!after || another || rows.some((value, i) => value !== after[i]) || JSON.stringify(light) !== JSON.stringify(lightAfter)) {
            const now = performance.now(), fades = after && !another;
            [before, lightBefore] = fades ? [between(before, after, fade(now)), lightBetween(lightBefore, lightAfter, fade(now))] : [rows, light];
            [after, lightAfter, faded] = [rows, light, fades ? now : -FADE_MS];
            painter.colour(before, after, next.smooth);
        }
        const resized = !another && state.size !== next.size;
        if (resized) last ??= state;
        else if (another) last = null;
        const shown = another || resized ? new Map() : new Map(state.pictures.map(entry => [`${entry.x},${entry.y}`, pictures.get(entry.address)?.made ? entry.address : entry.before]));
        if (next.pictures !== state?.pictures) {
            for (const entry of next.pictures) {
                entry.before = shown.get(`${entry.x},${entry.y}`);
                // A new list gives the game another chance to serve what it had lost.
                const picture = pictures.get(entry.address);
                if (picture?.failed && picture.tries < TRIES) fetchInto(entry.address, picture);
            }
        }
        if (next.layers !== state?.layers || next.size !== state?.size) {
            const { layers } = next;
            laidOver = layers && !unlit() ? laid(layers, { across: 16 / next.size, down: 16 / next.size }) : null;
            flock = layers?.sky.length ? Flock.over(layers.sky, flock) : null;
        }
        const cutFrom = next.layers?.sheet ?? null, dyed = state?.smooth === next.smooth;
        state = next;
        if (cutFrom !== (sheet?.address ?? null) || !dyed) fetchSheet(cutFrom);
        soon();
    }

    function onLost(event) {
        event.preventDefault();
        lost = true;
        for (const picture of pictures.values()) picture.made = null;
    }
    function onRestored() {
        lost = false;
        // The browser keeps the files, so asking again costs no trip to the game.
        pictures.clear();
        painter.restart();
        painter.colour(before, after, state?.smooth ?? false);
        if (sheet?.address) fetchSheet(sheet.address);
        soon();
    }

    const sizes = new ResizeObserver(() => { box = null; soon(); });
    sizes.observe(frame);
    sizes.observe(figure);
    const setting = new MutationObserver(soon);
    setting.observe(document.documentElement, { attributes: true, attributeFilter: ['data-reduce-motion'] });
    frame.addEventListener('scroll', soon, { passive: true });
    motion.addEventListener('change', soon);
    canvas.addEventListener('webglcontextlost', onLost);
    canvas.addEventListener('webglcontextrestored', onRestored);

    return {
        update,
        dispose() {
            over = true;
            cancelAnimationFrame(asked);
            clearTimeout(timer);
            sizes.disconnect();
            setting.disconnect();
            frame.removeEventListener('scroll', soon);
            motion.removeEventListener('change', soon);
            canvas.removeEventListener('webglcontextlost', onLost);
            canvas.removeEventListener('webglcontextrestored', onRestored);
            delete figure.dataset.pictured;
            for (const picture of pictures.values()) picture.bitmap?.close();
            pictures.clear();
            painter?.end();
        },
    };
}
