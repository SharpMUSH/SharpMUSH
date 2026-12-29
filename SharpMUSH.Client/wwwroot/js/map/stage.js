// Glow and blur, which belong to a finished picture as a whole: a view draws into a stage() and the stage puts the picture on
// the canvas, its bright spots shining past their edges and, seen at a slant, its near and far parts out of focus.

import { only, program, release, target } from './gl.js';

const WHOLE = `#version 300 es
out vec2 at;
void main() { at = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2.; gl_Position = vec4(at * 2. - 1., 0., 1.); }`;

// The picture a quarter as large, and of it only what is bright when that is asked for.
const SHRINK = `#version 300 es
precision highp float; uniform sampler2D seen; uniform vec2 texel; uniform float bright; in vec2 at; out vec4 shown;
void main() {
    vec4 sum = vec4(0.);
    for (int y = 0; y < 2; y++) for (int x = 0; x < 2; x++) {
        vec4 c = texture(seen, at + (vec2(x, y) * 2. - 1.) * texel);
        if (bright > 0.) c.rgb *= smoothstep(bright - .1, bright + .22, dot(c.rgb, vec3(.299, .587, .114)));
        sum += c;
    }
    shown = sum / 4.;
}`;

const SPREAD = `#version 300 es
precision highp float; uniform sampler2D seen; uniform vec2 along; in vec2 at; out vec4 shown;
void main() {
    shown = texture(seen, at) * .227;
    shown += (texture(seen, at + along * 1.385) + texture(seen, at - along * 1.385)) * .3162;
    shown += (texture(seen, at + along * 3.231) + texture(seen, at - along * 3.231)) * .0703;
}`;

const FINISH = `#version 300 es
precision highp float; uniform sampler2D seen, shine, soft; uniform float glow, blur, focus; in vec2 at; out vec4 shown;
void main() {
    vec4 c = texture(seen, at);
    if (blur > 0.) c = mix(c, texture(soft, at), smoothstep(.10, .5, abs(at.y - focus)) * blur);
    if (glow > 0.) c.rgb = c.a - (c.a - min(c.rgb, c.a)) * (1. - min(texture(shine, at).rgb * glow * 1.25, 1.));
    shown = c;
}`;

/**
 * Somewhere to draw a picture that glows or blurs. `begin(width, height)` makes it what is drawn to; `end(light, reach)`
 * puts the picture on the canvas, or `into` a target as large, shining `reach` pixels far, and with `clip` only that part of it. With `solid` it has depth, and its edges are smoothed.
 * Null when the browser cannot.
 */
export function stage(gl, { solid = false } = {}) {
    const programs = {
        shrink: program(gl, WHOLE, SHRINK), spread: program(gl, WHOLE, SPREAD),
        finish: program(gl, WHOLE, FINISH),
    };
    if (Object.values(programs).includes(null)) return null;
    const empty = gl.createVertexArray();
    let size = null, scene, shine, soft, spare, drawn;

    function solidTarget(width, height) {
        const buffer = gl.createFramebuffer(), parts = [];
        gl.bindFramebuffer(gl.FRAMEBUFFER, buffer);
        for (const [place, format] of [[gl.COLOR_ATTACHMENT0, gl.RGBA8], [gl.DEPTH_ATTACHMENT, gl.DEPTH_COMPONENT24]]) {
            const part = gl.createRenderbuffer();
            gl.bindRenderbuffer(gl.RENDERBUFFER, part);
            gl.renderbufferStorageMultisample(gl.RENDERBUFFER, Math.min(4, gl.getParameter(gl.MAX_SAMPLES)), format, width, height);
            gl.framebufferRenderbuffer(gl.FRAMEBUFFER, place, gl.RENDERBUFFER, part);
            parts.push(part);
        }
        return { buffer, parts };
    }

    function drop() {
        for (const made of [scene, shine, soft, spare]) release(gl, made);
        if (drawn) {
            drawn.parts.forEach(part => gl.deleteRenderbuffer(part));
            gl.deleteFramebuffer(drawn.buffer);
        }
        scene = shine = soft = spare = drawn = undefined;
    }

    function pass(name, to) {
        const made = programs[name];
        gl.useProgram(made.program);
        gl.bindFramebuffer(gl.FRAMEBUFFER, to?.buffer ?? null);
        gl.viewport(0, 0, to?.width ?? size[0], to?.height ?? size[1]);
        return made;
    }

    const paint = () => gl.drawArrays(gl.TRIANGLES, 0, 3);

    /** A small, soft copy of the picture: all of it, or only what is brighter than `bright`. */
    function softened(to, bright, reach) {
        const shrink = pass('shrink', to);
        gl.bindTexture(gl.TEXTURE_2D, scene.texture);
        gl.uniform2f(shrink.texel, 1 / size[0], 1 / size[1]);
        gl.uniform1f(shrink.bright, bright);
        paint();
        // Twice, the second time further, for a wide soft edge from few samples.
        for (const part of [0.35, 1]) {
            const step = Math.max(0.5, reach / 4 / 4 * part);
            for (const [from, into, x, y] of [[to, spare, step / to.width, 0], [spare, to, 0, step / to.height]]) {
                const spread = pass('spread', into);
                gl.bindTexture(gl.TEXTURE_2D, from.texture);
                gl.uniform2f(spread.along, x, y);
                paint();
            }
        }
    }

    return {
        begin(width, height) {
            if (size?.[0] !== width || size[1] !== height) {
                drop();
                size = [width, height];
                scene = target(gl, width, height);
                const small = [Math.max(1, width >> 2), Math.max(1, height >> 2)];
                [shine, soft, spare] = [target(gl, ...small), target(gl, ...small), target(gl, ...small)];
                if (solid) drawn = solidTarget(width, height);
            }
            gl.bindFramebuffer(gl.FRAMEBUFFER, (drawn ?? scene).buffer);
        },
        end(light, reach, focus = 0.5, into = null, clip = null) {
            if (drawn) {
                gl.bindFramebuffer(gl.READ_FRAMEBUFFER, drawn.buffer);
                gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, scene.buffer);
                gl.blitFramebuffer(0, 0, ...size, 0, 0, ...size, gl.COLOR_BUFFER_BIT, gl.NEAREST);
            }
            gl.bindVertexArray(empty);
            gl.disable(gl.DEPTH_TEST);
            gl.disable(gl.BLEND);
            gl.activeTexture(gl.TEXTURE0);
            if (light.glow > 0) softened(shine, light.bright, reach);
            if (light.blur > 0) softened(soft, 0, 4 + 14 * light.blur);
            const finish = pass('finish', into);
            [scene, shine, soft].forEach((made, unit) => {
                gl.activeTexture(gl.TEXTURE0 + unit);
                gl.bindTexture(gl.TEXTURE_2D, made.texture);
            });
            gl.uniform1i(finish.seen, 0);
            gl.uniform1i(finish.shine, 1);
            gl.uniform1i(finish.soft, 2);
            gl.uniform1f(finish.glow, light.glow);
            gl.uniform1f(finish.blur, Math.min(1, light.blur * 1.4));
            gl.uniform1f(finish.focus, focus);
            only(gl, size[1], clip);
            paint();
            only(gl, size[1], null);
            gl.activeTexture(gl.TEXTURE0);
            gl.bindVertexArray(null);
        },
    };
}
