// The parts of a layout a page works itself, wherever the game's output is shown (Play, help, wiki, a command's reply):
//
// - a moment (when(), <time class="ms-time">) is written in the reader's own zone, from its UTC datetime, in its style
//   or timefmt() pattern; a relative time is kept current, and a countdown ticks each second;
// - a copy button (copy(), .ms-copy-button) puts its data-copy text on the clipboard and says so for a moment;
// - a sortable table's heading buttons (.ms-sort) sort its rows by that column, numbers before words, and a filter box
//   (.ms-filter) hides the rows that lack any of the words typed in it.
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

    function sortBy(button) {
        var th = button.closest('th');
        var table = button.closest('table');
        if (!th || !table || !table.tBodies.length) return;
        var headings = Array.prototype.slice.call(th.parentNode.children);
        var column = headings.indexOf(th);
        var descending = th.getAttribute('aria-sort') === 'ascending';
        headings.forEach(function (heading) { if (heading.hasAttribute('aria-sort')) heading.setAttribute('aria-sort', 'none'); });
        th.setAttribute('aria-sort', descending ? 'descending' : 'ascending');
        var body = table.tBodies[0];
        var rows = Array.prototype.slice.call(body.rows).map(function (row, index) {
            var cell = row.cells[column];
            return { row: row, index: index, key: cellKey(cell) };
        });
        // Rows that tie keep the order they had.
        rows.sort(function (a, b) { return (descending ? -compare(a.key, b.key) : compare(a.key, b.key)) || a.index - b.index; });
        rows.forEach(function (entry) { body.appendChild(entry.row); });
    }

    function filter(input) {
        var wrap = input.closest('.ms-table-wrap');
        var table = wrap ? wrap.querySelector('table') : null;
        if (!table || !table.tBodies.length) return;
        var words = input.value.toLowerCase().split(/\s+/).filter(Boolean);
        Array.prototype.forEach.call(table.tBodies[0].rows, function (row) {
            var text = row.textContent.toLowerCase();
            row.hidden = !words.every(function (word) { return text.indexOf(word) >= 0; });
        });
    }

    function copy(button) {
        var text = button.getAttribute('data-copy') || '';
        var done = function () {
            button.setAttribute('data-copied', '');
            button.setAttribute('aria-label', 'Copied');
            clearTimeout(button._copied);
            button._copied = setTimeout(function () {
                button.removeAttribute('data-copied');
                button.setAttribute('aria-label', 'Copy');
            }, 1500);
        };
        if (navigator.clipboard && navigator.clipboard.writeText) navigator.clipboard.writeText(text).then(done, function () { });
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

    window.SharpMUSH.layoutPieces = { format: format, relative: relative, describe: describe, partsAt: partsAt, sortKey: sortKey, cellKey: cellKey, compare: compare };

    if (window.document && window.document.body) start();
    else if (window.document) window.document.addEventListener('DOMContentLoaded', start);
})();
