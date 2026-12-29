// What a plugin's view of the World map (the engine/map-view slot) needs to draw a map's tile pictures itself, in WebGL 2.
// The page gives a view this module's address and the pictures: see IMapPicturesHost.
//
// A picture is not in its colours yet: they depend on the palette, on its frame and on the lamps. dyer() puts them into plain
// textures, small copies and all, which a view then lays on whatever it likes. The light over them is air.js's and stage.js's,
// and the effects over a level are effects.js's.

export { AIR, drifts, lightBetween, lightOf, seen, setAir, unlit } from './air.js';
export { dyer } from './dye.js';
export { Flock } from './flock.js';
export { program } from './gl.js';
export { marker } from './marker.js';
export { EFFECTS, bare, falls, fields, flashes, laid, reaches, sighted, stirs } from './effects.js';
export { lightning } from './lightning.js';
export { between, paletteRows } from './palette.js';
export { particles, strewn } from './particles.js';
export { sight } from './sight.js';
export { stage } from './stage.js';

/** How long a frame of moving pictures is shown, in milliseconds: one of pixel art, and one of a smooth set, each melting into the next. */
export const FRAME_MS = 345, MELT_MS = 700;
