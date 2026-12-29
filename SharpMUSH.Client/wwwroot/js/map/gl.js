// What every part of the map's WebGL 2 drawing needs: programs, textures, targets to draw into, and many copies of one square.

/**
 * A linked program and where each of its uniforms is, by name. The names come from the program itself, so none can be left out;
 * one the browser found no use for is undefined, which WebGL passes over.
 * @typedef {{ program: WebGLProgram } & Record<string, any>} Program
 */

/** Links a program, its `inputs` numbered in order; null when the browser cannot. */
export function program(gl, vertex, fragment, inputs = []) {
    const made = gl.createProgram();
    const shaders = [[gl.VERTEX_SHADER, vertex], [gl.FRAGMENT_SHADER, fragment]].map(([type, source]) => {
        const shader = gl.createShader(type);
        gl.shaderSource(shader, source);
        gl.compileShader(shader);
        gl.attachShader(made, shader);
        return shader;
    });
    inputs.forEach((name, at) => gl.bindAttribLocation(made, at, name));
    gl.linkProgram(made);
    // Asking after a shader makes the browser wait for it, so that is left for when the whole has failed.
    const linked = gl.getProgramParameter(made, gl.LINK_STATUS);
    if (!linked && !gl.isContextLost()) console.error('A map shader failed:', gl.getProgramInfoLog(made), ...shaders.map(shader => gl.getShaderInfoLog(shader)));
    for (const shader of shaders) gl.deleteShader(shader);
    if (!linked) {
        gl.deleteProgram(made);
        return null;
    }
    const found = Array.from({ length: gl.getProgramParameter(made, gl.ACTIVE_UNIFORMS) }, (_, at) => gl.getActiveUniform(made, at).name);
    return { program: made, ...Object.fromEntries(found.map(name => [name.replace('[0]', ''), gl.getUniformLocation(made, name)])) };
}

/** A new texture, bound to a unit, that ends at its edges. */
export function texture(gl, { unit = 0, kind = gl.TEXTURE_2D, filter = gl.LINEAR } = {}) {
    const made = gl.createTexture();
    gl.activeTexture(gl.TEXTURE0 + unit);
    gl.bindTexture(kind, made);
    for (const name of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(kind, name, filter);
    for (const wrap of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T, gl.TEXTURE_WRAP_R]) gl.texParameteri(kind, wrap, gl.CLAMP_TO_EDGE);
    return made;
}

/** A texture and the framebuffer that draws into it, which is left bound. */
export function target(gl, width, height) {
    const made = texture(gl), buffer = gl.createFramebuffer();
    gl.texStorage2D(gl.TEXTURE_2D, 1, gl.RGBA8, width, height);
    gl.bindFramebuffer(gl.FRAMEBUFFER, buffer);
    gl.framebufferTexture2D(gl.FRAMEBUFFER, gl.COLOR_ATTACHMENT0, gl.TEXTURE_2D, made, 0);
    return { texture: made, buffer, width, height };
}

/** Frees what target() made, or any texture kept the same way; null is nothing to free. */
export function release(gl, made) {
    if (!made) return;
    gl.deleteTexture(made.texture);
    if (made.buffer) gl.deleteFramebuffer(made.buffer);
}

/** Draws only inside a part of a picture `height` pixels high, given in pixels from its top left corner; null for all of it again. */
export function only(gl, height, part) {
    if (!part) return gl.disable(gl.SCISSOR_TEST);
    gl.enable(gl.SCISSOR_TEST);
    gl.scissor(part.left, height - part.bottom, Math.max(0, part.right - part.left), Math.max(0, part.bottom - part.top));
}

/**
 * Puts a picture from the game into the texture bound. In a set of numbers only red and green say anything, unless the palette
 * has other `pages`: blue is the page a number is on. Without them it takes half the memory, and blue reads as 0.
 */
export function upload(gl, bitmap, { smooth, pages }) {
    const [kept, given] = smooth || pages?.length ? [gl.RGBA8, gl.RGBA] : [gl.RG8, gl.RG];
    gl.texImage2D(gl.TEXTURE_2D, 0, kept, given, gl.UNSIGNED_BYTE, bitmap);
}

/** Uploads bytes as they are, and leaves how a page uploads its own pictures as it was. */
export function exactly(gl, upload) {
    const names = [gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL], before = names.map(name => gl.getParameter(name));
    gl.pixelStorei(names[0], gl.NONE);
    gl.pixelStorei(names[1], false);
    try {
        upload();
    } finally {
        names.forEach((name, i) => gl.pixelStorei(name, before[i]));
    }
}

/** Squares from -1 to 1 drawn many at a time: `parts` are how many numbers each of a square's own inputs takes, after `corner`. */
export function squares(gl, ...parts) {
    const array = gl.createVertexArray(), corners = gl.createBuffer(), own = gl.createBuffer(), each = parts.reduce((sum, part) => sum + part);
    let many = 0;
    gl.bindVertexArray(array);
    gl.bindBuffer(gl.ARRAY_BUFFER, corners);
    gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([-1, -1, 1, -1, -1, 1, 1, 1]), gl.STATIC_DRAW);
    gl.enableVertexAttribArray(0);
    gl.vertexAttribPointer(0, 2, gl.FLOAT, false, 0, 0);
    gl.bindBuffer(gl.ARRAY_BUFFER, own);
    parts.reduce((offset, size, i) => {
        gl.enableVertexAttribArray(i + 1);
        gl.vertexAttribPointer(i + 1, size, gl.FLOAT, false, each * 4, offset);
        gl.vertexAttribDivisor(i + 1, 1);
        return offset + size * 4;
    }, 0);
    gl.bindVertexArray(null);
    return {
        fill(data) {
            many = data.length / each;
            gl.bindBuffer(gl.ARRAY_BUFFER, own);
            gl.bufferData(gl.ARRAY_BUFFER, data, gl.STATIC_DRAW);
        },
        draw() {
            gl.bindVertexArray(array);
            gl.drawArraysInstanced(gl.TRIANGLE_STRIP, 0, 4, many);
            gl.bindVertexArray(null);
        },
        free() {
            gl.deleteVertexArray(array);
            for (const buffer of [corners, own]) gl.deleteBuffer(buffer);
        },
    };
}

/** A colour, `#rrggbb` with or without its #, as red, green and blue from 0 to 1. */
export function ink(colour) {
    const value = parseInt(colour.replace('#', ''), 16);
    return [(value >> 16) / 255, (value >> 8 & 255) / 255, (value & 255) / 255];
}
