// An application's traffic in the browser console: what the portal sends it and receives for it, over HTTP, the play
// connection and a hosted page's bridge. Which applications are logged is kept in this browser alone (localStorage),
// so it affects nobody else. The Applications admin page turns it on per application; anyone can from the console:
//
//   SharpMUSH.appTraffic.on('chargen')   log the chargen application in this browser
//   SharpMUSH.appTraffic.on()            log every application
//   SharpMUSH.appTraffic.off('chargen')  stop; off() stops them all
//   SharpMUSH.appTraffic.list()          what is logged ('*' every application, '-chargen' all but chargen)
//
// log() masks the values of the fields an application marks private before anything is shown, in what was sent and
// received and wherever the softcode trace repeats one of them.
(function () {
    "use strict";
    var root = typeof window !== 'undefined' ? window : globalThis;
    root.SharpMUSH = root.SharpMUSH || {};

    var KEY = 'sharpmush.appTraffic';
    var ALL = '*';
    var MASK = '•••• (private)';
    var listeners = [];

    function storage() {
        try { return root.localStorage || null; } catch (e) { return null; }
    }

    function read() {
        var store = storage();
        if (!store) return [];
        try {
            var value = JSON.parse(store.getItem(KEY) || '[]');
            return Array.isArray(value) ? value.filter(function (slug) { return typeof slug === 'string'; }) : [];
        } catch (e) {
            return [];
        }
    }

    function write(slugs) {
        var store = storage();
        if (!store) return false;
        try {
            if (slugs.length === 0) store.removeItem(KEY);
            else store.setItem(KEY, JSON.stringify(slugs));
        } catch (e) {
            return false;
        }
        notify();
        return true;
    }

    function notify() {
        listeners.forEach(function (listener) {
            try { listener.invokeMethodAsync('AppTrafficChanged').catch(function () { }); } catch (e) { }
        });
    }

    function normal(slug) {
        return typeof slug === 'string' && slug.trim().length > 0 ? slug.trim().toLowerCase() : ALL;
    }

    // Stored as slugs, ALL for every application, and '-slug' for one left out while ALL is on.
    function isOn(slug) {
        var slugs = read();
        var name = normal(slug);
        if (slugs.indexOf('-' + name) >= 0) return false;
        return slugs.indexOf(ALL) >= 0 || slugs.indexOf(name) >= 0;
    }

    function on(slug) {
        var name = normal(slug);
        if (name === ALL) {
            write([ALL]);
            return list();
        }
        var slugs = read().filter(function (s) { return s !== name && s !== '-' + name; });
        if (slugs.indexOf(ALL) < 0) slugs.push(name);
        write(slugs);
        return list();
    }

    function off(slug) {
        var name = normal(slug);
        if (name === ALL) {
            write([]);
            return list();
        }
        var slugs = read().filter(function (s) { return s !== name && s !== '-' + name; });
        if (slugs.indexOf(ALL) >= 0) slugs.push('-' + name);
        write(slugs);
        return list();
    }

    function list() {
        return read();
    }

    // A value with every private field's value masked, wherever it appears: a field's own key (as a posted value, a
    // reply's field, or a data payload's { value, visible }), and the default or value an element marked private carries.
    function mask(value, keys) {
        if (Array.isArray(value)) return value.map(function (item) { return mask(item, keys); });
        if (value === null || typeof value !== 'object') return value;
        var masked = {};
        var isPrivate = value['private'] === true;
        Object.keys(value).forEach(function (name) {
            var item = value[name];
            if (keys.indexOf(name) >= 0) {
                masked[name] = item !== null && typeof item === 'object' && !Array.isArray(item) && 'value' in item
                    ? Object.assign({}, item, { value: MASK })
                    : MASK;
            } else if (isPrivate && (name === 'default' || name === 'value')) {
                masked[name] = MASK;
            } else {
                masked[name] = mask(item, keys);
            }
        });
        return masked;
    }

    // The values a private field holds in a value, as text: what a trace line would show of them.
    function privateValues(value, keys, found) {
        if (Array.isArray(value)) {
            value.forEach(function (item) { privateValues(item, keys, found); });
        } else if (value !== null && typeof value === 'object') {
            var isPrivate = value['private'] === true;
            Object.keys(value).forEach(function (name) {
                var item = value[name];
                if (keys.indexOf(name) >= 0) {
                    remember(item !== null && typeof item === 'object' && !Array.isArray(item) && 'value' in item ? item.value : item, found);
                } else if (isPrivate && (name === 'default' || name === 'value')) {
                    remember(item, found);
                } else {
                    privateValues(item, keys, found);
                }
            });
        }
        return found;
    }

    // A list or object answer (a multiselect) is remembered by each value it holds.
    function remember(item, found) {
        if (Array.isArray(item)) {
            item.forEach(function (each) { remember(each, found); });
            return;
        }
        if (item !== null && typeof item === 'object') {
            Object.keys(item).forEach(function (name) { remember(item[name], found); });
            return;
        }
        if (typeof item === 'number' || typeof item === 'boolean') item = String(item);
        if (typeof item !== 'string' || item.length === 0) return;
        if (found.indexOf(item) < 0) found.push(item);
        var escaped = JSON.stringify(item).slice(1, -1);
        if (found.indexOf(escaped) < 0) found.push(escaped);
    }

    function parsed(text) {
        if (typeof text !== 'string') return undefined;
        try {
            return JSON.parse(text);
        } catch (e) {
            return undefined;
        }
    }

    // Text as it is shown: JSON as an object to unfold, with private values masked; anything else as it came.
    function shown(text, keys) {
        var value = parsed(text);
        return value === undefined ? text : mask(value, keys);
    }

    // Private values each application has carried in this page, so a trace line that repeats one (%<body>, a
    // setq of the field) is masked too, in this exchange and the ones after it.
    var seen = {};

    // A trace line with every private value the application has carried replaced by the mask, longest first.
    function maskLine(line, values) {
        return values.reduce(function (text, value) { return text.split(value).join(MASK); }, String(line));
    }

    var ARROWS = { out: '→', 'in': '←', drop: '✕' };

    function plain(text) {
        return String(text).replace(/[\u0000-\u001f\u007f-\u009f]/g, '').replace(/%/g, '%%');
    }

    // A trace line's output (the 3 of "#5! add(1,2) => 3") in colour, an error (#-1 ...) in red; bold besides, so a
    // console that cannot read light-dark() still marks it. Every other part of a line keeps the console's own look.
    var OUTPUT = 'font-weight:bold;color:#1a73e8;color:light-dark(#1565c0,#7cacf8)';
    var ERROR = 'font-weight:bold;color:#d93025;color:light-dark(#c5221f,#f28b82)';

    // Trace text as part of a format string: a % is written as %%, so nothing in it is read as a directive, and control
    // characters other than a line break or tab are left out, so none is read as colour.
    function formatText(text) {
        return String(text).replace(/[\u0000-\u0008\u000b-\u001f\u007f-\u009f]/g, '').replace(/%/g, '%%');
    }

    // The trace, masked line by line. A line whose output is known is split at it, and the two parts masked apart;
    // when that does not read exactly as the whole line masked (a private value running across the split), the line is
    // shown whole and uncoloured, so colour never shows more than the whole line would.
    function traceLines(entry, values) {
        var outputs = Array.isArray(entry.traceOutputs) ? entry.traceOutputs : [];
        return entry.trace.map(function (line, at) {
            var text = String(line);
            var whole = maskLine(text, values);
            var length = outputs[at];
            if (typeof length !== 'number' || length <= 0 || length > text.length) return { text: whole };
            var before = maskLine(text.slice(0, text.length - length), values);
            var output = maskLine(text.slice(text.length - length), values);
            return before + output === whole ? { text: before, output: output } : { text: whole };
        });
    }

    // The trace as the arguments of one console.log: plain text when no line has an output to colour; otherwise a
    // format string of our own %c directives around text that cannot add any, and the styles they take.
    function traceArguments(lines) {
        if (!lines.some(function (line) { return line.output !== undefined; })) {
            return [lines.map(function (line) { return line.text; }).join('\n')];
        }
        var format = [];
        var styles = [];
        lines.forEach(function (line) {
            if (line.output === undefined) {
                format.push('%c' + formatText(line.text));
                styles.push('');
            } else {
                format.push('%c' + formatText(line.text) + '%c' + formatText(line.output));
                styles.push('', line.output.indexOf('#-') === 0 ? ERROR : OUTPUT);
            }
        });
        return [format.join('\n')].concat(styles);
    }

    function log(entry, out) {
        out = out || root.console;
        if (!entry || typeof entry.app !== 'string') return;
        var keys = Array.isArray(entry.privateKeys) ? entry.privateKeys : [];
        var values = seen[entry.app] = seen[entry.app] || [];
        [parsed(entry.sent), parsed(entry.received)].forEach(function (value) {
            if (value !== undefined) privateValues(value, keys, values);
        });
        values.sort(function (a, b) { return b.length - a.length; });
        // The heading is the console's format string: a % in it would be read as a directive and a control
        // character (an ANSI escape) as colour, so both are written as plain text.
        var head = '%c' + plain(entry.app) + '%c ' + plain(entry.channel) + ' ' + (ARROWS[entry.direction] || '·') + ' '
            + plain(entry.title);
        out.groupCollapsed(head,
            'background:#455a64;color:#fff;border-radius:3px;padding:0 4px;font-weight:600',
            entry.problem ? 'color:#c62828;font-weight:600' : '');
        if (entry.note) out.log(entry.note);
        if (entry.sent !== undefined && entry.sent !== null) out.log('Sent', shown(entry.sent, keys));
        if (entry.received !== undefined && entry.received !== null) out.log('Received', shown(entry.received, keys));
        if (Array.isArray(entry.trace)) {
            out.groupCollapsed('Softcode trace (' + entry.trace.length + (entry.trace.length === 1 ? ' line' : ' lines')
                + (entry.traceTruncated ? ', cut short' : '') + ')');
            out.log.apply(out, traceArguments(traceLines(entry, values)));
            out.groupEnd();
        }
        out.groupEnd();
    }

    // The C# side hears of changes made from the console or another tab.
    function listen(dotnet) {
        if (listeners.indexOf(dotnet) < 0) listeners.push(dotnet);
    }

    if (root.addEventListener) {
        root.addEventListener('storage', function (event) { if (event.key === KEY) notify(); });
    }

    root.SharpMUSH.appTraffic = { on: on, off: off, list: list, isOn: isOn, log: log, listen: listen, mask: mask };
})();
