// The light over a map's tile pictures, for every view that draws them with WebGL 2: cloud shadows and mist that drift over
// the land, bright spots that shine past their edges, and a view at a slant whose near and far parts are out of focus.
//
// Clouds and mist belong to the land, so a view adds AIR to the shader that draws it. Glow and blur belong to the picture as
// a whole: a view draws into a stage() and the stage puts the finished picture on the canvas.

/** How often drifting air moves on, in milliseconds: by whole pixels of a tile, as sprites of the time did. */
export const AIR_MS = 172;

const PARTS = ['glow', 'clouds', 'mist', 'blur'];

/** Someone who asked their system for more contrast or less transparency gets the pictures without light over them. */
const plain = ['(prefers-contrast: more)', '(prefers-reduced-transparency: reduce)'];

/** Whether the reader's system asks for pictures without light over them. */
export const unlit = () => plain.some(query => globalThis.matchMedia?.(query).matches);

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

/** The names of AIR's uniforms. */
export const AIR_UNIFORMS = ['air', 'haze', 'airTime'];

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

/** Compiles a program, its `inputs` numbered in order, and finds its uniforms; null when the browser cannot. */
export function compile(gl, vertex, fragment, names, inputs = []) {
    const program = gl.createProgram();
    for (const [type, source] of [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]]) {
        const shader = gl.createShader(type);
        gl.shaderSource(shader, source);
        gl.compileShader(shader);
        gl.attachShader(program, shader);
    }
    inputs.forEach((name, at) => gl.bindAttribLocation(program, at, name));
    gl.linkProgram(program);
    if (!gl.getProgramParameter(program, gl.LINK_STATUS)) return null;
    return { program, ...Object.fromEntries(names.map(name => [name, gl.getUniformLocation(program, name)])) };
}

/**
 * Somewhere to draw a picture that glows or blurs. `begin(width, height)` makes it what is drawn to; `end(light, reach)`
 * puts the picture on the canvas, or `into` a target as large, shining `reach` pixels far. With `solid` it has depth, and its edges are smoothed.
 * Null when the browser cannot.
 */
export function stage(gl, { solid = false } = {}) {
    const programs = {
        shrink: compile(gl, WHOLE, SHRINK, ['seen', 'texel', 'bright']), spread: compile(gl, WHOLE, SPREAD, ['seen', 'along']),
        finish: compile(gl, WHOLE, FINISH, ['seen', 'shine', 'soft', 'glow', 'blur', 'focus']),
    };
    if (Object.values(programs).includes(null)) return null;
    const empty = gl.createVertexArray();
    let size = null, scene, shine, soft, spare, drawn;

    function target(width, height) {
        const texture = gl.createTexture(), buffer = gl.createFramebuffer();
        gl.bindTexture(gl.TEXTURE_2D, texture);
        gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, width, height);
        for (const filter of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, filter, gl.LINEAR);
        for (const wrap of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, wrap, gl.CLAMP_TO_EDGE);
        gl.bindFramebuffer(gl.FRAMEBUFFER, buffer);
        gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, texture, 0);
        return { texture, buffer, width, height };
    }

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
        for (const made of [scene, shine, soft, spare]) {
            if (!made) continue;
            gl.deleteTexture(made.texture);
            gl.deleteFramebuffer(made.buffer);
        }
        if (drawn) {
            drawn.parts.forEach(part => gl.deleteRenderbuffer(part));
            gl.deleteFramebuffer(drawn.buffer);
        }
        scene = shine = soft = spare = drawn = undefined;
    }

    function pass(name, to) {
        const program = programs[name];
        gl.useProgram(program.program);
        gl.bindFramebuffer(gl.FRAMEBUFFER, to?.buffer ?? null);
        gl.viewport(0, 0, to?.width ?? size[0], to?.height ?? size[1]);
        return program;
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
                gl.activeTexture(gl.TEXTURE0);
                scene = target(width, height);
                const small = [Math.max(1, width >> 2), Math.max(1, height >> 2)];
                [shine, soft, spare] = [target(...small), target(...small), target(...small)];
                if (solid) drawn = solidTarget(width, height);
            }
            gl.bindFramebuffer(gl.FRAMEBUFFER, (drawn ?? scene).buffer);
        },
        end(light, reach, focus = 0.5, into = null) {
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
            paint();
            gl.activeTexture(gl.TEXTURE0);
            gl.bindVertexArray(null);
        },
    };
}
