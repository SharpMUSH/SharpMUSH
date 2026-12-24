// A palette's colours as rows of bytes, and what the pictures' own numbers or colours become in them.

/** How many colours a page of a palette of numbers has. */
export const NUMBERS = 256;
/** The steps of blue, of green and of red a smooth set's palette has colours for, and the least alpha of a pixel that is drawn. */
export const STEPS = 9, DRAWN = 128;

const GRADES = STEPS ** 3;

/**
 * A palette's two rows, dark then lit, as red, green, blue and 255 for each number; 0 is see-through. The two rows of each of
 * its other pages follow, in order of page. A smooth set's rows start at its first colour, and it has no other pages.
 */
export function paletteRows(palette, smooth = false) {
    const count = smooth ? GRADES : NUMBERS, skipped = smooth ? 1 : 0;
    const pages = smooth ? [] : palette.pages ?? [];
    const rows = new Uint8Array(count * 2 * 4 * Math.max(1, ...pages.map(({ page }) => page + 1)));
    for (const { page, colours: dark, lit } of [{ ...palette, page: 0 }, ...pages]) {
        [dark, lit ?? dark].forEach((colours, row) => {
            for (let i = 1; i * 6 < colours.length && i - skipped < count; i++) {
                const colour = parseInt(colours.slice(i * 6, i * 6 + 6), 16), at = ((page * 2 + row) * count + i - skipped) * 4;
                rows[at] = colour >> 16; rows[at + 1] = colour >> 8 & 255; rows[at + 2] = colour & 255; rows[at + 3] = 255;
            }
        });
    }
    return rows;
}

/** The rows part of the way from one palette to another. A colour that only one of them has is that one's all the way. */
export function between(from, to, part) {
    const rows = new Uint8Array(Math.max(from.length, to.length));
    for (let i = 0; i < rows.length; i++) {
        const had = from[i | 3], has = to[i | 3];
        rows[i] = !had ? to[i] : !has ? from[i] : Math.round(from[i] + (to[i] - from[i]) * part);
    }
    return rows;
}

/** Whether two palettes' rows hold the same colours. */
export const alike = (one, other) => one.length === other.length && one.every((value, i) => value === other[i]);

/** Two palettes of numbers for a shader to look up: for each page, the first's dark and lit rows and then the second's. */
export function stacked(before, after) {
    const page = NUMBERS * 2 * 4, [first, second] = [between(before, after, 0), between(before, after, 1)];
    const rows = new Uint8Array(first.length * 2);
    for (let at = 0; at < first.length; at += page) {
        rows.set(first.subarray(at, at + page), at * 2);
        rows.set(second.subarray(at, at + page), at * 2 + page);
    }
    return rows;
}

/** A smooth picture's colour in one of a palette's rows, blended from the evenly spread colours around it. */
export function graded(red, green, blue, rows, row) {
    const at = [red, green, blue].map(part => part * (STEPS - 1) / 255), first = at.map(part => Math.min(STEPS - 2, Math.floor(part)));
    const sum = [0, 0, 0];
    for (let corner = 0; corner < 8; corner++) {
        let weight = 1, number = 0;
        for (let c = 0; c < 3; c++) {
            const next = corner >> c & 1, part = at[c] - first[c];
            weight *= next ? part : 1 - part;
            number = number * STEPS + first[c] + next;
        }
        for (let c = 0; c < 3; c++) sum[c] += weight * rows[(row * GRADES + number) * 4 + c];
    }
    return sum;
}

/** The first frame of a sheet's pixels in a palette's colours, for a browser that draws it without WebGL. */
export function coloured(pixels, width, side, rows, smooth = false) {
    const out = new Uint8ClampedArray(side * side * 4);
    for (let y = 0; y < side; y++) {
        for (let x = 0; x < side; x++) {
            const from = (y * width + x) * 4, to = (y * side + x) * 4;
            if (smooth) {
                if (pixels[from + 3] < DRAWN) continue;
                const given = [pixels[from], pixels[from + 1], pixels[from + 2]], light = (255 - pixels[from + 3]) / 100;
                const dark = graded(...given, rows, 0), lit = light > 0 ? graded(...given, rows, 1) : dark;
                for (let c = 0; c < 3; c++) out[to + c] = dark[c] * (1 - light) + lit[c] * light;
                out[to + 3] = 255;
                continue;
            }
            const number = pixels[from], light = Math.min(4, pixels[from + 1]) / 4;
            if (number === 0) continue;
            const at = (pixels[from + 2] * 2 * NUMBERS + number) * 4;
            for (let c = 0; c < 3; c++) out[to + c] = rows[at + c] * (1 - light) + rows[at + NUMBERS * 4 + c] * light;
            out[to + 3] = 255;
        }
    }
    return out;
}
