import { test } from 'node:test';
import assert from 'node:assert/strict';
import { readFileSync } from 'node:fs';
import vm from 'node:vm';

// Moments, copy buttons and table sorting in game output (layout-pieces.js): the parts that need no page.
const root = new URL('../../SharpMUSH.Client/wwwroot/', import.meta.url);

function pieces() {
    const window = {};
    vm.runInNewContext(readFileSync(new URL('js/layout-pieces.js', root), 'utf8'), { window, setInterval() { }, setTimeout() { } });
    return window.SharpMUSH.layoutPieces;
}

// Christmas Eve 2026, 20:00 in Chicago (UTC-6).
const eve = new Date('2026-12-25T02:00:00Z');
const chicago = () => -360;

test('a moment is written as the server writes it, in the reader\'s zone', () => {
    const { describe } = pieces();
    assert.equal(describe(eve, 'both', null, null, null, eve, chicago), 'Thu 24 Dec 2026 20:00 UTC-6');
    assert.equal(describe(eve, 'date', null, null, null, eve, chicago), 'Thu 24 Dec 2026');
    assert.equal(describe(eve, 'time', null, null, null, eve, () => 0), '02:00 UTC');
});

test('a timefmt() pattern takes the same codes', () => {
    const { describe } = pieces();
    assert.equal(describe(eve, 'both', '$Y-$m-$dT$H:$M:$S$Z', null, null, eve, chicago), '2026-12-24T20:00:00-06:00');
    assert.equal(describe(eve, 'both', '$A $e $B $Y, $I:$M $p $N', null, null, eve, chicago), 'Thursday 24 December 2026, 08:00 PM UTC-6');
    assert.equal(describe(eve, 'both', '$j $U $W $Q', null, null, eve, chicago), '358 51 51 $Q');
});

test('a relative moment uses its own words', () => {
    const { relative } = pieces();
    assert.equal(relative(3 * 86400 + 3600, 'relative'), 'in 3 days');
    assert.equal(relative(3 * 86400 + 3600, 'countdown'), 'in 3 days 1 hour');
    assert.equal(relative(-300, 'countdown'), 'started 5 minutes ago');
    assert.equal(relative(-300, 'relative', null, 'overdue by'), 'overdue by 5 minutes');
    assert.equal(relative(125, 'countdown', 'due in'), 'due in 2 minutes 5 seconds');
    assert.equal(relative(20, 'relative'), 'now');
});

test('numbers sort before words, as numbers', () => {
    const { sortKey, compare } = pieces();
    const keys = ['10', 'Ash', '9', '1,200', 'birch'].map(sortKey).sort(compare).map(key => key.text);
    assert.deepEqual(keys, ['9', '10', '1,200', 'ash', 'birch']);
});
