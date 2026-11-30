import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// sharp-code.js: the ```sharp blocks of a page the portal rendered are read once, and each is given its
// coloured HTML only while it still holds the text it was read with.
const root = new URL('../../SharpMUSH.Client/wwwroot/', import.meta.url);

class Code {
    constructor(text) {
        this.textContent = text;
        this.attrs = {};
        this.innerHTML = null;
    }
    setAttribute(name, value) { this.attrs[name] = String(value); }
    getAttribute(name) { return this.attrs[name] ?? null; }
}

// The two selectors the script asks for: blocks not yet read, and the blocks of one batch.
function container(blocks) {
    return {
        querySelectorAll(selector) {
            const batch = /\[data-sx="([^"]+)"\]/.exec(selector);
            return batch
                ? blocks.filter(b => b.attrs['data-sx'] === batch[1])
                : blocks.filter(b => !('data-sx' in b.attrs));
        }
    };
}

function load(document = {}) {
    const window = {};
    vm.runInNewContext(readFileSync(new URL('js/sharp-code.js', root), 'utf8'), { window, document });
    return window.SharpMUSH.SharpCode;
}

test('collect returns each new block once, and apply colours it', () => {
    const sharpCode = load();
    const blocks = [new Code('> think add(1,2)\n'), new Code('@create Widget\n')];
    const page = container(blocks);

    assert.deepEqual([...sharpCode.collect(page, 1)], ['> think add(1,2)\n', '@create Widget\n']);
    assert.deepEqual([...sharpCode.collect(page, 2)], [], 'a block already read is not read again');

    sharpCode.apply(page, 1, ['<span class="sx-command">think</span>', 'b']);

    assert.equal(blocks[0].innerHTML, '<span class="sx-command">think</span>');
    assert.equal(blocks[1].innerHTML, 'b');
    assert.equal(blocks[0].attrs['data-sx'], 'done');
});

test('a block whose text changed after it was read keeps its new text', () => {
    const sharpCode = load();
    const block = new Code('think 1\n');
    const page = container([block]);

    sharpCode.collect(page, 1);
    block.textContent = 'think 2\n';
    sharpCode.apply(page, 1, ['<span>think 1</span>']);

    assert.equal(block.innerHTML, null);
});

test('a host with no parser answers null, which leaves the block plain', () => {
    const sharpCode = load();
    const block = new Code('think 1\n');
    const page = container([block]);

    sharpCode.collect(page, 1);
    sharpCode.apply(page, 1, [null]);

    assert.equal(block.innerHTML, null);
    assert.equal(block.attrs['data-sx'], 'done');
});

test('a selector root looks in every container it names', () => {
    const blocks = [new Code('think 1\n')];
    let asked = null;
    const sharpCode = load({ querySelectorAll: selector => { asked = selector; return blocks; } });

    assert.deepEqual([...sharpCode.collect('.WikiContent', 1)], ['think 1\n']);
    assert.equal(asked, '.WikiContent pre > code.language-sharp:not([data-sx])');
});

test('a block removed while the answer was on its way does not shift the others', () => {
    const sharpCode = load();
    const blocks = [new Code('think a\n'), new Code('think b\n')];
    const page = container(blocks);

    sharpCode.collect(page, 1);
    blocks.shift();
    sharpCode.apply(page, 1, ['A', 'B']);

    assert.equal(blocks[0].innerHTML, 'B');
});
