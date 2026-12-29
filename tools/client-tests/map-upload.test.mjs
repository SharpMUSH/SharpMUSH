// How a map's pictures are kept in graphics memory (js/map/gl.js, upload).
import assert from 'node:assert/strict';
import test from 'node:test';
import { upload } from '../../SharpMUSH.Client/wwwroot/js/map/gl.js';

const kept = how => {
    let format = null;
    const gl = { RGBA8: 'RGBA8', RGBA: 'RGBA', RG8: 'RG8', RG: 'RG', texImage2D: (_kind, _level, stored, given) => { format = [stored, given]; } };
    upload(gl, {}, how);
    return format;
};

test('a picture of numbers whose palette has one page is kept as red and green', () => {
    assert.deepEqual(kept({ smooth: false, pages: [] }), ['RG8', 'RG']);
    assert.deepEqual(kept({ smooth: false, pages: undefined }), ['RG8', 'RG']);
});

test('a picture of numbers from other pages keeps its blue, which says which page', () => {
    assert.deepEqual(kept({ smooth: false, pages: [{ page: 3, colours: '' }] }), ['RGBA8', 'RGBA']);
});

test('a smooth picture keeps all of its colours', () => {
    assert.deepEqual(kept({ smooth: true, pages: [] }), ['RGBA8', 'RGBA']);
});
