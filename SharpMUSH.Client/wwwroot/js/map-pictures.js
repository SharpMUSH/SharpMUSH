// The World map's pictures (MapPictures.razor): a canvas behind the map's drawing, over the part of it in view.
//
// A picture holds palette numbers, not colours: red is a pixel's number, green how much lamp light reaches it, 0 to 4, and
// its frames stand two to a row. The colours are looked up as it is drawn, so water moves and evening falls without another
// picture. Each pixel of a tile keeps a sharp edge at any zoom. Without WebGL the first frame is coloured once and stands still.

const NUMBERS = 256;
const FRAME_MS = 345;
const FADE_MS = 900;
// How far past the view the canvas reaches, in CSS pixels: a short scroll shows what is already drawn.
const MARGIN = 200;
// The most pictures kept once out of view, for scrolling back.
const KEPT = 24;
const TRIES = 3;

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

/** A palette's two rows, dark then lit, as red, green, blue and 255 for each number; 0 is see-through. */
export function paletteRows(palette) {
    const rows = new Uint8Array(NUMBERS * 2 * 4);
    [palette.colours, palette.lit ?? palette.colours].forEach((colours, row) => {
        for (let i = 1; i * 6 < colours.length; i++) {
            const colour = parseInt(colours.slice(i * 6, i * 6 + 6), 16), at = (row * NUMBERS + i) * 4;
            rows[at] = colour >> 16; rows[at + 1] = colour >> 8 & 255; rows[at + 2] = colour & 255; rows[at + 3] = 255;
        }
    });
    return rows;
}

/** The rows part of the way from one palette to another. */
export const between = (from, to, part) => from.map((value, i) => Math.round(value + (to[i] - value) * part));

