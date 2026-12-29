// The World map's pictures (MapPictures.razor): a canvas behind the map's drawing, over the part of it in view.
//
// A picture holds palette numbers, not colours: red is a pixel's number, green how much lamp light reaches it, 0 to 4, and
// its frames stand two to a row. The colours are looked up as it is drawn, so water moves and evening falls without another
// picture. Each pixel of a tile keeps a sharp edge at any zoom. The palette's light (air.js, stage.js) and the level's
// effects (effects.js) go over them. Without WebGL the first frame is coloured once and stands still,
// with nothing over it.
//
// A smooth set's pictures hold colours, with the lamp light in what is missing from their alpha, and a palette holds what
// evenly spread colours become: each colour is graded by those around it. Their frames melt into each other.

import { AIR_MS, drifts, lightBetween, lightOf, seen, unlit } from './air.js';
import { Flock } from './flock.js';
import { flashes, laid, sighted } from './effects.js';
import { lightning } from './lightning.js';
import { meets, painted, shaded } from './painter.js';
import { alike, between, paletteRows } from './palette.js';
import { strewn } from './particles.js';
import { sight } from './sight.js';

const FRAME_MS = 345;
// A smooth set's frames each melt into the next over this long, in steps this far apart.
const MELT_MS = 700, SMOOTH_MS = 70;
const FADE_MS = 900;
// How far past the view the canvas reaches, in CSS pixels: a short scroll shows what is already drawn.
const MARGIN = 200;
// The most pictures kept once out of view, for scrolling back.
const KEPT = 48;
const TRIES = 3;
// How often what is in the air moves on, over pixel art and over a smooth set.
const FLY_MS = 60, GLIDE_MS = 33;
// How often the land is drawn again while lightning lights it.
const FLASH_MS = 40;

