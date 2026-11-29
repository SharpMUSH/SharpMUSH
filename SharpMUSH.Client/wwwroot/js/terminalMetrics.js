window.SharpMUSH = window.SharpMUSH || {};

// Measures a character grid for a terminal output element rendered in a monospace font, and
// reports NAWS-style {cols, rows} on resize. Advance/line-height are measured from a hidden
// probe (long run averages sub-pixel rounding); never derived from font-size.
//
// When a target column count is set for an element (the /play terminal — the player's
// preferred line width, min 78), the font is SCALED so exactly that many columns fill the
// available width: it grows on a roomy screen (bigger, more readable) and shrinks on a tight
// one, clamped to a legible range. With no target, the natural grid at the base font is used.
//
// Growing is for a roomy screen, so it also answers to height: the font grows past the stylesheet's
// size only while the output still shows GROW_MIN_ROWS rows. A phone held sideways is wide and short,
// and width alone would fit 78 columns at ~17px and leave about seven lines; it keeps the base size
// there instead (the target's columns still fit, with room to spare). Height never shrinks the font
// below the base: that is width's job alone. When either cap stops the font short of the fit, the
// spare width is reported as more columns, so text and layouts use the whole line, unless the player
// asked to wrap at their width (Play's "Wrap at this width"): then the target is the most ever reported.
window.SharpMUSH.Metrics = {
    MIN_FONT_PX: 6,    // below this, fall back to horizontal scroll rather than illegible text
    MAX_FONT_PX: 24,   // above this, stop growing; the spare width becomes more columns
    GROW_MIN_ROWS: 16, // grow past the base font only while at least this many rows still show
    _targets: {},      // elementId -> target column count
    _wraps: {},        // elementId -> true when the target is also the most columns reported
    _fire: {},         // elementId -> re-measure fn (so setTarget can refit immediately)

    // Width (px) of `text` in `el`'s font at a given size, measured with the element's exact
    // font context so it matches what the browser paints.
    _runWidth: function (el, cs, fontPx, text) {
        var probe = document.createElement('span');
        probe.style.position = 'absolute';
        probe.style.visibility = 'hidden';
        probe.style.whiteSpace = 'pre';
        probe.style.fontFamily = cs.fontFamily;
        probe.style.fontSize = fontPx + 'px';
        probe.style.lineHeight = cs.lineHeight;
        probe.style.letterSpacing = cs.letterSpacing;
        probe.style.fontFeatureSettings = cs.fontFeatureSettings;
        probe.textContent = text;
        el.appendChild(probe);
        var w = probe.getBoundingClientRect().width;
        el.removeChild(probe);
        return w;
    },

    measure: function (elementId) {
        var el = document.getElementById(elementId);
        if (!el) return { cols: 78, rows: 24 };

        var clamp = function (v) { return v < 1 ? 1 : (v > 1000 ? 1000 : v); };
        var target = this._targets[elementId] || 0;
        var wrap = !!this._wraps[elementId];

        // Measure at the base (stylesheet) font, independent of any fit we applied before.
        el.style.fontSize = '';
        var cs = getComputedStyle(el);
        var baseFontPx = parseFloat(cs.fontSize) || 13.5;

        var advance = this._runWidth(el, cs, baseFontPx, '0'.repeat(200)) / 200;

        var lineHeight;
        (function () {
            var p = document.createElement('span');
            p.style.cssText = 'position:absolute;visibility:hidden;white-space:pre';
            p.style.fontFamily = cs.fontFamily; p.style.fontSize = baseFontPx + 'px';
            p.style.lineHeight = cs.lineHeight;
            p.textContent = '0\n0\n0\n0\n0';
            el.appendChild(p); lineHeight = p.getBoundingClientRect().height / 5; el.removeChild(p);
        })();

        if (!advance || advance <= 0) return { cols: 78, rows: 24 };
        if (!lineHeight || lineHeight <= 0) return { cols: 78, rows: 24 };

        var padX = parseFloat(cs.paddingLeft) + parseFloat(cs.paddingRight);
        var padY = parseFloat(cs.paddingTop) + parseFloat(cs.paddingBottom);
        var contentW = el.clientWidth - padX;
        var contentH = el.clientHeight - padY;

        // Fit-to-target: size the font so `target` columns span the width.
        if (target && target > 0) {
            var advanceRatio = advance / baseFontPx;
            var lineRatio = lineHeight / baseFontPx;
            var targetW = contentW - 1;            // a hair inside the box (no sub-pixel scrollbar)
            var fitFont = targetW / target / advanceRatio;
            var growCap = this.growthCap(baseFontPx, lineRatio, contentH);
            if (fitFont > growCap) fitFont = growCap;
            // Closed-loop: glyph advance isn't perfectly linear with size (hinting), so correct
            // downward if the real width overflows. Growth is already bounded by growthCap.
            for (var i = 0; i < 4; i++) {
                if (fitFont <= this.MIN_FONT_PX) { fitFont = this.MIN_FONT_PX; break; }
                var actual = this._runWidth(el, cs, fitFont, '0'.repeat(target));
                if (actual <= targetW) break;
                fitFont = Math.max(this.MIN_FONT_PX, fitFont * (targetW / actual));
            }
            el.style.fontSize = fitFont + 'px';
            var fitLine = lineRatio * fitFont;
            var rows = clamp(Math.floor(contentH / fitLine));
            // Wrapping at the target: the output stops there (GlobalTerminal's track), and so does the width reported.
            if (wrap) return { cols: clamp(target), rows: rows };
            // A capped font leaves room past the target: report the columns that fit, so a fluid
            // layout (laid out at the reported width) reaches the edge instead of stopping at the target.
            var fits = Math.floor(targetW / (this._runWidth(el, cs, fitFont, '0'.repeat(200)) / 200));
            return { cols: clamp(Math.max(target, fits)), rows: rows };
        }

        // No target: natural grid at the base font.
        return {
            cols: clamp(Math.floor(contentW / advance)),
            rows: clamp(Math.floor(contentH / lineHeight))
        };
    },

    // The largest font the fit may grow to: MAX_FONT_PX, or less when the output is too short to show
    // GROW_MIN_ROWS rows at that size, but never less than the base font (growing is what is capped).
    growthCap: function (baseFontPx, lineRatio, contentH) {
        var byHeight = contentH > 0 && lineRatio > 0 ? contentH / this.GROW_MIN_ROWS / lineRatio : this.MAX_FONT_PX;
        return Math.min(this.MAX_FONT_PX, Math.max(baseFontPx, byHeight));
    },

    observe: function (elementId, dotNetRef, target, wrap) {
        var self = this;
        var el = document.getElementById(elementId);
        if (!el) return { dispose: function () { } };

        self._targets[elementId] = target || 0;
        self._wraps[elementId] = !!wrap;

        var last = { cols: 0, rows: 0 };
        var timer = null;
        var disposed = false;

        function fire() {
            // fonts.ready below cannot be cancelled: on a first load it can settle after a terminal that
            // mounted and went at once (/register redirecting to /login) has let go of dotNetRef.
            if (disposed) return;
            // A terminal not on screen (a /client page kept behind) has no size to report; it measures again when shown.
            if (el.getClientRects().length === 0) return;
            var g = self.measure(elementId);
            if (g.cols === last.cols && g.rows === last.rows) return;
            last = g;
            dotNetRef.invokeMethodAsync('OnTerminalResize', g.cols, g.rows);
        }
        function schedule() {
            if (timer) clearTimeout(timer);
            timer = setTimeout(fire, 150);
        }
        self._fire[elementId] = fire;

        var ro = new ResizeObserver(schedule);
        ro.observe(el);

        if (document.fonts && document.fonts.ready) {
            document.fonts.ready.then(fire);
        } else {
            fire();
        }

        return {
            dispose: function () {
                disposed = true;
                if (timer) clearTimeout(timer);
                ro.disconnect();
                delete self._targets[elementId];
                delete self._wraps[elementId];
                delete self._fire[elementId];
            }
        };
    },

    // Live-update the preferred column count, and whether it is also the most reported, and refit
    // immediately (forces a fresh report even if the grid happens to match, so the new font/NAWS take effect).
    setTarget: function (elementId, target, wrap) {
        this._targets[elementId] = target || 0;
        this._wraps[elementId] = !!wrap;
        var fire = this._fire[elementId];
        if (fire) { fire(); } else { this.measure(elementId); }
    }
};
