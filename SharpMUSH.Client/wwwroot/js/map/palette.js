// A palette's colours as rows of bytes, and what the pictures' own numbers or colours become in them.

/** How many colours a palette of numbers has. */
export const NUMBERS = 256;
/** The steps of blue, of green and of red a smooth set's palette has colours for, and the least alpha of a pixel that is drawn. */
export const STEPS = 9, DRAWN = 128;

const GRADES = STEPS ** 3;

/**
 * A palette's two rows, dark then lit, as red, green, blue and 255 for each number; 0 is see-through. A smooth set's rows
 * start at its first colour.
 */
export function paletteRows(palette, smooth = false) {
    const count = smooth ? GRADES : NUMBERS, skipped = smooth ? 1 : 0;
    const rows = new Uint8Array(count * 2 * 4);
    [palette.colours, palette.lit ?? palette.colours].forEach((colours, row) => {
        for (let i = 1; i * 6 < colours.length && i - skipped < count; i++) {
            const colour = parseInt(colours.slice(i * 6, i * 6 + 6), 16), at = (row * count + i - skipped) * 4;
            rows[at] = colour >> 16; rows[at + 1] = colour >> 8 & 255; rows[at + 2] = colour & 255; rows[at + 3] = 255;
        }
    });
    return rows;
}

/** The rows part of the way from one palette to another. */
export const between = (from, to, part) => from.map((value, i) => Math.round(value + (to[i] - value) * part));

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
            for (let c = 0; c < 3; c++) out[to + c] = rows[number * 4 + c] * (1 - light) + rows[(NUMBERS + number) * 4 + c] * light;
            out[to + 3] = 255;
        }
    }
    return out;
}
