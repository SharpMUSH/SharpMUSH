// How the flat map's pictures get onto its canvas: with WebGL 2, or without it the first frame alone, coloured once.
//
// The colours are looked up as a picture is drawn, so water moves and evening falls without another picture. Each pixel of a
// tile keeps a sharp edge at any zoom.

import { AIR, setAir } from './air.js';
import { dyer } from './dye.js';
import { only, program, release, target, texture, upload } from './gl.js';
import { EFFECTS, bare, fields } from './effects.js';
import { DRAWN, NUMBERS, STEPS, coloured, stacked } from './palette.js';
import { particles } from './particles.js';
import { stage } from './stage.js';

/** How much of the ground a shadow takes away. */
const SHADE = 0.3;
/** How far a bright spot shines, in pixels of a tile, and at the most in those of the canvas. */
const SHINE = 14, SHINE_MOST = 90;

const VERTEX = `#version 300 es
in vec2 corner; uniform vec4 box; uniform float side; out vec2 at;
void main() { at = corner * side; gl_Position = vec4(box.xy + corner * box.zw, 0., 1.); }`;

const FRAGMENT = `#version 300 es
precision highp float; precision highp int;
uniform sampler2D sheet, colours; uniform ivec2 frame; uniform float side, fade, unit; uniform vec2 texels, corner0;
in vec2 at; out vec4 shown;
${AIR}${EFFECTS}
float lamplight = 0.;
vec4 tile(ivec2 p) {
    vec3 s = texelFetch(sheet, clamp(p, ivec2(0), ivec2(int(side) - 1)) + frame, 0).rgb * 255. + .5;
    int n = int(s.r);
    if (n == 0) return vec4(0.);
    float light = max(lamplight, min(floor(s.g), 4.) / 4.);
    ivec2 dark = ivec2(n, int(s.b) * 4);
    vec3 before = mix(texelFetch(colours, dark, 0).rgb, texelFetch(colours, dark + ivec2(0, 1), 0).rgb, light);
    vec3 after = mix(texelFetch(colours, dark + ivec2(0, 2), 0).rgb, texelFetch(colours, dark + ivec2(0, 3), 0).rgb, light);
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
precision highp float; precision highp int; precision highp sampler3D;
uniform sampler2D sheet; uniform sampler3D colours; uniform vec4 frame; uniform float side, fade, melt; uniform vec2 texels, corner0; uniform float unit;
in vec2 at; out vec4 shown;
${AIR}${EFFECTS}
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
${AIR}${EFFECTS}
void main() {
    vec2 step1 = fwidth(at), low = min(cut.xy, cut.xy + cut.zw), first = floor(at - .5) + .5, p = at;
    if (soft < .5 && max(step1.x, step1.y) < 1.) p = first + clamp((at - first - .5) / max(step1, vec2(.0001)) + .5, 0., 1.);
    vec4 c = texture(colours, clamp(p, low + .5, low + abs(cut.zw) - .5) / whole) * shows;
    if (c.a < .004) discard;
    if (shade > 0.) shown = vec4(0., 0., 0., c.a * shade);
    else shown = vec4(layered(c.rgb / c.a, over, 1., lampAt(over, 1.), height) * c.a, c.a);
}`;

/** Whether two parts of the canvas have any of it in common. */
export const meets = (one, other) => one.left < other.right && one.right > other.left && one.top < other.bottom && one.bottom > other.top;

