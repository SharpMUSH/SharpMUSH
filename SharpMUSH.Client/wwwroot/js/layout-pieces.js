// The parts of a layout a page works itself, wherever the game's output is shown (Play, help, wiki, a command's reply):
//
// - a moment (when(), <time class="ms-time">) is written in the reader's own zone, from its UTC datetime, in its style
//   or timefmt() pattern; a relative time is kept current, and a countdown ticks each second;
// - a copy button (copy(), .ms-copy-button) puts its data-copy text on the clipboard and says so for a moment, aloud
//   too; where the clipboard is refused it selects the text instead;
// - a sortable table's heading buttons (.ms-sort) sort its rows by that column, numbers before words, and a filter box
//   (.ms-filter) hides the rows that lack any of the words typed in it and says how many are left; a table in sets
//   (.ms-sets) is sorted and filtered as one, its rows shared out again;
// - a tip (tip()) is described by its note, for a screen reader.
//
// A tip's explanation (tip()) is a hover card, which hover-card.js opens. Nothing here sends anything to the game.
(function () {
    'use strict';
    window.SharpMUSH = window.SharpMUSH || {};

    var DAYS = ['Sunday', 'Monday', 'Tuesday', 'Wednesday', 'Thursday', 'Friday', 'Saturday'];
    var MONTHS = ['January', 'February', 'March', 'April', 'May', 'June', 'July', 'August', 'September', 'October',
        'November', 'December'];
    var UNITS = [
        [365 * 86400, 'year'], [30 * 86400, 'month'], [7 * 86400, 'week'], [86400, 'day'], [3600, 'hour'], [60, 'minute']
    ];

    function two(n) { return (n < 10 ? '0' : '') + n; }

    // The moment's parts in the zone whose offset from UTC, in minutes, is `offset` (east positive).
    function partsAt(date, offset) {
        var shifted = new Date(date.getTime() + offset * 60000);
        return {
            year: shifted.getUTCFullYear(), month: shifted.getUTCMonth(), day: shifted.getUTCDate(),
            weekday: shifted.getUTCDay(), hour: shifted.getUTCHours(), minute: shifted.getUTCMinutes(),
            second: shifted.getUTCSeconds(), offset: offset, shifted: shifted
        };
    }

    function offsetName(offset) {
        if (offset === 0) return 'UTC';
        var whole = Math.abs(offset);
        var hours = Math.floor(whole / 60), minutes = whole % 60;
        return 'UTC' + (offset < 0 ? '-' : '+') + hours + (minutes ? ':' + two(minutes) : '');
    }

    function offsetText(offset, colon) {
        var whole = Math.abs(offset);
        return (offset < 0 ? '-' : '+') + two(Math.floor(whole / 60)) + (colon ? ':' : '') + two(whole % 60);
    }

    function week(p, first) {
        var start = Date.UTC(p.year, 0, 1);
        var startDay = new Date(start).getUTCDay();
        var firstDay = start + ((first - startDay + 7) % 7) * 86400000;
        var at = Date.UTC(p.year, p.month, p.day, p.hour, p.minute, p.second);
        return two(at < firstDay ? 0 : Math.floor((at - firstDay) / (7 * 86400000)) + 1);
    }

    function dayOfYear(p) {
        var n = Math.floor((Date.UTC(p.year, p.month, p.day) - Date.UTC(p.year, 0, 1)) / 86400000) + 1;
        return (n < 10 ? '00' : n < 100 ? '0' : '') + n;
    }

    // timefmt()'s codes, as the server writes them (TimeMarkup.Format), in English.
    function format(p, pattern) {
        var hour12 = p.hour % 12 === 0 ? 12 : p.hour % 12;
        var ampm = p.hour < 12 ? 'AM' : 'PM';
        var codes = {
            '$': '$', a: DAYS[p.weekday].slice(0, 3), A: DAYS[p.weekday], b: MONTHS[p.month].slice(0, 3), B: MONTHS[p.month],
            c: DAYS[p.weekday] + ', ' + p.day + ' ' + MONTHS[p.month] + ' ' + p.year + ' ' + two(p.hour) + ':' + two(p.minute),
            d: two(p.day), e: String(p.day), H: two(p.hour), I: two(hour12), j: dayOfYear(p), m: two(p.month + 1),
            M: two(p.minute), N: offsetName(p.offset), p: ampm, P: ampm, S: two(p.second), U: week(p, 0), w: String(p.weekday),
            W: week(p, 1), x: two(p.month + 1) + '/' + two(p.day) + '/' + p.year, X: two(p.hour) + ':' + two(p.minute) + ':' + two(p.second),
            y: two(p.year % 100), Y: String(p.year), z: offsetText(p.offset, false), Z: offsetText(p.offset, true)
        };
        var out = '';
        for (var i = 0; i < pattern.length; i++) {
            var c = pattern[i];
            if (c !== '$' || i + 1 >= pattern.length) { out += c; continue; }
            var code = pattern[++i];
            out += Object.prototype.hasOwnProperty.call(codes, code) ? codes[code] : '$' + code;
        }
        return out;
    }

    // "in 3 days", "2 hours ago", "now"; a countdown says two units, down to seconds within its last hour, and
    // "started 5 minutes ago" once past.
    function relative(seconds, style, ahead, past) {
        var whole = Math.abs(seconds);
        var countdown = style === 'countdown';
        var units = countdown ? UNITS.concat([[1, 'second']]) : UNITS;
        if (whole < (countdown ? 1 : 60)) return 'now';
        var parts = [];
        var left = whole;
        var most = countdown ? 2 : 1;
        for (var u = 0; u < units.length; u++) {
            var size = units[u][0];
            if (left < size && parts.length === 0) continue;
            var count = Math.floor(left / size);
            if (count > 0) parts.push(count + ' ' + units[u][1] + (count === 1 ? '' : 's'));
            left -= count * size;
            if (parts.length === most || (count === 0 && parts.length > 0)) break;
        }
        var said = parts.join(' ');
        if (seconds > 0) return ((ahead || '').trim() || 'in') + ' ' + said;
        if ((past || '').trim()) return past.trim() + ' ' + said;
        return countdown ? 'started ' + said + ' ago' : said + ' ago';
    }

    // The moment as this reader sees it: `offsetOf(date)` is their zone's offset then, in minutes east of UTC.
    function describe(date, style, pattern, ahead, past, now, offsetOf) {
        var p = partsAt(date, offsetOf(date));
        if (pattern && (style === 'date' || style === 'time' || style === 'both' || !style)) return format(p, pattern);
        switch (style) {
            case 'date': return format(p, '$a $e $b $Y');
            case 'time': return format(p, '$H:$M $N');
            case 'relative':
            case 'countdown': return relative(Math.round((date.getTime() - now.getTime()) / 1000), style, ahead, past);
            default: return format(p, '$a $e $b $Y $H:$M $N');
        }
    }

    function browserOffset(date) { return -date.getTimezoneOffset(); }

    function show(time, now) {
        var date = new Date(time.getAttribute('datetime'));
        if (isNaN(date.getTime())) return;
        var style = time.getAttribute('data-style') || 'both';
        var text = describe(date, style, time.getAttribute('data-format'), time.getAttribute('data-ahead'),
            time.getAttribute('data-past'), now, browserOffset);
        if (time.textContent !== text) time.textContent = text;
        // The moment itself, for a relative one; the time from now, for a fixed one.
        var title = style === 'relative' || style === 'countdown'
            ? format(partsAt(date, browserOffset(date)), '$a $e $b $Y $H:$M $N')
            : relative(Math.round((date.getTime() - now.getTime()) / 1000), 'relative');
        if (time.title !== title) time.title = title;
    }

    function showAll(root, now) {
        if (!root || !root.querySelectorAll) return;
        if (root.matches && root.matches('time.ms-time')) show(root, now);
        root.querySelectorAll('time.ms-time').forEach(function (time) { show(time, now); });
        if (root.matches && root.matches('.ms-tip')) describeTip(root);
        root.querySelectorAll('.ms-tip').forEach(describeTip);
    }

    // A cell's sort key: a number when it reads as one (a sign, digits, a point, commas), else its words.
    function sortKey(text) {
        var trimmed = text.trim();
        var number = trimmed.replace(/,/g, '');
        return /^[-+]?(\d+\.?\d*|\.\d+)$/.test(number) ? { number: parseFloat(number), text: trimmed } : { number: null, text: trimmed.toLowerCase() };
    }

    // A cell holding a when() moment sorts by the moment, not by the words it is written in.
    function cellKey(cell) {
        if (!cell) return sortKey('');
        var moment = cell.querySelector && cell.querySelector('time[datetime]');
        var at = moment ? Date.parse(moment.getAttribute('datetime')) : NaN;
        return isNaN(at) ? sortKey(cell.textContent) : { number: at, text: cell.textContent.trim().toLowerCase() };
    }

    function compare(a, b) {
        if (a.number !== null && b.number !== null) return a.number - b.number;
        if (a.number !== null) return -1;
        if (b.number !== null) return 1;
        return a.text < b.text ? -1 : a.text > b.text ? 1 : 0;
    }

    // A table in sets is one table drawn several times, one per set: its rows are read and shared out together.
    function tableSet(table) {
        var wrap = table.parentElement;
        if (!wrap || !wrap.classList.contains('ms-sets')) return [table];
        return Array.prototype.filter.call(wrap.children, function (child) { return child.tagName === 'TABLE'; });
    }

    function bodiesOf(table) {
        return tableSet(table).map(function (each) { return each.tBodies[0]; }).filter(Boolean);
    }

    function rowsOf(bodies) {
        return bodies.reduce(function (all, body) { return all.concat(Array.prototype.slice.call(body.rows)); }, []);
    }

    // Puts rows into bodies in order, an even share of the first `shown` in each; the rest go in the last.
    function shareRows(bodies, rows, shown) {
        var each = Math.max(1, Math.ceil(shown / bodies.length));
        rows.forEach(function (row, index) {
            bodies[Math.min(bodies.length - 1, index < shown ? Math.floor(index / each) : bodies.length - 1)].appendChild(row);
        });
    }

    function sortBy(button) {
        var th = button.closest('th');
        var table = button.closest('table');
        if (!th || !table || !table.tBodies.length) return;
        var column = Array.prototype.indexOf.call(th.parentNode.children, th);
        var descending = th.getAttribute('aria-sort') === 'ascending';
        // Every set's headings show the order.
        tableSet(table).forEach(function (each) {
            var headings = each.tHead && each.tHead.rows[0] ? Array.prototype.slice.call(each.tHead.rows[0].cells) : [];
            headings.forEach(function (heading) { if (heading.hasAttribute('aria-sort')) heading.setAttribute('aria-sort', 'none'); });
            if (headings[column]) headings[column].setAttribute('aria-sort', descending ? 'descending' : 'ascending');
        });
        var bodies = bodiesOf(table);
        var rows = rowsOf(bodies).map(function (row, index) {
            return { row: row, index: index, key: cellKey(row.cells[column]) };
        });
        // Rows that tie keep the order they had.
        rows.sort(function (a, b) { return (descending ? -compare(a.key, b.key) : compare(a.key, b.key)) || a.index - b.index; });
        rows.forEach(function (entry, at) { entry.row.setAttribute('data-ms-at', at); });
        var ordered = rows.map(function (entry) { return entry.row; });
        shareRows(bodies, ordered.filter(function (row) { return !row.hidden; }).concat(ordered.filter(function (row) { return row.hidden; })),
            ordered.filter(function (row) { return !row.hidden; }).length);
    }

    // What a filter left: nothing while it is empty, so the status is quiet until someone types.
    function filterStatus(words, shown, total) {
        if (words.length === 0) return '';
        if (shown === 0) return 'No rows match.';
        return shown + ' of ' + total + ' rows';
    }

    function filter(input) {
        var wrap = input.closest('.ms-table-wrap');
        var table = wrap ? wrap.querySelector('table') : null;
        if (!table || !table.tBodies.length) return;
        var words = input.value.toLowerCase().split(/\s+/).filter(Boolean);
        var bodies = bodiesOf(table);
        // In the order the rows were last sorted into, not where an earlier filter moved them.
        var rows = rowsOf(bodies).map(function (row, index) {
            var at = row.getAttribute('data-ms-at');
            return { row: row, at: at === null ? index : Number(at) };
        }).sort(function (a, b) { return a.at - b.at; }).map(function (entry) { return entry.row; });
        rows.forEach(function (row, at) { if (!row.hasAttribute('data-ms-at')) row.setAttribute('data-ms-at', at); });
        rows.forEach(function (row) {
            var text = row.textContent.toLowerCase();
            row.hidden = !words.every(function (word) { return text.indexOf(word) >= 0; });
        });
        var shown = rows.filter(function (row) { return !row.hidden; });
        if (bodies.length > 1) shareRows(bodies, shown.concat(rows.filter(function (row) { return row.hidden; })), shown.length);
        var status = wrap.querySelector(':scope > .ms-filter-status');
        if (status) status.textContent = filterStatus(words, shown.length, rows.length);
    }

    // Selects the text a copy button copies: everything in its .ms-copy before the button.
    function selectCopyText(button) {
        var holder = button.parentElement;
        var selection = window.getSelection && window.getSelection();
        if (!holder || !selection || !holder.firstChild) return;
        var range = document.createRange();
        range.setStartBefore(holder.firstChild);
        range.setEndBefore(button);
        selection.removeAllRanges();
        selection.addRange(range);
    }

    // The button says it copied, and the status says so aloud. Where the clipboard is refused, the text is selected
    // instead, so the reader can copy it themselves.
    function copy(button) {
        var text = button.getAttribute('data-copy') || '';
        var status = button.parentElement ? button.parentElement.querySelector(':scope > .ms-copy-status') : null;
        var show = function (state, words) {
            button.removeAttribute('data-copied');
            button.removeAttribute('data-copy-failed');
            button.setAttribute(state, '');
            if (status) status.textContent = words;
            clearTimeout(button._copied);
            button._copied = setTimeout(function () {
                button.removeAttribute(state);
                if (status) status.textContent = '';
            }, 1500);
        };
        var failed = function () {
            selectCopyText(button);
            show('data-copy-failed', 'Could not copy. The text is selected.');
        };
        if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(text).then(function () { show('data-copied', 'Copied'); }, failed);
        else failed();
    }

    // A tip is described by its note, so a screen reader gives the explanation with the text it explains.
    var tipNotes = 0;
    function describeTip(tip) {
        var note = tip.querySelector(':scope > .ms-tip-note');
        if (!note || tip.hasAttribute('aria-describedby')) return;
        if (!note.id) note.id = 'ms-tip-note-' + (++tipNotes);
        tip.setAttribute('aria-describedby', note.id);
    }

    function start() {
        var doc = window.document;
        doc.addEventListener('click', function (e) {
            var target = e.target;
            if (!target || !target.closest) return;
            var sort = target.closest('.ms-sortable .ms-sort');
            if (sort) { e.preventDefault(); sortBy(sort); return; }
            var button = target.closest('.ms-copy-button');
            if (button) { e.preventDefault(); copy(button); }
        });
        doc.addEventListener('input', function (e) {
            if (e.target && e.target.matches && e.target.matches('input.ms-filter')) filter(e.target);
        });

        showAll(doc.body, new Date());
        new MutationObserver(function (changes) {
            var now = new Date();
            changes.forEach(function (change) {
                change.addedNodes.forEach(function (node) { if (node.nodeType === 1) showAll(node, now); });
            });
        }).observe(doc.body, { childList: true, subtree: true });

        // A countdown each second; a relative time, and a fixed one's title, each minute.
        var ticks = 0;
        setInterval(function () {
            var now = new Date();
            ticks++;
            var selector = ticks % 60 === 0 ? 'time.ms-time' : 'time.ms-time[data-style="countdown"]';
            doc.querySelectorAll(selector).forEach(function (time) { show(time, now); });
        }, 1000);
    }

    window.SharpMUSH.layoutPieces = { format: format, relative: relative, describe: describe, partsAt: partsAt, sortKey: sortKey, cellKey: cellKey, compare: compare, filterStatus: filterStatus, shareRows: shareRows };

    if (window.document && window.document.body) start();
    else if (window.document) window.document.addEventListener('DOMContentLoaded', start);
})();
