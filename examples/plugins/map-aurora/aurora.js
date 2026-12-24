// Curtains of light over a map. The map calls `start` once with its WebGL 2 context, then `draw` for every frame, and puts back
// whatever state was changed.

const VERTEX = `#version 300 es
uniform mat4 matrix; uniform float height; uniform vec3 view; out vec2 tile;
void main() {
    vec2 corner = vec2(gl_VertexID & 1, gl_VertexID >> 1) * 2. - 1.;
    tile = view.xy + corner * view.z;
    gl_Position = matrix * vec4(tile.x, height, tile.y, 1.);
}`;

const FRAGMENT = `#version 300 es
precision highp float;
uniform vec3 colour; uniform vec4 bounds; uniform float time, strength; in vec2 tile; out vec4 shown;
float curtain(vec2 at, float bend, float width) {
    float line = 5. * sin(at.x * .11 + time * .13 + bend) + 2.5 * sin(at.x * .27 - time * .21 + bend * 2.);
    float off = at.y - line;
    // A sharp lower edge that fades upward, with rays along it.
    float body = off > 0. ? exp(-off * 2.) : exp(off / width);
    return body * (.65 + .35 * sin(at.x * 1.7 + 3. * sin(at.x * .31 + time * .4)));
}
void main() {
    // Two curtains across the middle, as large as the land is high.
    vec2 at = (tile - (bounds.xy + bounds.zw) / 2.) * 40. / (bounds.w - bounds.y);
    float low = curtain(at + vec2(0., 5.), 0., 3.5), high = curtain(at - vec2(0., 6.), 2.4, 2.5);
    vec3 light = colour * low + mix(colour, vec3(.65, .3, 1.), .7) * high;
    vec2 edge = min(tile - bounds.xy, bounds.zw - tile);
    light *= strength * smoothstep(0., 2., min(edge.x, edge.y));
    // Premultiplied, with less alpha than light: it brightens what is under it.
    shown = vec4(light, .25 * max(light.r, max(light.g, light.b)));
}`;

export default function start(gl) {
    const program = gl.createProgram();
    for (const [kind, source] of [[gl.VERTEX_SHADER, VERTEX], [gl.FRAGMENT_SHADER, FRAGMENT]]) {
        const shader = gl.createShader(kind);
        gl.shaderSource(shader, source);
        gl.compileShader(shader);
        gl.attachShader(program, shader);
    }
    gl.linkProgram(program);
    if (!gl.getProgramParameter(program, gl.LINK_STATUS)) throw new Error(gl.getProgramInfoLog(program));
    const at = Object.fromEntries(['matrix', 'height', 'view', 'colour', 'bounds', 'time', 'strength'].map(name => [name, gl.getUniformLocation(program, name)]));
    const empty = gl.createVertexArray();

    return {
        draw({ matrix, base, middle, reach, bounds, alpha, now, settings }) {
            gl.useProgram(program);
            gl.bindVertexArray(empty);
            gl.uniformMatrix4fv(at.matrix, false, matrix);
            gl.uniform1f(at.height, base + 2);
            gl.uniform3f(at.view, middle[0], middle[1], reach);
            gl.uniform4fv(at.bounds, bounds ?? [middle[0] - reach, middle[1] - reach, middle[0] + reach, middle[1] + reach]);
            gl.uniform3fv(at.colour, [1, 3, 5].map(from => parseInt(settings.colour.slice(from, from + 2), 16) / 255));
            gl.uniform1f(at.time, now / 1000 * settings.pace % 10000);
            gl.uniform1f(at.strength, settings.strength / 100 * alpha);
            gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
        },
        end() {
            gl.deleteProgram(program);
            gl.deleteVertexArray(empty);
        },
    };
}