/** Draws with WebGL; null where the browser has none. */
export function shaded(canvas) {
    const gl = canvas.getContext('webgl2', { alpha: true, antialias: false, depth: false, premultipliedAlpha: true });
    if (!gl) return null;
    // The stage that lets the picture glow is made the first time a palette asks for it, and what the effects and the creatures
    // need the first time a level has them; null where the browser cannot.
    let lit, field, kept = null, flyers, falling, rows = null;
    const styles = {};

    /** The program that draws a style, and the texture its palette is in; null when the browser cannot. */
    function style(smooth) {
        const name = smooth ? 'smooth' : 'pixel';
        if (styles[name]) return styles[name];
        const made = program(gl, VERTEX, smooth ? SMOOTH : FRAGMENT, ['corner']);
        if (!made) return null;
        gl.useProgram(made.program);
        gl.uniform1i(made.sheet, 0);
        gl.uniform1i(made.colours, 1);
        made.kind = smooth ? gl.TEXTURE_3D : gl.TEXTURE_2D;
        made.palette = texture(gl, { unit: 1, kind: made.kind, filter: smooth ? gl.LINEAR : gl.NEAREST });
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

    /** Somewhere to keep the land, for drawing it again only where it is in view and for what crosses it. It is `whole` once all of it was drawn. */
    function keep(width, height) {
        if (kept?.width === width && kept.height === height) return kept;
        release(gl, kept);
        kept = { ...target(gl, width, height), whole: false };
        return kept;
    }

    /** Gives a shader the level's effects, or none. */
    function over(uniforms, light) {
        if (field) field.set(uniforms, light.haze[2]);
        else bare(gl, uniforms);
    }

    function flying(smooth) {
        if (flyers === undefined) {
            const made = program(gl, FLYER, FLYER_INK, ['corner']);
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
        make(bitmap, { side, smooth, palette }) {
            const made = { texture: texture(gl, { filter: smooth ? gl.LINEAR : gl.NEAREST }), frames: bitmap.width / side * (bitmap.height / side) };
            upload(gl, bitmap, { smooth, pages: palette.pages });
            return made;
        },
        free: made => gl.deleteTexture(made.texture),
        /** What is in the air is cut from this sheet; null for none. */
        sheet(bitmap, { smooth, palette }) {
            const made = (bitmap || flyers) && flying(smooth);
            if (!made) return;
            const dye = made.dyers[smooth];
            for (const one of [made.sheet, made.cloth]) if (one) dye.free(one);
            made.sheet = bitmap && dye.sheet(bitmap, palette.pages);
            made.cloth = bitmap && dye.cut(made.sheet);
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
            const both = smooth ? Uint8Array.of(...before, ...after) : stacked(before, after);
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(kind, palette);
            if (smooth) gl.texImage3D(kind, 0, gl.RGBA, STEPS, STEPS, STEPS * 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, both);
            else gl.texImage2D(kind, 0, gl.RGBA, NUMBERS, both.length / NUMBERS / 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, both);
        },
        /**
         * Draws the land. `step` is the frame to show, and how far it has gone towards the next; `effects` what laid() gives for the
         * level, or null. With `under` it is kept for fly() to put on the canvas, and then with `clip`, the part of the canvas in view,
         * only that is drawn again, as long as the rest has been drawn before.
         */
        draw(items, { side, smooth }, step, fade, light, now, effects, under, clip) {
            const { width, height } = canvas, glows = light.glow > 0 && items.length > 0 && (lit ??= stage(gl));
            const uniforms = style(smooth), onto = under ? keep(width, height) : null, part = onto?.whole ? clip : null;
            if (effects) field ??= fields(gl);
            field?.show(effects);
            field?.waver(now);
            if (glows) glows.begin(width, height);
            else gl.bindFramebuffer(gl.FRAMEBUFFER, onto?.buffer ?? null);
            if (kept) kept.whole = onto !== null;
            gl.viewport(0, 0, width, height);
            only(gl, height, part);
            gl.clearColor(0, 0, 0, 0);
            gl.clear(gl.COLOR_BUFFER_BIT);
            if (!uniforms) return only(gl, height, null);
            gl.useProgram(uniforms.program);
            gl.uniform1f(uniforms.side, side);
            gl.uniform1f(uniforms.fade, fade);
            setAir(gl, uniforms, light, now);
            over(uniforms, light);
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(uniforms.kind, uniforms.palette);
            gl.activeTexture(gl.TEXTURE0);
            for (const { made, x, y, size, left, top, right, bottom } of part ? items.filter(item => meets(item, part)) : items) {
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
            only(gl, height, null);
            // The flat map is seen from straight above, so none of it is out of focus.
            const { size, left, right } = items[0] ?? {};
            if (glows) glows.end({ ...light, blur: 0 }, Math.min(SHINE_MOST, SHINE * (right - left) / side * size / 16), 0.5, onto, part);
        },
        /** Puts the land on the canvas, and over it what is in the air: `creatures` as Flock gives them, each with its `box` on the canvas and its shadow's; `raining`
         * what laid() gives with where particles() is to draw it, or null. Only what is inside `clip` is drawn over the land. */
        fly(creatures, { smooth }, fade, light, now, raining, clip) {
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
            only(gl, height, clip);
            if (made?.sheet) cross(made, creatures, smooth, light, now);
            if (raining && field) rain(raining, smooth, light, now);
            else if (!raining) falling?.rest();
            only(gl, height, null);
        },
        end() { gl.getExtension('WEBGL_lose_context')?.loseContext(); },
    };

    /** Draws what falls or rises over the land that is on the canvas. */
    function rain({ made, at }, smooth, light, now) {
        falling ??= particles(gl);
        gl.enable(gl.BLEND);
        gl.blendFunc(gl.DST_ALPHA, gl.ONE_MINUS_SRC_ALPHA);
        falling?.draw(made, { ...at, canvas: [canvas.width, canvas.height], round: 0.5, smooth, light, field, now });
        gl.disable(gl.BLEND);
    }

    /** Draws the creatures over the land that is on the canvas. */
    function cross(made, creatures, smooth, light, now) {
        const { width, height } = canvas;
        gl.useProgram(made.program);
        setAir(gl, made, light, now);
        over(made, light);
        gl.uniform1i(made.colours, 0);
        gl.uniform2f(made.whole, made.cloth.width, made.cloth.height);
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
export function painted(canvas, side) {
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

