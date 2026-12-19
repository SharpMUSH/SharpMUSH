// The unread mark on the browser tab: while the tab is out of sight, each new line Play hears, and each rise in the
// mail or an application's unread count, marks it (TabBadge is the C# side). The mark is a dot on the tab's icon, the count (or a dot) in front of the tab's title, and the
// installed app's icon badge where the browser has one. It clears once the tab is back in front.
//
// There is no standard for marking a tab's icon: the icon is redrawn on a canvas, with the dot, and the page's icon
// link pointed at the drawing. Chrome, Edge and Firefox show the change at once; Safari keeps the icon it first read,
// so there only the title and the app badge show the mark. The app badge (navigator.setAppBadge) shows only for an
// installed app.
(function () {
    "use strict";
    window.SharpMUSH = window.SharpMUSH || {};

    var size = 64;
    var count = 0;
    var marked = false;
    // The icon link's address before it was marked, and the drawing of the icon with the dot, once made.
    var plainIcon = null;
    var drawn = null;
    var drawing = null;
    // The title the page set, and the one written over it, so a title the page sets later is taken as its own.
    var baseTitle = null;
    var written = null;
    var watching = false;

    function inFront() {
        return document.visibilityState === "visible" && (typeof document.hasFocus !== "function" || document.hasFocus());
    }

    function iconLink() {
        return document.querySelector("link[rel~='icon']");
    }

    // The dot's colour: the portal's unread colour, as the rail's mail badge has it.
    function dotColour() {
        var colour = getComputedStyle(document.documentElement).getPropertyValue("--unread-alert").trim();
        return colour || "#ff8a8a";
    }

    function loadImage(url) {
        return new Promise(function (done, fail) {
            var img = new Image();
            // An icon on another site can be drawn only if that site allows it; one that does not falls back below.
            img.crossOrigin = "anonymous";
            img.onload = function () { done(img); };
            img.onerror = fail;
            img.src = url;
        });
    }

    // img (none, and only the dot) with the dot in its bottom right corner, cut clear of the icon so it reads on any
    // picture, as a data: address. Throws when img cannot be drawn (another site's, or a picture the browser will not paint).
    function paint(img) {
        var canvas = document.createElement("canvas");
        canvas.width = canvas.height = size;
        var ctx = canvas.getContext("2d");
        if (img) ctx.drawImage(img, 0, 0, size, size);
        var r = size * 0.22, x = size - r - 1, y = size - r - 1;
        ctx.globalCompositeOperation = "destination-out";
        ctx.beginPath(); ctx.arc(x, y, r + size * 0.07, 0, Math.PI * 2); ctx.fill();
        ctx.globalCompositeOperation = "source-over";
        ctx.fillStyle = dotColour();
        ctx.beginPath(); ctx.arc(x, y, r, 0, Math.PI * 2); ctx.fill();
        return canvas.toDataURL("image/png");
    }

    // The game's icon with the dot. The game's icon may be on another site that will not let it be drawn; then the
    // SharpMUSH logo carries the dot, and failing that the dot stands alone.
    function drawIcon(url) {
        var fallback = new URL("assets/Logo.svg", document.baseURI).href;
        function tryDraw(src) {
            return loadImage(src).then(function (img) { return paint(img); });
        }
        return tryDraw(url)
            .catch(function () { return tryDraw(fallback); })
            .catch(function () { return paint(null); });
    }

    function showIcon() {
        var link = iconLink();
        if (!link) return;
        if (plainIcon === null) plainIcon = link.href;
        if (drawn) { if (link.href !== drawn) link.href = drawn; return; }
        if (drawing) return;
        drawing = drawIcon(plainIcon).then(function (url) {
            drawing = null;
            drawn = url;
            // Cleared while it was being drawn, the plain icon stays.
            if (marked && iconLink()) iconLink().href = url;
        });
    }

    function hideIcon() {
        var link = iconLink();
        if (link && plainIcon !== null && link.href !== plainIcon) link.href = plainIcon;
    }

    // What goes in front of the page's title: the count, at most 99+, or a dot when nothing counted arrived.
    function lead() {
        if (!marked) return "";
        if (count > 0) return "(" + (count > 99 ? "99+" : count) + ") ";
        return "\u2022 ";
    }

    function writeTitle() {
        // A title the page set since the last one written here is the page's own.
        if (baseTitle === null || (written !== null && document.title !== written)) baseTitle = document.title;
        var wanted = lead() + baseTitle;
        if (document.title === wanted) { written = wanted; return; }
        written = wanted;
        document.title = wanted;
    }

    // The page sets its own title as it moves between pages: that title is kept as the one the mark goes in front of.
    function watchTitle() {
        if (watching || !document.head || typeof MutationObserver !== "function") return;
        watching = true;
        new MutationObserver(function () {
            if (document.title !== written) writeTitle();
        }).observe(document.head, { subtree: true, childList: true, characterData: true });
    }

    function showAppBadge() {
        if (typeof navigator.setAppBadge !== "function") return;
        try {
            var shown = count > 0 ? navigator.setAppBadge(count) : navigator.setAppBadge();
            Promise.resolve(shown).catch(function () { });
        } catch (e) { /* not an installed app */ }
    }

    function hideAppBadge() {
        if (typeof navigator.clearAppBadge !== "function") return;
        try { Promise.resolve(navigator.clearAppBadge()).catch(function () { }); } catch (e) { /* not an installed app */ }
    }

    function clear() {
        if (!marked) return;
        marked = false;
        count = 0;
        hideIcon();
        writeTitle();
        hideAppBadge();
    }

    function clearIfInFront() {
        if (!inFront()) return;
        // The installed app's badge can outlast the page that set it, so it goes even when this page marked nothing.
        if (!marked) hideAppBadge();
        clear();
    }

    document.addEventListener("visibilitychange", clearIfInFront);
    window.addEventListener("focus", clearIfInFront);
    window.addEventListener("pageshow", clearIfInFront);

    window.SharpMUSH.TabBadge = {
        // Something new arrived, `n` of it (one line, or how far mail's or an application's unread count rose): marks
        // the tab, adding n to its count when counts, unless the tab is in front. False when it was in front.
        note: function (counts, n) {
            if (inFront()) return false;
            watchTitle();
            marked = true;
            if (counts) count += n > 0 ? Math.floor(n) : 1;
            showIcon();
            writeTitle();
            showAppBadge();
            return true;
        },

        // Takes the mark away now, as coming back to the tab does.
        clear: clear,

        // What the mark holds, for tests: whether it is shown and its count.
        state: function () { return { marked: marked, count: count }; }
    };
})();
