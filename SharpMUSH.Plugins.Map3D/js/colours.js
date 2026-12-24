// The one colour a room's picture is remembered by.

import { clamp } from './geometry.js';

/**
 * The colour a picture is remembered by, as a CSS colour of middling lightness: the hue most of its colour is of, by how
 * much of the picture has it and how strongly. `pixels` are red, green, blue and alpha, 0 to 255. Null for a grey one.
 */
export function pictureColour(pixels) {
	const HUES = 36, bins = Array.from({ length: HUES }, () => [0, 0, 0]);
	const linear = part => (part /= 255) <= 0.04045 ? part / 12.92 : ((part + 0.055) / 1.055) ** 2.4;
	let coloured = 0, whole = 0;
	for (let i = 0; i < pixels.length; i += 4) {
		if (pixels[i + 3] < 128) continue;
		whole++;
		const [r, g, b] = [linear(pixels[i]), linear(pixels[i + 1]), linear(pixels[i + 2])];
		// To Oklab, where the same step looks as large in every hue.
		const [l, m, s] = [
			Math.cbrt(0.4122214708 * r + 0.5363325363 * g + 0.0514459929 * b),
			Math.cbrt(0.2119034982 * r + 0.6806995451 * g + 0.1073969566 * b),
			Math.cbrt(0.0883024619 * r + 0.2817188376 * g + 0.6299787005 * b)];
		const [x, y] = [1.9779984951 * l - 2.4285922050 * m + 0.4505937099 * s, 0.0259040371 * l + 0.7827717662 * m - 0.8086757660 * s];
		const chroma = Math.hypot(x, y);
		if (chroma < 0.035) continue;
		coloured++;
		const bin = bins[Math.floor((Math.atan2(y, x) / (2 * Math.PI) + 1) * HUES) % HUES];
		bin[0] += chroma; bin[1] += x * chroma; bin[2] += y * chroma;
	}
	if (coloured < Math.max(1, 0.04 * whole)) return null;
	// A colour lies across neighbouring hues, so each counts with the two beside it.
	const sums = bins.map((_, i) => [0, 1, 2].map(part => bins[(i + HUES - 1) % HUES][part] + bins[i][part] + bins[(i + 1) % HUES][part]));
	const [weight, x, y] = sums.reduce((best, sum) => sum[0] > best[0] ? sum : best);
	const hue = (Math.atan2(y, x) * 180 / Math.PI + 360) % 360;
	return `oklch(0.65 ${clamp(Math.hypot(x, y) / weight, 0.07, 0.15).toFixed(3)} ${hue.toFixed(1)})`;
}

/** The colour of the picture at an address, or null: read small, and only when its server lets a drawing read it. */
export async function colourOf(url) {
	const image = Object.assign(new Image(), { crossOrigin: 'anonymous', referrerPolicy: 'no-referrer', src: url }), side = 48;
	try {
		await image.decode();
		const pen = Object.assign(document.createElement('canvas'), { width: side, height: side }).getContext('2d', { willReadFrequently: true });
		pen.drawImage(image, 0, 0, side, side);
		return pictureColour(pen.getImageData(0, 0, side, side).data);
	} catch {
		return null;
	}
}
