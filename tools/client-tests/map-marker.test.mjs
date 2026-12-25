import { beforeEach, test } from 'node:test';
import assert from 'node:assert/strict';
import { marker } from '../../SharpMUSH.Client/wwwroot/js/map/marker.js';

// js/map/marker.js: the crystal or the reader's own picture, how large it is, and what shows while motion is reduced.

let reduced, listeners, observers, broken;

beforeEach(() => {
    [reduced, listeners, observers, broken] = [false, new Set(), new Set(), new Set()];
    globalThis.window = { matchMedia: () => ({ get matches() { return reduced; }, addEventListener: (_, call) => listeners.add(call), removeEventListener: (_, call) => listeners.delete(call) }) };
    globalThis.document = {
        documentElement: { dataset: {} },
        createElement: () => ({ canvas: true, style: {}, getContext: () => ({ drawImage() {} }) }),
    };
    globalThis.MutationObserver = class { constructor(call) { this.call = call; } observe() { observers.add(this.call); } disconnect() { observers.delete(this.call); } };
    globalThis.Image = class {
        style = {}; naturalWidth = 200; naturalHeight = 100;
        async decode() { if (broken.has(this.src)) throw new Error('no image'); }
    };
});

const settled = () => new Promise(done => setImmediate(done));
const place = () => ({ dataset: {}, children: [], replaceChildren(...children) { this.children = children; } });
const own = more => ({ picture: 'x', address: '/me.gif', still: null, size: 1, width: 0, height: 0, smooth: true, ...more });

async function shown(chosen, pixels = 64) {
    const element = place(), made = marker(element);
    made.show(chosen, pixels);
    await settled();
    return { element, made, picture: element.children[0] };
}

test('with nothing chosen the crystal turns, in whole pixels, its foot below the point it marks', async () => {
    const { element, picture, made } = await shown(null);

    assert.equal(element.dataset.shown, 'crystal');
    assert.match(picture.src, /crystal\.webp$/);
    assert.deepEqual([picture.style.width, picture.style.height, picture.style.left, picture.style.top], ['48px', '84px', '-24px', '-70px']);
    assert.equal(made.top, 70);
});

test('the marker stops growing and shrinking with the map', async () => {
    for (const [pixels, width] of [[8, '36px'], [48, '36px'], [64, '48px'], [400, '48px']]) {
        assert.equal((await shown(null, pixels)).picture.style.width, width, `${pixels} pixels a place`);
    }
});

test('the longer side of an image is as long as the crystal is tall, times its size', async () => {
    const { picture } = await shown(own({ size: 2 }));

    assert.deepEqual([picture.src, picture.style.width, picture.style.height, picture.style.imageRendering], ['/me.gif', '168px', '84px', 'auto']);
});

test('a large tile picture is made smaller and a small one is not made larger', async () => {
    assert.equal((await shown(own({ width: 4, height: 2 }))).picture.style.width, '84px');
    assert.equal((await shown(own({ width: 0.5, height: 1 }))).picture.style.width, '32px');
});

test('an image that cannot be read shows the crystal', async () => {
    broken.add('/me.gif');
    assert.equal((await shown(own())).element.dataset.shown, 'crystal');
});

test('while motion is reduced the first frame shows, and the change is followed', async () => {
    const { element, made } = await shown(own({ still: '/still.webp' }));
    assert.equal(element.children[0].src, '/me.gif');

    document.documentElement.dataset.reduceMotion = 'on';
    observers.forEach(call => call());
    await settled();
    assert.equal(element.children[0].src, '/still.webp');

    made.show(own(), 64);
    await settled();
    made.show(own({ address: '/other.gif' }), 64);
    await settled();
    assert.equal(element.children[0].canvas, true, 'an image of the reader\'s own is drawn once on a canvas');
});

test('a released marker leaves nothing behind', async () => {
    const { element, made } = await shown(null);
    made.show(own(), 64);
    made.release();
    await settled();

    assert.deepEqual([element.children.length, listeners.size, observers.size], [0, 0, 0]);
});
