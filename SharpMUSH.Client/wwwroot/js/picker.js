// The portal's picker (Components/Kit/Picker.razor): sections of tiles with a search above and a column of section
// buttons beside. The arrow keys move between the tiles as they are laid out, Home and End go to the first and the
// last, and Enter picks the tile (the browser's own click). A tile's action button that names a key
// (data-picker-key, such as " " for Space or "f") runs when that key is pressed on the tile. Down from the search box
// goes to the first tile. One tile at a time is in the Tab order, the one last moved to, so Tab leaves the grid rather
// than walking every tile. On a screen with nothing to hover with, the picker is marked picker-touch, so the tiles'
// actions show without a hover.
(function () {
    'use strict';
    window.SharpMUSH = window.SharpMUSH || {};

    var TILE = '.picker-tile-choose';

    // The tile to move to from `index`, given each tile's box ({ left, top }) in reading order: the previous or the next
    // for Left and Right, and for Up and Down the tile on the nearest row above or below whose left edge is nearest.
    // -1 when there is none that way.
    function step(boxes, index, key) {
        if (key === 'ArrowLeft') return index > 0 ? index - 1 : -1;
        if (key === 'ArrowRight') return index < boxes.length - 1 ? index + 1 : -1;
        if (key === 'Home') return boxes.length ? 0 : -1;
        if (key === 'End') return boxes.length - 1;
        if (key !== 'ArrowUp' && key !== 'ArrowDown') return -1;
        var here = boxes[index];
        var down = key === 'ArrowDown';
        var row = null;
        for (var i = 0; i < boxes.length; i++) {
            var top = boxes[i].top;
            if (down ? top > here.top : top < here.top) {
                if (row === null || (down ? top < row : top > row)) row = top;
            }
        }
        if (row === null) return -1;
        var best = -1;
        for (var j = 0; j < boxes.length; j++) {
            if (boxes[j].top !== row) continue;
            if (best < 0 || Math.abs(boxes[j].left - here.left) < Math.abs(boxes[best].left - here.left)) best = j;
        }
        return best;
    }

    // The action on `tile` that `key` runs, or null.
    function actionFor(tile, key) {
        if (!tile) return null;
        var actions = tile.querySelectorAll('[data-picker-key]');
        var pressed = key === 'Spacebar' ? ' ' : key.toLowerCase();
        for (var i = 0; i < actions.length; i++) {
            if (actions[i].getAttribute('data-picker-key') === pressed) return actions[i];
        }
        return null;
    }

    function tiles(root) {
        return Array.prototype.slice.call(root.querySelectorAll(TILE));
    }

    function focusTile(root, tile) {
        tiles(root).forEach(function (t) { t.tabIndex = t === tile ? 0 : -1; });
        tile.focus();
        if (tile.scrollIntoView) tile.scrollIntoView({ block: 'nearest' });
    }

    function onKey(root, e) {
        var target = e.target;
        if (target && target.matches && target.matches('input') && e.key === 'ArrowDown') {
            var first = tiles(root)[0];
            if (first) { e.preventDefault(); focusTile(root, first); }
            return;
        }
        if (!target || !target.matches || !target.matches(TILE)) return;
        if (!e.ctrlKey && !e.metaKey && !e.altKey) {
            var action = actionFor(target.closest('.picker-tile'), e.key);
            if (action) {
                e.preventDefault();
                action.click();
                return;
            }
        }
        var all = tiles(root);
        var boxes = all.map(function (t) { var r = t.getBoundingClientRect(); return { left: Math.round(r.left), top: Math.round(r.top) }; });
        var next = step(boxes, all.indexOf(target), e.key);
        if (next < 0) return;
        e.preventDefault();
        focusTile(root, all[next]);
    }

    window.SharpMUSH.Picker = {
        step: step,
        actionFor: actionFor,

        attach: function (root) {
            if (!root || root.__picker) return;
            root.__picker = function (e) { onKey(root, e); };
            root.addEventListener('keydown', root.__picker);
            // The tile last focused, and where it stood, so keep can bring the focus back if a render takes it away.
            root.__focus = function (e) {
                var target = e.target;
                if (!target || !target.matches || !target.matches(TILE)) return;
                root.__focused = target;
                root.__focusedAt = tiles(root).indexOf(target);
            };
            root.addEventListener('focusin', root.__focus);
            // With nothing to hover with (a touch screen), a tile's actions show without hovering.
            var touch = window.matchMedia && window.matchMedia('(hover: none)').matches;
            if (touch && root.classList) root.classList.add('picker-touch');
        },

        detach: function (root) {
            if (!root || !root.__picker) return;
            root.removeEventListener('keydown', root.__picker);
            root.removeEventListener('focusin', root.__focus);
            delete root.__picker;
            delete root.__focus;
        },

        // Brings a section to the top of the list, from the column of section buttons, and moves to its first tile.
        show: function (root, key) {
            var section = root && root.querySelector('[data-section="' + key + '"]');
            if (!section) return;
            section.scrollIntoView({ block: 'start' });
            var first = section.querySelector(TILE);
            if (first) focusTile(root, first);
        },

        // After the tiles change (a favorite removed, say): one tile stays in the Tab order, and when the focused tile
        // went away with the focus, the tile now standing where it stood takes the focus.
        keep: function (root) {
            var all = root ? tiles(root) : [];
            if (!all.length) return;
            var active = root.ownerDocument ? root.ownerDocument.activeElement : null;
            var at = Math.min(Math.max(root.__focusedAt || 0, 0), all.length - 1);
            var stop = all.filter(function (t) { return t.tabIndex === 0; })[0];
            if (!stop) {
                stop = all[at];
                all.forEach(function (t) { t.tabIndex = t === stop ? 0 : -1; });
            }
            var focused = root.__focused;
            var lost = focused && !root.contains(focused);
            if (lost && (!active || !root.contains(active))) {
                all.forEach(function (t) { t.tabIndex = t === all[at] ? 0 : -1; });
                all[at].focus();
            }
        },

        // Puts the current tile, or the first, in the Tab order and in view.
        start: function (root) {
            var all = root ? tiles(root) : [];
            var current = all.filter(function (t) { return t.getAttribute('aria-current') === 'true'; })[0] || all[0];
            all.forEach(function (t) { t.tabIndex = t === current ? 0 : -1; });
            if (current && current.scrollIntoView) current.scrollIntoView({ block: 'nearest' });
        }
    };
})();
