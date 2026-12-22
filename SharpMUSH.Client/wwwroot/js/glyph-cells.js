// Keeps the terminal's grid when a character falls back to another font. The portal's terminal font (Cascadia Mono,
// or Sarasa Term for CJK) draws every character it has in exactly one cell, or two for a wide one; a character it lacks
// is drawn by whatever font the reader's system falls back to, at that font's width, which drifts the rest of the row
// (an arrow at 1.03 cells, a mountain at 1.44, an emoji at 2.13). A map, a table border or ANSI art then comes apart.
//
// So each character in a terminal line that is not printable ASCII is measured once, in the line's own font, and one
// whose width is not the cells the server counted for it is put in a cell of exactly that width (.ms-cell, shell.css),
// scaled down to fit when it is wider. The cells are the server's (MarkupString's DisplayWidth: East Asian Wide and
// Fullwidth are two, marks and joined emoji none), so what the server lined up stays lined up. The text is unchanged:
// copying a line copies the same characters.
(function () {
    'use strict';
    window.SharpMUSH = window.SharpMUSH || {};

    // East Asian Width W and F ranges, start and end in pairs: generated from MarkupString's DisplayWidth.Table.cs
    // (Unicode 16.0.0). Regenerate with it, never by hand.
    var WIDE = [
        0x1100, 0x115F, 0x231A, 0x231B, 0x2329, 0x232A, 0x23E9, 0x23EC, 0x23F0, 0x23F0, 0x23F3, 0x23F3, 0x25FD, 0x25FE,
        0x2614, 0x2615, 0x2630, 0x2637, 0x2648, 0x2653, 0x267F, 0x267F, 0x268A, 0x268F, 0x2693, 0x2693, 0x26A1, 0x26A1,
        0x26AA, 0x26AB, 0x26BD, 0x26BE, 0x26C4, 0x26C5, 0x26CE, 0x26CE, 0x26D4, 0x26D4, 0x26EA, 0x26EA, 0x26F2, 0x26F3,
        0x26F5, 0x26F5, 0x26FA, 0x26FA, 0x26FD, 0x26FD, 0x2705, 0x2705, 0x270A, 0x270B, 0x2728, 0x2728, 0x274C, 0x274C,
        0x274E, 0x274E, 0x2753, 0x2755, 0x2757, 0x2757, 0x2795, 0x2797, 0x27B0, 0x27B0, 0x27BF, 0x27BF, 0x2B1B, 0x2B1C,
        0x2B50, 0x2B50, 0x2B55, 0x2B55, 0x2E80, 0x2E99, 0x2E9B, 0x2EF3, 0x2F00, 0x2FD5, 0x2FF0, 0x303E, 0x3041, 0x3096,
        0x3099, 0x30FF, 0x3105, 0x312F, 0x3131, 0x318E, 0x3190, 0x31E5, 0x31EF, 0x321E, 0x3220, 0x3247, 0x3250, 0xA48C,
        0xA490, 0xA4C6, 0xA960, 0xA97C, 0xAC00, 0xD7A3, 0xF900, 0xFAFF, 0xFE10, 0xFE19, 0xFE30, 0xFE52, 0xFE54, 0xFE66,
        0xFE68, 0xFE6B, 0xFF01, 0xFF60, 0xFFE0, 0xFFE6, 0x16FE0, 0x16FE4, 0x16FF0, 0x16FF1, 0x17000, 0x187F7, 0x18800,
        0x18CD5, 0x18CFF, 0x18D08, 0x1AFF0, 0x1AFF3, 0x1AFF5, 0x1AFFB, 0x1AFFD, 0x1AFFE, 0x1B000, 0x1B122, 0x1B132,
        0x1B132, 0x1B150, 0x1B152, 0x1B155, 0x1B155, 0x1B164, 0x1B167, 0x1B170, 0x1B2FB, 0x1D300, 0x1D356, 0x1D360,
        0x1D376, 0x1F004, 0x1F004, 0x1F0CF, 0x1F0CF, 0x1F18E, 0x1F18E, 0x1F191, 0x1F19A, 0x1F200, 0x1F202, 0x1F210,
        0x1F23B, 0x1F240, 0x1F248, 0x1F250, 0x1F251, 0x1F260, 0x1F265, 0x1F300, 0x1F320, 0x1F32D, 0x1F335, 0x1F337,
        0x1F37C, 0x1F37E, 0x1F393, 0x1F3A0, 0x1F3CA, 0x1F3CF, 0x1F3D3, 0x1F3E0, 0x1F3F0, 0x1F3F4, 0x1F3F4, 0x1F3F8,
        0x1F43E, 0x1F440, 0x1F440, 0x1F442, 0x1F4FC, 0x1F4FF, 0x1F53D, 0x1F54B, 0x1F54E, 0x1F550, 0x1F567, 0x1F57A,
        0x1F57A, 0x1F595, 0x1F596, 0x1F5A4, 0x1F5A4, 0x1F5FB, 0x1F64F, 0x1F680, 0x1F6C5, 0x1F6CC, 0x1F6CC, 0x1F6D0,
        0x1F6D2, 0x1F6D5, 0x1F6D7, 0x1F6DC, 0x1F6DF, 0x1F6EB, 0x1F6EC, 0x1F6F4, 0x1F6FC, 0x1F7E0, 0x1F7EB, 0x1F7F0,
        0x1F7F0, 0x1F90C, 0x1F93A, 0x1F93C, 0x1F945, 0x1F947, 0x1F9FF, 0x1FA70, 0x1FA7C, 0x1FA80, 0x1FA89, 0x1FA8F,
        0x1FAC6, 0x1FACE, 0x1FADC, 0x1FADF, 0x1FAE9, 0x1FAF0, 0x1FAF8, 0x20000, 0x2FFFD, 0x30000, 0x3FFFD
    ];

    var ZERO = /^[\p{Mn}\p{Me}\p{Cf}]$/u;
    var JOINER = 0x200D;

    function isWide(value) {
        var low = 0, high = WIDE.length / 2 - 1;
        while (low <= high) {
            var middle = (low + high) >> 1;
            if (value < WIDE[middle * 2]) high = middle - 1;
            else if (value > WIDE[middle * 2 + 1]) low = middle + 1;
            else return true;
        }
        return false;
    }

    // The cells one code point takes, as DisplayWidth.OfRune counts them.
    function runeCells(ch) {
        var value = ch.codePointAt(0);
        if (value < 0x20 || (value >= 0x7F && value <= 0x9F)) return 0;
        if (value < 0x300) return 1;
        if (value >= 0x1160 && value <= 0x11FF) return 0;
        if (ZERO.test(ch)) return 0;
        return isWide(value) ? 2 : 1;
    }

    // The cells a cluster takes, as DisplayWidth.Of counts them: a wide character after a joiner joins the one before.
    function cells(cluster) {
        var total = 0, afterJoiner = false;
        for (var ch of cluster) {
            var each = runeCells(ch);
            if (afterJoiner && each === 2) each = 0;
            afterJoiner = ch.codePointAt(0) === JOINER;
            total += each;
        }
        return total;
    }

    var segmenter = typeof Intl !== 'undefined' && Intl.Segmenter ? new Intl.Segmenter(undefined, { granularity: 'grapheme' }) : null;

    function clusters(text) {
        if (segmenter) return Array.from(segmenter.segment(text), function (part) { return part.segment; });
        return Array.from(text);
    }

    // Widths measured in each font, by font then cluster: a character is measured once per font, however often it comes.
    var canvas = null;
    var measured = {};

    function measurer(font) {
        if (!canvas) canvas = document.createElement('canvas').getContext('2d');
        var table = measured[font];
        if (!table) {
            canvas.font = font;
            table = measured[font] = { cell: canvas.measureText('0').width, widths: {} };
        }
        return table;
    }

    function widthOf(table, font, cluster) {
        var width = table.widths[cluster];
        if (width === undefined) {
            canvas.font = font;
            width = table.widths[cluster] = canvas.measureText(cluster).width;
        }
        return width;
    }

    // How far a drawn width may miss its cells, in cells, before it is put in a cell: less than a pixel at any size.
    var SLACK = 0.02;

    // What needs a cell in text: each cluster that is not printable ASCII and is drawn wider or narrower than its cells.
    function drifting(text, cellsOf, drawn, cell) {
        var parts = [], plain = '', any = false;
        clusters(text).forEach(function (cluster) {
            var wanted = /^[\x20-\x7e]$/.test(cluster) ? 1 : cellsOf(cluster);
            if (wanted === 0 || /^[\x20-\x7e]$/.test(cluster)) { plain += cluster; return; }
            var width = drawn(cluster);
            if (Math.abs(width / cell - wanted) <= SLACK) { plain += cluster; return; }
            if (plain) parts.push(plain);
            plain = '';
            parts.push({ text: cluster, cells: wanted, scale: width > wanted * cell ? wanted * cell / width : 1 });
            any = true;
        });
        if (plain) parts.push(plain);
        return any ? parts : null;
    }

    // The text nodes this script wrote itself, which the observer below passes over.
    var ours = new WeakSet();

    var SKIP = 'script,style,textarea,input,select,button,.ms-cell,[contenteditable]';

    function fit(line) {
        var style = window.getComputedStyle(line);
        var font = style.fontStyle + ' ' + style.fontWeight + ' ' + style.fontSize + ' ' + style.fontFamily;
        var walker = document.createTreeWalker(line, NodeFilter.SHOW_TEXT, {
            acceptNode: function (node) {
                if (!/[^\x00-\x7e]/.test(node.data)) return NodeFilter.FILTER_REJECT;
                return node.parentElement && node.parentElement.closest(SKIP) ? NodeFilter.FILTER_REJECT : NodeFilter.FILTER_ACCEPT;
            }
        });
        var nodes = [];
        while (walker.nextNode()) nodes.push(walker.currentNode);
        nodes.forEach(function (node) {
            var own = window.getComputedStyle(node.parentElement);
            var nodeFont = own.fontStyle + ' ' + own.fontWeight + ' ' + own.fontSize + ' ' + own.fontFamily;
            var table = measurer(nodeFont || font);
            var parts = drifting(node.data, cells, function (cluster) { return widthOf(table, nodeFont || font, cluster); }, table.cell);
            if (!parts) return;
            var fragment = document.createDocumentFragment();
            parts.forEach(function (part) {
                if (typeof part === 'string') {
                    var text = document.createTextNode(part);
                    ours.add(text);
                    fragment.appendChild(text);
                    return;
                }
                var span = document.createElement('span');
                span.className = 'ms-cell';
                if (part.cells === 2) span.setAttribute('data-cells', '2');
                var glyph = document.createElement('span');
                glyph.className = 'ms-cell-glyph';
                glyph.textContent = part.text;
                if (part.scale < 1) glyph.style.transform = 'scaleX(' + part.scale.toFixed(3) + ')';
                span.appendChild(glyph);
                fragment.appendChild(span);
            });
            node.parentNode.replaceChild(fragment, node);
        });
    }

    var LINES = '.terminal-line';

    function fitAll(root) {
        if (root.matches && root.matches(LINES)) fit(root);
        if (root.querySelectorAll) root.querySelectorAll(LINES).forEach(fit);
    }

    function start() {
        var doc = window.document;
        var begin = function () {
            fitAll(doc.body);
            new MutationObserver(function (changes) {
                changes.forEach(function (change) {
                    change.addedNodes.forEach(function (node) {
                        if (node.nodeType === 1 && !(node.classList && node.classList.contains('ms-cell'))) fitAll(node);
                        else if (node.nodeType === 3 && !ours.has(node) && node.parentElement) {
                            var line = node.parentElement.closest(LINES);
                            if (line) fit(line);
                        }
                    });
                });
            }).observe(doc.body, { childList: true, subtree: true });
        };
        // Measured in the terminal's own font, so not before it has loaded.
        if (doc.fonts && doc.fonts.ready) doc.fonts.ready.then(begin); else begin();
    }

    window.SharpMUSH.glyphCells = { cells: cells, drifting: drifting, isWide: isWide };

    if (window.document && window.document.body) start();
    else if (window.document) window.document.addEventListener('DOMContentLoaded', start);
})();