/** The first frame of a sheet's pixels in a palette's colours, for a browser that draws it without WebGL. */
export function coloured(pixels, width, side, rows) {
    const out = new Uint8ClampedArray(side * side * 4);
    for (let y = 0; y < side; y++) {
        for (let x = 0; x < side; x++) {
            const from = (y * width + x) * 4, to = (y * side + x) * 4, number = pixels[from], light = Math.min(4, pixels[from + 1]) / 4;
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
uniform sampler2D sheet, colours; uniform ivec2 frame; uniform float side, fade; uniform vec2 texels;
in vec2 at; out vec4 shown;
vec4 tile(ivec2 p) {
    vec2 s = texelFetch(sheet, clamp(p, ivec2(0), ivec2(int(side) - 1)) + frame, 0).rg * 255. + .5;
    int n = int(s.r);
    if (n == 0) return vec4(0.);
    float light = min(floor(s.g), 4.) / 4.;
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
void main() {
    if (texels.x <= 1. && texels.y <= 1.) { shown = pixel(at); return; }
    vec2 q = texels / 4.;
    shown = (pixel(at - q) + pixel(at + q) + pixel(at + vec2(q.x, -q.y)) + pixel(at + vec2(-q.x, q.y))) / 4.;
}`;

/** Draws with WebGL; null where the browser has none. */
function shaded(canvas) {
    const gl = canvas.getContext('webgl2', { alpha: true, antialias: false, depth: false, premultipliedAlpha: true });
    if (!gl) return null;
    let uniforms, colours;

    function texture(unit) {
        const made = gl.createTexture();
        gl.activeTexture(gl.TEXTURE0 + unit);
        gl.bindTexture(gl.TEXTURE_2D, made);
        for (const filter of [gl.TEXTURE_MIN_FILTER, gl.TEXTURE_MAG_FILTER]) gl.texParameteri(gl.TEXTURE_2D, filter, gl.NEAREST);
        for (const wrap of [gl.TEXTURE_WRAP_S, gl.TEXTURE_WRAP_T]) gl.texParameteri(gl.TEXTURE_2D, wrap, gl.CLAMP_TO_EDGE);
        return made;
    }

    function start() {
        const program = gl.createProgram();
        for (const [type, source] of [[gl.VERTEX_SHADER, VERTEX], [gl.FRAGMENT_SHADER, FRAGMENT]]) {
            const shader = gl.createShader(type);
            gl.shaderSource(shader, source);
            gl.compileShader(shader);
            gl.attachShader(program, shader);
        }
        gl.linkProgram(program);
        if (!gl.getProgramParameter(program, gl.LINK_STATUS)) return false;
        gl.useProgram(program);
        uniforms = Object.fromEntries(['box', 'side', 'frame', 'fade', 'texels', 'sheet', 'colours'].map(name => [name, gl.getUniformLocation(program, name)]));
        gl.bindBuffer(gl.ARRAY_BUFFER, gl.createBuffer());
        gl.bufferData(gl.ARRAY_BUFFER, new Float32Array([0, 0, 1, 0, 0, 1, 1, 1]), gl.STATIC_DRAW);
        const corner = gl.getAttribLocation(program, 'corner');
        gl.enableVertexAttribArray(corner);
        gl.vertexAttribPointer(corner, 2, gl.FLOAT, false, 0, 0);
        gl.pixelStorei(gl.UNPACK_COLORSPACE_CONVERSION_WEBGL, gl.NONE);
        gl.pixelStorei(gl.UNPACK_PREMULTIPLY_ALPHA_WEBGL, false);
        gl.uniform1i(uniforms.sheet, 0);
        gl.uniform1i(uniforms.colours, 1);
        colours = texture(1);
        return true;
    }

    if (!start()) return null;
    return {
        moves: true,
        restart: start,
        make(bitmap) {
            const made = texture(0);
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RG8, gl.RG, gl.UNSIGNED_BYTE, bitmap);
            return made;
        },
        free: made => gl.deleteTexture(made),
        colour(before, after) {
            const rows = new Uint8Array(before.length * 2);
            rows.set(before);
            rows.set(after, before.length);
            gl.activeTexture(gl.TEXTURE1);
            gl.bindTexture(gl.TEXTURE_2D, colours);
            gl.texImage2D(gl.TEXTURE_2D, 0, gl.RGBA, NUMBERS, 4, 0, gl.RGBA, gl.UNSIGNED_BYTE, rows);
        },
        draw(items, side, frame, fade) {
            const { width, height } = canvas;
            gl.viewport(0, 0, width, height);
            gl.clearColor(0, 0, 0, 0);
            gl.clear(gl.COLOR_BUFFER_BIT);
            gl.uniform1f(uniforms.side, side);
            gl.uniform1f(uniforms.fade, fade);
            gl.uniform2i(uniforms.frame, frame % 2 * side, (frame >> 1) * side);
            gl.activeTexture(gl.TEXTURE0);
            for (const { made, left, top, right, bottom } of items) {
                gl.bindTexture(gl.TEXTURE_2D, made);
                gl.uniform2f(uniforms.texels, side / (right - left), side / (bottom - top));
                gl.uniform4f(uniforms.box, left / width * 2 - 1, 1 - top / height * 2, (right - left) / width * 2, -(bottom - top) / height * 2);
                gl.drawArrays(gl.TRIANGLE_STRIP, 0, 4);
            }
        },
        end() { gl.getExtension('WEBGL_lose_context')?.loseContext(); },
    };
}

/** Draws the first frame with a plain canvas. */
function painted(canvas, side) {
    const context = canvas.getContext('2d');
    if (!context) return null;
    const drawn = new Set();
    let rows = null;

    function colour(made) {
        made.canvas.getContext('2d').putImageData(new ImageData(coloured(made.pixels, made.width, side, rows), side, side), 0, 0);
    }

    return {
        moves: false,
        make(bitmap) {
            const sheet = document.createElement('canvas');
            [sheet.width, sheet.height] = [bitmap.width, side];
            const reader = sheet.getContext('2d', { willReadFrequently: true });
            reader.drawImage(bitmap, 0, 0);
            const made = { width: bitmap.width, pixels: reader.getImageData(0, 0, bitmap.width, side).data, canvas: document.createElement('canvas') };
            made.canvas.width = made.canvas.height = side;
            colour(made);
            drawn.add(made);
            return made;
        },
        free: made => drawn.delete(made),
        colour(_, after) {
            rows = after;
            for (const made of drawn) colour(made);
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
 * their side and frames, the palette to show, and where they go: the drawing unit (originX, originY) their corner 0, 0 is
 * at, the units a pixel of them takes (scaleX, scaleY), the units at the figure's corner (left, top), and the zoom.
 * The figure has data-pictured while the pictures in view are drawn. `Gone` is called on .NET when the game no longer has a
 * picture it listed: the list it then gives has another address for it.
 */
export function mount(canvas, dotNet) {
    const frame = canvas.closest('.map-frame'), figure = canvas.closest('.map-figure');
    const pictures = new Map();
    const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
    let state = null, painter = null, before = null, after = null, faded = 0, box = null, zoom = 0, asked = 0, timer = 0, told = null, over = false, lost = false;

    const still = () => motion.matches || document.documentElement.dataset.reduceMotion === 'on';
    const fade = now => still() ? 1 : Math.min(1, (now - faded) / FADE_MS);
    const soon = () => { if (!asked && !over) asked = requestAnimationFrame(draw); };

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
        if (holds) return;
        [box, zoom] = [now.box, state.zoom];
        const density = Math.min(2, window.devicePixelRatio || 1), width = Math.max(1, box.right - box.left), height = Math.max(1, box.bottom - box.top);
        canvas.style.left = box.left + 'px';
        canvas.style.top = box.top + 'px';
        canvas.style.width = width + 'px';
        canvas.style.height = height + 'px';
        [canvas.width, canvas.height] = [Math.round(width * density), Math.round(height * density)];
    }

    function draw() {
        asked = 0;
        if (!state || over || lost) return;
        const now = performance.now();
        cast();
        const across = canvas.width / (box.right - box.left), down = canvas.height / (box.bottom - box.top);
        const items = [];
        let waiting = false, failed = false;
        for (const entry of state.pictures) {
            const place = placed(state, entry);
            if (!overlaps(place, box)) continue;
            const picture = pictures.get(entry.address) ?? load(entry.address);
            picture.used = now;
            if (picture.bitmap) {
                picture.made = painter.make(picture.bitmap);
                picture.bitmap.close();
                picture.bitmap = null;
            }
            let { made } = picture;
            if (!made) {
                if (picture.failed) failed = true; else waiting = true;
                // Until a changed picture is here, the one it replaces stays.
                made = pictures.get(entry.before)?.made;
            }
            // Edges on whole pixels, worked out from where they are, so neighbours meet.
            if (made) items.push({
                made,
                left: Math.round((place.left - box.left) * across), top: Math.round((place.top - box.top) * down),
                right: Math.round((place.left + place.width - box.left) * across), bottom: Math.round((place.top + place.height - box.top) * down),
            });
        }
        const part = fade(now), moving = painter.moves && !still();
        painter.draw(items, state.side, moving ? Math.floor(now / FRAME_MS) % state.frames : 0, part);
        if (failed && !waiting) delete figure.dataset.pictured;
        else if (!waiting) figure.dataset.pictured = '';
        forget();
        if (part < 1) soon();
        else if (moving && state.frames > 1 && !timer) timer = setTimeout(() => { timer = 0; soon(); }, FRAME_MS - now % FRAME_MS);
    }

    /** Drops the pictures longest out of view. */
    function forget() {
        const listed = new Set(state.pictures.flatMap(entry => [entry.address, entry.before]));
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
        const rows = paletteRows(next.palette), another = state?.set !== next.set;
        if (!after || another || rows.some((value, i) => value !== after[i])) {
            const now = performance.now();
            before = after && !another ? between(before, after, fade(now)) : rows;
            [after, faded] = [rows, before === rows ? -FADE_MS : now];
            painter.colour(before, after);
        }
        const shown = another ? new Map() : new Map(state.pictures.map(entry => [`${entry.x},${entry.y}`, pictures.get(entry.address)?.made ? entry.address : entry.before]));
        if (next.pictures !== state?.pictures) {
            for (const entry of next.pictures) {
                entry.before = shown.get(`${entry.x},${entry.y}`);
                // A new list gives the game another chance to serve what it had lost.
                const picture = pictures.get(entry.address);
                if (picture?.failed && picture.tries < TRIES) fetchInto(entry.address, picture);
            }
        }
        state = next;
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
        painter.colour(before, after);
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
