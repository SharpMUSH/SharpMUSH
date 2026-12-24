// Puts a tile set's pictures into their colours: they come from the game as palette numbers, or as colours for a palette to
// grade, with the lamp light beside them, and what they look like depends on the palette, on their frame and on the lamps.

import { compile } from './map-light.js';

/** How many colours a palette of numbers has. */
export const NUMBERS = 256;
/** The steps of blue, of green and of red a smooth set's palette has colours for, and the least alpha of a pixel that is drawn. */
export const STEPS = 9, DRAWN = 128;

const WHOLE = `#version 300 es
void main() { gl_Position = vec4(vec2(gl_VertexID & 1, gl_VertexID >> 1) * 4. - 1., 0., 1.); }`;

const PIXEL = `#version 300 es
precision highp float; precision highp int;
uniform sampler2D sheet, colours; uniform ivec4 frame; uniform float fade, melt, lamps; out vec4 shown;
void main() {
    vec2 s = texelFetch(sheet, ivec2(gl_FragCoord.xy) + frame.xy, 0).rg * 255. + .5;
    int n = int(s.r);
    if (n == 0) { shown = vec4(0.); return; }
    float light = max(lamps, min(floor(s.g), 4.) / 4.);
    vec3 before = mix(texelFetch(colours, ivec2(n, 0), 0).rgb, texelFetch(colours, ivec2(n, 1), 0).rgb, light);
    vec3 after = mix(texelFetch(colours, ivec2(n, 2), 0).rgb, texelFetch(colours, ivec2(n, 3), 0).rgb, light);
    shown = vec4(mix(before, after, fade), 1.);
}`;

const SMOOTH = `#version 300 es
precision highp float; precision highp sampler3D;
uniform sampler2D sheet; uniform sampler3D colours; uniform ivec4 frame; uniform int beside; uniform float fade, melt, lamps; out vec4 shown;
vec3 graded(vec3 c, float row) {
    vec3 p = c.bgr * ${STEPS - 1}. + .5;
    return texture(colours, vec3(p.xy, p.z + row * ${STEPS}.) / vec3(${STEPS}., ${STEPS}., ${STEPS * 4}.)).rgb;
}
void main() {
    ivec2 at = ivec2(gl_FragCoord.xy);
    vec4 c = texelFetch(sheet, at + frame.xy, 0), next = texelFetch(sheet, at + frame.zw, 0);
    // What is drawn in one of the two frames only does not melt.
    if (c.a >= ${DRAWN}. / 255. && next.a >= ${DRAWN}. / 255.) c = mix(c, next, melt);
    if (c.a < ${DRAWN}. / 255.) { shown = vec4(0.); return; }
    float light = max(lamps, clamp((1. - c.a) * 2.55, 0., 1.));
    vec3 before = mix(graded(c.rgb, 0.), graded(c.rgb, 1.), light), after = mix(graded(c.rgb, 2.), graded(c.rgb, 3.), light);
    shown = vec4(mix(before, after, fade), 1.) * (beside > 0 ? texelFetch(sheet, at + frame.xy + ivec2(beside, 0), 0).r : 1.);
}`;

/**
 * Puts pictures into their colours: `smooth` as MapPicturesDto.Smooth. Null when the browser cannot.
 *
 * - `sheet(bitmap)` is a picture as the game sent it, from createImageBitmap with premultiplyAlpha and
 *   colorSpaceConversion 'none'.
 * - `cut(sheet, copies)` is a cloth for a sheet of things cut out, which a smooth set's has beside them how solid each pixel is.
 * - `cloth(width, height, copies)` is a texture to dye, with that many smaller copies of itself at the most.
 * - `palette(before, after)` takes two palettes' rows, from paletteRows(palette, smooth).
 * - `dye(cloth, sheet, { from, next, melt, fade, lamps })` colours the part of the sheet at `from`, `melt` of the way to the
 *   part at `next` and `fade` of the way between the palettes, with at least `lamps` lamp light, all 0 to 1. The first row of
 *   the cloth is the top of the picture; its colours are premultiplied by its alpha.
 *
 * dye() leaves its own program, framebuffer, viewport and vertex array bound, and blending and the depth test off.
 */
