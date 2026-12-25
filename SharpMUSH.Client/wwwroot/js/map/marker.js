// The marker that shows a reader their own room on a map: the turning crystal, or the picture they chose (MapMarkerDto).

/** The crystal: 24 by 42 pixels, 48 frames, a turn in four seconds. The middle of its ring is 7 pixels above its foot. */
const CRYSTAL = {
    address: new URL('../../images/map/crystal.webp', import.meta.url).href, still: new URL('../../images/map/crystal-still.webp', import.meta.url).href,
    width: 24 / 32, height: 42 / 32, foot: 7 / 32, step: 16,
};

/** The least and the most pixels a place counts for, so that the marker can be seen on a small map and hides little on a large one. */
const LEAST = 48, MOST = 64;

/** How many places the longer side of an image takes, which is the height of the crystal. A tile set's picture that is larger, such as a castle, is made this size. */
const LONGEST = CRYSTAL.height;

/** The first frame of an image, on a canvas. Nothing says whether an image of the reader's own moves, and a canvas does not. */
function firstFrame(image) {
    const canvas = document.createElement('canvas');
    Object.assign(canvas, { width: image.naturalWidth, height: image.naturalHeight });
    canvas.getContext('2d').drawImage(image, 0, 0);
    return canvas;
}

/**
 * Shows a marker in `element`, which has no size of its own and stands where the marker's foot is. `show` takes what the
 * reader chose, or null for the crystal, and how many pixels a place takes on the screen. An image that cannot be read
 * shows the crystal instead. While motion is reduced only the first frame shows. `ready` is called when the picture shows.
 */
export function marker(element, ready) {
    const motion = window.matchMedia('(prefers-reduced-motion: reduce)');
    const still = () => motion.matches || document.documentElement.dataset.reduceMotion === 'on';
    let given = null, place = LEAST, size = 1, shown = null, asked = 0;

    function lay() {
        if (!shown) return;
        const { picture, look } = shown, each = Math.min(MOST, Math.max(LEAST, place)) * size;
        const unit = look.step ? Math.max(look.step, Math.round(each / look.step) * look.step) : each;
        const [w, h] = [look.width * unit, look.height * unit], foot = (look.foot ?? 0) * unit;
        Object.assign(picture.style, { position: 'absolute', left: `${-w / 2}px`, top: `${foot - h}px`, width: `${w}px`, height: `${h}px`, maxWidth: 'none', imageRendering: look.smooth ? 'auto' : 'pixelated' });
        shown.top = h - foot;
    }

    async function read(look) {
        const turn = ++asked, quiet = still(), image = new Image();
        image.alt = '';
        image.src = quiet && look.still ? look.still : look.address;
        try {
            await image.decode();
        } catch {
            if (turn === asked && look !== CRYSTAL) await read(CRYSTAL);
            return;
        }
        if (turn !== asked) return;
        const picture = quiet && !look.still ? firstFrame(image) : image;
        const [w, h] = look.width ? [look.width, look.height] : [image.naturalWidth || 1, image.naturalHeight || 1];
        const longest = LONGEST / Math.max(w, h), fit = look.width ? Math.min(1, longest) : longest;
        shown = { picture, top: 0, look: { ...look, width: w * fit, height: h * fit } };
        lay();
        element.replaceChildren(picture);
        element.dataset.shown = look === CRYSTAL ? 'crystal' : 'own';
        ready?.();
    }

    const again = () => read(given?.address ? given : CRYSTAL);
    motion.addEventListener('change', again);
    const setting = new MutationObserver(again);
    setting.observe(document.documentElement, { attributes: true, attributeFilter: ['data-reduce-motion'] });

    return {
        show(chosen, pixels) {
            const same = asked > 0 && (chosen?.address ?? null) === (given?.address ?? null);
            [given, place, size] = [chosen, pixels, chosen?.size ?? 1];
            if (same) lay();
            else again();
        },
        /** How far above its foot it reaches, in pixels. */
        get top() { return shown?.top ?? 0; },
        release() {
            asked = -1;
            motion.removeEventListener('change', again);
            setting.disconnect();
            element.replaceChildren();
        },
    };
}
