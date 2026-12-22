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

test('a cell holding a moment sorts by the moment, not its words', () => {
    const { cellKey, compare } = pieces();
    const cell = (text, datetime) => ({ textContent: text, querySelector: () => datetime ? { getAttribute: () => datetime } : null });
    const cells = [
        cell('Tuesday 5 January 2027', '2027-01-05T00:00:00Z'),
        cell('overdue by 2 hours', '2026-12-21T22:00:00Z'),
        cell('starts in 1 hour', '2026-12-22T01:00:00Z'),
    ];
    const order = cells.map(c => ({ c, key: cellKey(c) })).sort((a, b) => compare(a.key, b.key)).map(x => x.c.textContent);
    assert.deepEqual(order, ['overdue by 2 hours', 'starts in 1 hour', 'Tuesday 5 January 2027']);
});

test('a filter says how many rows it leaves, and nothing while it is empty', () => {
    const { filterStatus } = pieces();
    assert.equal(filterStatus([], 3, 3), '');
    assert.equal(filterStatus(['wr'], 1, 3), '1 of 3 rows');
    assert.equal(filterStatus(['zz'], 0, 3), 'No rows match.');
});

test('rows are shared out evenly across a table\'s sets, the hidden ones last', () => {
    const { shareRows } = pieces();
    const body = () => ({ rows: [], appendChild(row) { this.rows.push(row); } });
    const bodies = [body(), body()];
    shareRows(bodies, ['a', 'b', 'c', 'x'], 3);
    assert.deepEqual(bodies.map(each => each.rows), [['a', 'b'], ['c', 'x']]);
});