export function dyer(gl, smooth) {
    const made = compile(gl, WHOLE, smooth ? SMOOTH : PIXEL, ['sheet', 'colours', 'frame', 'fade', 'melt', 'lamps', 'beside']);
    if (!made) return null;
    const kind = smooth ? gl.TEXTURE_3D : gl.TEXTURE_2D, empty = gl.createVertexArray(), colours = texture(1, kind, smooth ? gl.LINEAR : gl.NEAREST);
    const finest = gl.getExtension('EXT_texture_filter_anisotropic');
    gl.useProgram(made.program);
    gl.uniform1i(made.sheet, 0);
    gl.uniform1i(made.colours, 1);

    function texture(unit, kind, filter) {
        const one = gl.createTexture();
        gl.activeTexture(gl.TEXTURE0 + unit);
        gl.bindTexture(kind, one);
        for (const name of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(kind, name, filter);
        for (const wrap of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T, gl.TEXTURE_WRAP_R]) gl.texParameteri(kind, wrap, gl.CLAMP_TO_EDGE);
        return one;
    }

    /** Uploads bytes as they are, and leaves how a page uploads its own pictures as it was. */
    function exactly(upload) {
        const names = [gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL], before = names.map(name => gl.getParameter(name));
        gl.pixelStorei(names[0], gl.NONE);
        gl.pixelStorei(names[1], false);
        upload();
        names.forEach((name, i) => gl.pixelStorei(name, before[i]));
        gl.activeTexture(gl.TEXTURE0);
    }

    return {
        sheet(bitmap) {
            const one = texture(0, gl.TEXTURE_2D, gl.NEAREST);
            const [inner, format] = smooth ? [gl.RGBA8, gl.RGBA] : [gl.RG8, gl.RG];
            exactly(() => gl.texImage2D(gl.TEXTURE_2D, 0, inner, format, gl.UNSIGNED_BYTE, bitmap));
            return { texture: one, width: bitmap.width, height: bitmap.height };
        },
        cut(sheet, copies = 3) {
            const width = smooth ? sheet.width / 2 : sheet.width;
            return { ...this.cloth(width, sheet.height, copies), beside: smooth ? width : 0 };
        },
        cloth(width, height, copies = 16) {
            const one = texture(0, gl.TEXTURE_2D, gl.LINEAR), buffer = gl.createFramebuffer();
            gl.texStorage2D(gl.TEXTURE_2D, Math.min(copies + 1, 1 + Math.floor(Math.log2(Math.max(width, height)))), gl.RGBA8, width, height);
            gl.texParameteri(gl.TEXTURE_2D, gl.TEXTURE_MIN_FILTER, gl.LINEAR_MIPMAP_LINEAR);
            if (finest) gl.texParameterf(gl.TEXTURE_2D, finest.TEXTURE_MAX_ANISOTROPY_EXT, Math.min(8, gl.getParameter(finest.MAX_TEXTURE_MAX_ANISOTROPY_EXT)));
            gl.bindFramebuffer(gl.FRAMEBUFFER, buffer);
            gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, one, 0);
            gl.bindFramebuffer(gl.FRAMEBUFFER, null);
            return { texture: one, buffer, width, height };
        },
        palette(before, after) {
            const rows = new Uint8Array(before.length * 2);
            rows.set(before);
            rows.set(after, before.length);
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(kind, colours);
            exactly(() => {
                if (smooth) gl.texImage3D(kind, 0, gl.RGBA, STEPS, STEPS, STEPS * 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, rows);
                else gl.texImage2D(kind, 0, gl.RGBA, NUMBERS, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, rows);
            });
        },
        dye(cloth, sheet, { from = [0, 0], next = from, melt = 0, fade = 1, lamps = 0 } = {}) {
            gl.useProgram(made.program);
            gl.bindVertexArray(empty);
            gl.bindFramebuffer(gl.FRAMEBUFFER, cloth.buffer);
            gl.viewport(0, 0, cloth.width, cloth.height);
            gl.disable(gl.BLEND);
            gl.disable(gl.DEPTH_TEST);
            gl.uniform4i(made.frame, ...from, ...next);
            if (smooth) gl.uniform1i(made.beside, cloth.beside ?? 0);
            gl.uniform1f(made.fade, fade);
            gl.uniform1f(made.melt, melt);
            gl.uniform1f(made.lamps, lamps);
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(kind, colours);
            gl.activeTexture(gl.TEXTURE0);
            gl.bindTexture(gl.TEXTURE_2D, sheet.texture);
            gl.drawArrays(gl.TRIANGLES, 0, 3);
            gl.bindTexture(gl.TEXTURE_2D, cloth.texture);
            gl.generateMipmap(gl.TEXTURE_2D);
        },
        free(one) {
            gl.deleteTexture(one.texture);
            if (one.buffer) gl.deleteFramebuffer(one.buffer);
        },
    };
}
