import { test } from 'node:test';
import assert from 'node:assert/strict';
import { falls, laid } from '../../SharpMUSH.Client/wwwroot/js/map/effects.js';
import { scripts } from '../../SharpMUSH.Client/wwwroot/js/map/scripts.js';

// js/map/scripts.js: what a plugin draws over a map, and that one which fails costs only itself.

/** A context that notes what is asked of it: every constant is its own name. */
function context() {
    const asked = [];
    return { asked, gl: new Proxy({}, { get: (_, name) => /^[A-Z]/.test(String(name)) ? (name === 'TEXTURE0' ? 0 : name)
        : (...given) => {
            asked.push([name, ...given]);
            return name === 'getParameter' ? (/VIEWPORT|BOX|MASK|CLEAR_VALUE/.test(given[0]) && given[0] !== 'DEPTH_WRITEMASK' ? [1, 2, 3, 4] : given[0]) : name === 'isEnabled' ? given[0] === 'BLEND' : null;
        } }) };
}

const module = source => `data:text/javascript,${encodeURIComponent(source)}`;
const effect = (script, settings = {}, places = null) => ({ places, parts: [{ draw: 'script', settings, script }] });
const settled = () => new Promise(done => setTimeout(done, 30));

test('a script is told the settings of its effect and the middles of its places', async () => {
    globalThis.told = [];
    const made = laid({ step: [16, 0, 0, -16], effects: [effect(module('export default gl => ({ draw: view => globalThis.told.push(view), end: () => globalThis.told.push("end") })'), { pace: 3 }, [2, 1, 2])] }, { across: 1, down: 1 });
    assert.equal(falls(made), true);
    const { gl, asked } = context(), running = scripts(gl);

    running.draw(made.scripts, { now: 10 });
    await settled();
    running.draw(made.scripts, { now: 20 });

    assert.equal(globalThis.told.length, 1, 'nothing is drawn until the module is here');
    assert.deepEqual([globalThis.told[0].now, globalThis.told[0].settings, [...globalThis.told[0].places]], [20, { pace: 3 }, [2, -1, 3, -1]]);
    assert.ok(asked.some(([name, what]) => name === 'enable' && what === 'BLEND') && asked.some(([name, what]) => name === 'useProgram' && what === 'CURRENT_PROGRAM'), 'what it may have changed is put back');
    running.draw([], { now: 30 });
    assert.equal(globalThis.told[1], 'end');
});

test('a script that throws is switched off and the others go on', async context_ => {
    const said = context_.mock.method(console, 'error', () => {});
    globalThis.drawn = 0;
    const bad = module('export default () => ({ draw() { throw new Error("no"); } })'), good = module('export default () => ({ draw() { globalThis.drawn++; } })');
    const made = [bad, good, module('export const nothing = 1')].map(address => ({ address, settings: {}, places: null }));
    const running = scripts(context().gl);

    running.draw(made, {});
    await settled();
    for (let i = 0; i < 3; i++) running.draw(made, {});
    running.free();

    assert.equal(globalThis.drawn, 3);
    assert.equal(said.mock.callCount(), 1, 'it is said once');
});

test('a script that throws while drawing frees what it made', async context_ => {
    context_.mock.method(console, 'error', () => {});
    globalThis.ended = 0;
    const running = scripts(context().gl), made = [{ address: module('export default () => ({ draw() { throw new Error("no"); }, end() { globalThis.ended++; } })'), settings: {}, places: null }];

    running.draw(made, {});
    await settled();
    running.draw(made, {});
    running.free();

    assert.equal(globalThis.ended, 1);
});
