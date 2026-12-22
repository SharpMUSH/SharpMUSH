import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// Fallback glyphs kept on the terminal's grid (glyph-cells.js): the cell counts and which characters get a cell.
const root = new URL('../../SharpMUSH.Client/wwwroot/', import.meta.url);

function cellsModule() {
    const window = {};
    vm.runInNewContext(readFileSync(new URL('js/glyph-cells.js', root), 'utf8'), { window, Intl });
    return window.SharpMUSH.glyphCells;
}

test('a character takes the cells the server counts for it', () => {
    const { cells } = cellsModule();
    assert.equal(cells('a'), 1);
    assert.equal(cells('▲'), 1);
    assert.equal(cells('⇒'), 1);
    assert.equal(cells('⛰'), 1);
    assert.equal(cells('🌲'), 2);
    assert.equal(cells('漢'), 2);
    assert.equal(cells('e\u0301'), 1);
    assert.equal(cells('👩\u200D👩\u200D👧'), 2);
});

test('only a character drawn off its cells is put in a cell', () => {
    const { cells, drifting } = cellsModule();
    const widths = { '▲': 10, '⇒': 10.3, '⛰': 14.4, '🌲': 21.3 };
    const parts = drifting('a▲⇒⛰🌲b', cells, (c) => widths[c], 10);
    assert.deepEqual(JSON.parse(JSON.stringify(parts.map((p) => typeof p === 'string' ? p : `${p.text}:${p.cells}`))), ['a▲', '⇒:1', '⛰:1', '🌲:2', 'b']);
    assert.ok(parts[1].scale < 1, 'a glyph wider than its cell is scaled to fit');
    assert.ok(parts[2].scale < 1, 'so is a text-presentation emoji drawn wide');
    assert.equal(drifting('★', cells, () => 8, 10)[0].scale, 1, 'one narrower than its cell is centred, not stretched');
    assert.equal(drifting('plain ▲ text', cells, () => 10, 10), null);
});
