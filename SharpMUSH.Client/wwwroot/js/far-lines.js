// Empties the heavy lines of a terminal's output (a map of picture tiles: TerminalLine.Heavy, data-heavy) once they are
// far from the view, and fills them again before they come back to it. .NET draws the lines (TerminalChunkView), so this
// only tells it which lines have crossed, and how tall an emptied one has to stay.
(function () {
    'use strict';

    window.SharpMUSH = window.SharpMUSH || {};

    // How far from the view a line is emptied, in heights of the view: far enough that it is filled again well before
    // it is scrolled to.
    var FAR = '200% 0px';

    // What a line needs for where it now is: 'fill', 'empty', or null for nothing to do.
    function change(line, near, held) {
        var emptied = line.hasAttribute('data-emptied');
        if (near) return emptied ? 'fill' : null;
        return emptied || held ? null : 'empty';
    }

    // A line the reader has hold of: what they selected or focused is in it, or a picture in it has no size yet, so
    // neither has the line.
    function held(line) {
        if (line.contains(document.activeElement)) return true;
        var selection = window.getSelection && window.getSelection();
        if (selection && !selection.isCollapsed && selection.containsNode(line, true)) return true;
        return Array.prototype.some.call(line.querySelectorAll('img'), function (img) {
            return !img.complete && !(img.hasAttribute('width') && img.hasAttribute('height'));
        });
    }

    function watch(outputId, dotNetRef) {
        var output = document.getElementById(outputId);
        if (!output || typeof IntersectionObserver === 'undefined') return { dispose: function () { } };

        var crossing = new IntersectionObserver(function (entries) {
            // Hidden (Play's terminal under a channel view), nothing in it has a place or a height.
            if (!output.clientHeight) return;
            var changes = [];
            entries.forEach(function (entry) {
                var line = entry.target;
                if (!line.isConnected) { crossing.unobserve(line); return; }
                var what = change(line, entry.isIntersecting, !entry.isIntersecting && held(line));
                if (!what) return;
                var height = what === 'empty' ? line.getBoundingClientRect().height : 0;
                if (what === 'empty' && !height) return;
                changes.push({ line: line.getAttribute('data-heavy'), height: height });
            });
            if (changes.length) dotNetRef.invokeMethodAsync('MoveFarLines', changes);
        }, { root: output, rootMargin: FAR });

        function find(node) {
            if (node.nodeType !== 1) return;
            if (node.hasAttribute('data-heavy')) { crossing.observe(node); return; }
            // Only a line or something holding lines; what is inside a line holds none.
            if (node.closest('.terminal-line')) return;
            node.querySelectorAll('[data-heavy]').forEach(function (line) { crossing.observe(line); });
        }

        // An emptied or filled line is a new element, so each is watched as it is drawn.
        var drawn = new MutationObserver(function (records) {
            records.forEach(function (record) {
                record.removedNodes.forEach(function (node) {
                    if (node.nodeType === 1 && node.hasAttribute('data-heavy')) crossing.unobserve(node);
                });
                record.addedNodes.forEach(find);
            });
        });
        drawn.observe(output, { childList: true, subtree: true, attributes: false });
        find(output);

        return { dispose: function () { drawn.disconnect(); crossing.disconnect(); } };
    }

    window.SharpMUSH.FarLines = { watch: watch, change: change };
})();
