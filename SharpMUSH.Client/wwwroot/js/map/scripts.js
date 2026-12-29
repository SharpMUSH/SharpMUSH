// What a plugin draws over a map itself (the engine/map-effect-kind slot): a module of its own, whose default export is `start(gl)`,
// called once for each drawing of the map there is. It returns `{ draw(view), end() }`: `draw` is called for every frame that is
// drawn, with what draw() below is given, and `end` frees what it made. It draws into the map's own WebGL 2 context, over the
// land and in the same depth, and may leave any state behind: that is put back. One that throws is not called again.

/** Each script by its address, as the browser reads it once. */
const modules = new Map();

/** @param {string} address */
function read(address) {
    if (!modules.has(address)) modules.set(address, import(address).then(module => module.default, error => { console.error(`The map effect ${address} cannot be read:`, error); }));
    return modules.get(address);
}

const SWITCHES = ['BLEND', 'DEPTH_TEST', 'CULL_FACE', 'SCISSOR_TEST', 'STENCIL_TEST', 'POLYGON_OFFSET_FILL', 'DITHER', 'RASTERIZER_DISCARD'];
const UNITS = 6;

/** Notes what a script may change of a context, and gives what puts it back. */
export function kept(gl) {
    const now = name => gl.getParameter(gl[name]);
    const switches = SWITCHES.map(name => [gl[name], gl.isEnabled(gl[name])]), unit = now('ACTIVE_TEXTURE');
    const [program, array, buffer, framebuffer, reading, viewport, scissor, depth, compare, colour, clear] = ['CURRENT_PROGRAM', 'VERTEX_ARRAY_BINDING', 'ARRAY_BUFFER_BINDING',
        'DRAW_FRAMEBUFFER_BINDING', 'READ_FRAMEBUFFER_BINDING', 'VIEWPORT', 'SCISSOR_BOX', 'DEPTH_WRITEMASK', 'DEPTH_FUNC', 'COLOR_WRITEMASK', 'COLOR_CLEAR_VALUE'].map(now);
    const deep = now('DEPTH_CLEAR_VALUE'), range = now('DEPTH_RANGE');
    const blend = ['BLEND_SRC_RGB', 'BLEND_DST_RGB', 'BLEND_SRC_ALPHA', 'BLEND_DST_ALPHA'].map(now), equation = ['BLEND_EQUATION_RGB', 'BLEND_EQUATION_ALPHA'].map(now);
    const unpack = ['UNPACK_FLIP_Y_WEBGL', 'UNPACK_PREMULTIPLY_ALPHA_WEBGL', 'UNPACK_COLORSPACE_CONVERSION_WEBGL', 'UNPACK_ALIGNMENT'].map(name => [gl[name], now(name)]);
    const textures = Array.from({ length: UNITS }, (_, at) => {
        gl.activeTexture(gl.TEXTURE0 + at);
        return [now('TEXTURE_BINDING_2D'), now('TEXTURE_BINDING_2D_ARRAY'), now('TEXTURE_BINDING_3D'), now('SAMPLER_BINDING')];
    });
    gl.activeTexture(unit);
    return () => {
        for (const [name, on] of switches) gl[on ? 'enable' : 'disable'](name);
        gl.useProgram(program);
        gl.bindVertexArray(array);
        gl.bindBuffer(gl.ARRAY_BUFFER, buffer);
        gl.bindFramebuffer(gl.DRAW_FRAMEBUFFER, framebuffer);
        gl.bindFramebuffer(gl.READ_FRAMEBUFFER, reading);
        gl.viewport(...viewport);
        gl.scissor(...scissor);
        gl.depthMask(depth);
        gl.depthFunc(compare);
        gl.colorMask(...colour);
        gl.clearColor(...clear);
        gl.clearDepth(deep);
        gl.depthRange(...range);
        gl.blendFuncSeparate(...blend);
        gl.blendEquationSeparate(...equation);
        for (const [name, value] of unpack) gl.pixelStorei(name, value);
        textures.forEach((bound, at) => {
            gl.activeTexture(gl.TEXTURE0 + at);
            [gl.TEXTURE_2D, gl.TEXTURE_2D_ARRAY, gl.TEXTURE_3D].forEach((kind, i) => gl.bindTexture(kind, bound[i]));
            gl.bindSampler(at, bound[3]);
        });
        gl.activeTexture(unit);
    };
}

/**
 * What runs plugins' scripts over one level. `draw(made, view)` takes the `scripts` of what laid() gives and, for them, `matrix`
 * from tiles east, up and south to the canvas, `base` how high the ground is, `canvas` its size in pixels, `middle` of the view
 * and its `reach` across or down in tiles, `bounds` of the land or null, `alpha` of the level, and `now` in milliseconds. A
 * script is also told `settings`, every setting of its effect by id, and `places`, the middles of the places it lies on, two
 * numbers for each, or null for everywhere.
 */
export function scripts(gl) {
    /** By effect: the address, and once it is read what start() gave; null for one that has failed. */
    const running = new Map();
    let gone = false;

    function attempt(address, what) {
        const back = kept(gl);
        // A script may draw into a texture of its own, so it is not kept to the part of the canvas in view.
        gl.disable(gl.SCISSOR_TEST);
        try {
            return what();
        } catch (error) {
            console.error(`The map effect ${address} is switched off:`, error);
            return null;
        } finally {
            back();
        }
    }

    const end = one => one?.effect && attempt(one.address, () => { one.effect.end?.(); });

    return {
        draw(made, view) {
            made.forEach(({ address, settings, places }, at) => {
                let one = running.get(at);
                if (one?.address !== address) {
                    end(one);
                    running.set(at, one = { address, effect: undefined });
                    const mine = one;
                    read(address).then(start => {
                        if (gone || running.get(at) !== mine) return;
                        mine.effect = typeof start === 'function' ? attempt(address, () => start(gl)) ?? null : null;
                    });
                }
                if (!one.effect) return;
                if (attempt(address, () => { one.effect.draw({ ...view, settings, places }); return true; }) !== null) return;
                end(one);
                one.effect = null;
            });
            for (const [at, one] of running) {
                if (at < made.length) continue;
                end(one);
                running.delete(at);
            }
        },
        free() {
            gone = true;
            for (const one of running.values()) end(one);
            running.clear();
        },
    };
}
