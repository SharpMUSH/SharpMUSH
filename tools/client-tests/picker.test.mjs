import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// picker.js: the arrow keys move between tiles as they are laid out, and a tile's actions run from the keys they name.
const source = readFileSync(new URL('../../SharpMUSH.Client/wwwroot/js/picker.js', import.meta.url), 'utf8');
const window = {};
vm.runInNewContext(source, { window });
const { step, actionFor } = window.SharpMUSH.Picker;

// Two rows of three, then a row of one under the middle: a section with fewer tiles.
const boxes = [
    { left: 0, top: 0 }, { left: 100, top: 0 }, { left: 200, top: 0 },
    { left: 0, top: 50 }, { left: 100, top: 50 }, { left: 200, top: 50 },
    { left: 0, top: 120 },
];

test('left and right walk the tiles in reading order, and stop at the ends', () => {
    assert.equal(step(boxes, 1, 'ArrowRight'), 2);
    assert.equal(step(boxes, 2, 'ArrowRight'), 3);
    assert.equal(step(boxes, 6, 'ArrowRight'), -1);
    assert.equal(step(boxes, 0, 'ArrowLeft'), -1);
    assert.equal(step(boxes, 3, 'ArrowLeft'), 2);
});

test('up and down go to the nearest row, to the tile nearest the same column', () => {
    assert.equal(step(boxes, 1, 'ArrowDown'), 4);
    assert.equal(step(boxes, 5, 'ArrowDown'), 6, 'the next section has one tile: it is the nearest');
    assert.equal(step(boxes, 6, 'ArrowUp'), 3);
    assert.equal(step(boxes, 2, 'ArrowUp'), -1);
    assert.equal(step(boxes, 6, 'ArrowDown'), -1);
});

test('Home and End go to the first and the last tile; other keys move nowhere', () => {
    assert.equal(step(boxes, 4, 'Home'), 0);
    assert.equal(step(boxes, 0, 'End'), 6);
    assert.equal(step(boxes, 4, 'Enter'), -1);
    assert.equal(step([], 0, 'Home'), -1);
});

test('a tile action runs from the key it names, Space included, without case', () => {
    const play = { getAttribute: () => ' ' };
    const star = { getAttribute: () => 'f' };
    const tile = { querySelectorAll: () => [play, star] };
    assert.equal(actionFor(tile, ' '), play);
    assert.equal(actionFor(tile, 'Spacebar'), play);
    assert.equal(actionFor(tile, 'F'), star);
    assert.equal(actionFor(tile, 'g'), null);
    assert.equal(actionFor(null, ' '), null);
});

// A root holding tiles that can be removed: just enough DOM for keep.
function board(count) {
    const doc = { activeElement: null };
    const made = Array.from({ length: count }, (_, i) => ({
        name: `t${i}`, tabIndex: -1, matches: () => true, focus() { doc.activeElement = this; }
    }));
    const root = {
        ownerDocument: doc, list: made.slice(),
        querySelectorAll() { return this.list; },
        contains(el) { return this.list.includes(el); }
    };
    return { root, doc, made };
}

test('after the tiles change, one stays in the Tab order and a lost focus comes back to the same place', () => {
    const { keep } = window.SharpMUSH.Picker;
    const { root, doc, made } = board(4);
    made[2].focus();
    made[2].tabIndex = 0;
    root.__focused = made[2];
    root.__focusedAt = 2;

    root.list = [made[0], made[1], made[3]];
    doc.activeElement = { name: 'body' };
    keep(root);

    assert.equal(doc.activeElement, made[3], 'the tile now standing where the removed one stood takes the focus');
    assert.deepEqual(root.list.map(t => t.tabIndex), [-1, -1, 0]);
});

test('keep leaves the focus alone when it is still in the picker', () => {
    const { keep } = window.SharpMUSH.Picker;
    const { root, doc, made } = board(3);
    made[0].tabIndex = 0;
    root.__focused = made[1];
    root.__focusedAt = 1;
    root.list = [made[0], made[2]];
    doc.activeElement = made[0];
    keep(root);
    assert.equal(doc.activeElement, made[0]);
    assert.deepEqual(root.list.map(t => t.tabIndex), [0, -1]);
});
