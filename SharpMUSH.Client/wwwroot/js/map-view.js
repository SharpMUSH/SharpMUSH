// What a plugin's view of the World map (the engine/map-view slot) needs to draw a map's tile pictures itself, in WebGL 2.
// The page gives a view this module's address and the pictures: see IMapPicturesHost.
//
// A picture is not in its colours yet: they depend on the palette, on its frame and on the lamps. dyer() puts them into plain
// textures, small copies and all, which a view then lays on whatever it likes. The light over them is map-light.js's, and the
// layers, a level's own light, fog, darkness, weather and creatures, are map-layers.js's and map-weather.js's.

export { between, paletteRows } from './map-pictures.js';
export { dyer } from './map-dye.js';
export { AIR, AIR_UNIFORMS, compile, drifts, lightBetween, lightOf, setAir, stage, unlit } from './map-light.js';
export { Flock, LAYER_UNIFORMS, LAYERS, fields, flashes, laid, stirs } from './map-layers.js';
export { lightning, weathers } from './map-weather.js';

/** How long a frame of moving pictures is shown, in milliseconds: one of pixel art, and one of a smooth set, each melting into the next. */
export const FRAME_MS = 345, MELT_MS = 700;