/** The part of a figure a canvas covers: what the frame shows of it and a margin, in the figure's pixels. */
export function cover(frame, figure, margin = MARGIN) {
    // A small map has half a frame of empty space on every side of its figure.
    const mini = frame.dataset?.mini !== undefined;
    const offset = mini ? frame.clientWidth / 2 : Math.max(0, (frame.clientWidth - figure.offsetWidth) / 2);
    const left = Math.max(0, frame.scrollLeft - offset), top = Math.max(0, frame.scrollTop - (mini ? frame.clientHeight / 2 : 0));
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
 * Draws a map's pictures on a canvas in its figure. `update` takes what to draw: the pictures ({ x, y, address }) with
 * their side and frames, the size of a tile in them and whether they are smooth, the palette to show, and where they go: the drawing unit (originX, originY) their corner 0, 0 is
 * at, the units a pixel of them takes (scaleX, scaleY), the units at the figure's corner (left, top), and the zoom; and
 * `effects`, the level's (MapEffectsDto) or null.
 * The figure has data-pictured while the pictures in view are drawn, and the frame data-loading (data-loading-under for a floor
 * under it) while some of them are on their way. `Gone` is called on .NET when the game no longer has a
 * picture it listed: the list it then gives has another address for it.
 * It draws only while the map is in sight, and moves only what is in view.
 * With `under` they are of a floor seen through the one on show, which data-pictured is not about.
 */
export function mount(canvas, dotNet, under = false) {
    const frame = canvas.closest('.map-frame'), figure = canvas.closest('.map-figure');
    const pictures = new Map();
    const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
    let state = null, painter = null, before = null, after = null, faded = 0, box = null, zoom = 0, asked = 0, timer = 0, told = null, over = false, lost = false;
    let lightBefore = null, lightAfter = null, last = null;
    // What lies over the land, what flies over it and the sheet that is cut from; whether the land is to be drawn again, and else when.
    let laidOver = null, flock = null, sheet = null, dirty = true, due = Infinity, shownLight = null, shownPart = 1;
    // What the frame shows of the map, as survey() finds it. It stays so until the land is drawn again.
    let inView = null;

    const loading = under ? 'loadingUnder' : 'loading';

    const still = () => motion.matches || document.documentElement.dataset.reduceMotion === 'on';
    const fade = now => still() ? 1 : Math.min(1, (now - faded) / FADE_MS);
    const ask = () => { if (!asked && !over && watch.seen) asked = requestAnimationFrame(draw); };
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

    /**
     * What the frame shows: the part of the map, in tiles, and where a creature and its shadow come on the canvas; `clip`, that part of
     * the canvas; whether there is any `land` in it; and which effects are (sighted).
     */
    function survey(across, down) {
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
        const east = (originX - left) * zoomed - box.left, south = (originY - top) * zoomed - box.top, reach = Math.max(x1 - x0, y1 - y0);
        // Height is drawn as a way north.
        const shows = (x, y, around, up) => x + around > 16 * x0 && x - around < 16 * x1 && y + around > 16 * y0 && y - around - up < 16 * y1;
        return {
            view: { left: x0, top: y0, right: x1, bottom: y1 },
            clip: {
                left: Math.max(0, Math.floor((view.left - box.left) * across)), top: Math.max(0, Math.floor((view.top - box.top) * down)),
                right: Math.min(canvas.width, Math.ceil((view.right - box.left) * across)), bottom: Math.min(canvas.height, Math.ceil((view.bottom - box.top) * down)),
            },
            land: state.pictures.some(entry => overlaps(placed(state, entry), view)),
            seen: sighted(laidOver, shows, strewn(reach)),
            air: {
                view: [2 * wide / canvas.width, 0, 0, 0, 0, 2 * high / canvas.height, 0, 0, 0, -2 * high / canvas.height, 0, 0, 2 * east * across / canvas.width - 1, 1 - 2 * south * down / canvas.height, 0, 1],
                scale: wide, middle: [(x0 + x1) / 2, (y0 + y1) / 2 + 3], reach,
            },
            put: one => ({
                ...one, box: at(whole(one.x), whole(one.y - one.height), one.cut[2], one.cut[3]),
                under: one.shadow ? at(whole(one.x), whole(one.y), one.cut[2] * 0.8, one.cut[3] * 0.45) : null,
            }),
        };
    }

    function draw() {
        asked = 0;
        if (!state || over || lost || !watch.seen) return;
        const now = performance.now(), recast = cast(), across = canvas.width / (box.right - box.left), down = canvas.height / (box.bottom - box.top);
        const whole = dirty || recast;
        if (whole) inView = survey(across, down);
        const { view, clip, seen, air, put } = inView, moving = painter.moves && !still() && inView.land;
        const crossed = moving && flock !== null && sheet?.ready === true, rains = moving && seen.falls, flies = crossed || rains;
        const laidDown = (whole || now >= due) && land(now, across, down, moving, flies, whole);
        let wait = due - now;
        if (flies || laidDown) {
            const creatures = crossed ? flock.step(now, view).map(put) : [];
            painter.fly(creatures, state, shownPart, shownLight, now, rains ? { made: laidOver, at: { ...air, seen } } : null, clip);
            if (flies) wait = Math.min(wait, rains ? GLIDE_MS : creatures.length > 0 ? (state.smooth ? GLIDE_MS : FLY_MS) : Math.max(FLY_MS, flock.next - now));
        }
        clearTimeout(timer);
        if (wait < Infinity) timer = setTimeout(ask, Math.max(0, wait));
    }

    /**
     * Draws the land; `flies` when something is to go over it. When only time has passed since the last one it is not drawn `whole`: just
     * the part in view. Gives whether it is still to be put on the canvas, by the painter's fly().
     */
    function land(now, across, down, moving, flies, whole) {
        dirty = false;
        const items = [], former = [];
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
                former.push(item(picture.made, entry, last.size, place));
            }
        } else last = null;
        const part = fade(now), light = lightBetween(lightBefore, lightAfter, part);
        const airy = drifts(light) || inView.seen.stirs, flows = [...former, ...items].some(one => one.made.frames > 1 && meets(one, inView.clip));
        const kept = moving && (flies || airy || flows || flashes(laidOver));
        painter.draw([...former, ...items], state, moving ? now / (state.smooth ? MELT_MS : FRAME_MS) % state.frames : 0, part, light, moving ? now : 0, laidOver, kept, whole ? null : inView.clip);
        [shownLight, shownPart] = [light, part];
        if (waiting) frame.dataset[loading] = '';
        else delete frame.dataset[loading];
        if (under) { /* The level on show says whether the map is drawn plain. */ }
        else if (failed && !waiting) delete figure.dataset.pictured;
        else if (!waiting) figure.dataset.pictured = '';
        forget();
        if (part < 1) soon();
        const step = state.smooth ? SMOOTH_MS : airy ? AIR_MS : FRAME_MS;
        due = moving && (flows || airy) ? now + step - now % step : Infinity;
        if (moving && flashes(laidOver)) due = Math.min(due, Math.max(now + FLASH_MS, lightning(now).next));
        return kept;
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
        const palette = seen(next.palette), rows = paletteRows(palette, next.smooth), light = lightOf(palette), another = state?.set !== next.set;
        if (!after || another || !alike(rows, after) || JSON.stringify(light) !== JSON.stringify(lightAfter)) {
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
        if (next.effects !== state?.effects || next.size !== state?.size) {
            const { effects } = next;
            laidOver = effects && !unlit() ? laid(effects, { across: 16 / next.size, down: 16 / next.size }) : null;
            flock = laidOver?.flocks.length ? Flock.over(laidOver.flocks, flock) : null;
        }
        const cutFrom = laidOver?.flocks[0]?.sheet ?? null, dyed = state?.smooth === next.smooth;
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

    const watch = sight(frame, ask);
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
            watch.end();
            sizes.disconnect();
            setting.disconnect();
            frame.removeEventListener('scroll', soon);
            motion.removeEventListener('change', soon);
            canvas.removeEventListener('webglcontextlost', onLost);
            canvas.removeEventListener('webglcontextrestored', onRestored);
            if (!under) delete figure.dataset.pictured;
            delete frame.dataset[loading];
            for (const picture of pictures.values()) picture.bitmap?.close();
            pictures.clear();
            painter?.end();
        },
    };
}
