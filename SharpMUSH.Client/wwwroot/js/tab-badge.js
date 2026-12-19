// The unread mark on the browser tab: while the tab is out of sight, each new line Play hears, and each rise in the
// mail or an application's unread count, marks it (TabBadge is the C# side). The mark is a dot on the tab's icon, the count (or a dot) in front of the tab's title, and the
// installed app's icon badge where the browser has one. It clears once the tab is back in front.
//
// Tabs showing the same character share its connection (terminal-share.js), and are one place to the player: while
// one of them is in front, what arrives marks none of the others, and bringing one to the front clears the others'
// marks. Each tab tells the shared connection whether it is in front.
//
// There is no standard for marking a tab's icon: the icon is drawn again as an SVG, with the dot, and the page's icon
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
    var plainType = null;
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

    // The picture at url as a data: address, so the drawing can hold it: an SVG used as an icon loads nothing from
    // elsewhere. Fails for a picture on another site that does not allow it to be read.
    function inline(url) {
        return fetch(url, { mode: "cors", credentials: "omit" }).then(function (response) {
            if (!response.ok) throw new Error("icon " + response.status);
            var type = (response.headers.get("content-type") || "").split(";")[0].trim();
            if (type.indexOf("image/") !== 0) throw new Error("not a picture");
            return response.arrayBuffer().then(function (bytes) {
                var view = new Uint8Array(bytes), text = "";
                for (var i = 0; i < view.length; i += 0x8000)
                    text += String.fromCharCode.apply(null, view.subarray(i, i + 0x8000));
                return "data:" + type + ";base64," + btoa(text);
            });
        });
    }

    function escapeAttribute(text) {
        return text.replace(/&/g, "&amp;").replace(/"/g, "&quot;").replace(/</g, "&lt;");
    }

    // The icon (picture, a data: address, or none for the dot alone) with the dot in its bottom right corner, cut
    // clear of the icon so it reads on any picture. The drawing is an SVG, so the dot stays sharp at any size the
    // browser draws the icon, and an SVG icon stays sharp beneath it.
    function compose(picture) {
        function n(value) { return +value.toFixed(2); }
        var r = n(size * 0.22), x = n(size - r - 1), y = x, gap = n(r + size * 0.07);
        var svg = '<svg xmlns="http://www.w3.org/2000/svg" width="' + size + '" height="' + size + '" viewBox="0 0 ' + size + ' ' + size + '">';
        if (picture) {
            svg += '<mask id="cut"><rect width="' + size + '" height="' + size + '" fill="#fff"/>'
                + '<circle cx="' + x + '" cy="' + y + '" r="' + gap + '" fill="#000"/></mask>'
                + '<image href="' + escapeAttribute(picture) + '" width="' + size + '" height="' + size + '" mask="url(#cut)"/>';
        }
        svg += '<circle cx="' + x + '" cy="' + y + '" r="' + r + '" fill="' + escapeAttribute(dotColour()) + '"/></svg>';
        return "data:image/svg+xml," + encodeURIComponent(svg);
    }

    // The game's icon with the dot. The game's icon may be on another site that will not let it be read; then the
    // SharpMUSH logo carries the dot, and failing that the dot stands alone.
    function drawIcon(url) {
        var fallback = new URL("assets/Logo.svg", document.baseURI).href;
        return inline(url)
            .catch(function () { return inline(fallback); })
            .then(compose, function () { return compose(null); });
    }

    function showIcon() {
        var link = iconLink();
        if (!link) return;
        if (plainIcon === null) { plainIcon = link.href; plainType = link.getAttribute("type"); }
        if (drawn) { if (link.href !== drawn) { link.setAttribute("type", "image/svg+xml"); link.href = drawn; } return; }
        if (drawing) return;
        drawing = drawIcon(plainIcon).then(function (url) {
            drawing = null;
            drawn = url;
            // Cleared while it was being drawn, the plain icon stays.
            if (marked && iconLink()) { iconLink().setAttribute("type", "image/svg+xml"); iconLink().href = url; }
        });
    }

    function hideIcon() {
        var link = iconLink();
        if (!link || plainIcon === null || link.href === plainIcon) return;
        if (plainType === null) link.removeAttribute("type"); else link.setAttribute("type", plainType);
        link.href = plainIcon;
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
        // The app badge belongs to the installed app, not the page: one set before a reload is still shown.
        hideAppBadge();
        if (!marked) return;
        marked = false;
        count = 0;
        hideIcon();
        writeTitle();
    }

    function shared() {
        return window.SharpMUSH.SharedTerminal || null;
    }

    // Whether another tab sharing this tab's connection is in front: what arrives is in front of the player there.
    function seenElsewhere() {
        var terminal = shared();
        return !!(terminal && terminal.seenElsewhere());
    }

    function onFrontChanged() {
        var front = inFront();
        if (front) clear();
        var terminal = shared();
        if (terminal) terminal.front(front);
    }

    document.addEventListener("visibilitychange", onFrontChanged);
    window.addEventListener("focus", onFrontChanged);
    window.addEventListener("blur", onFrontChanged);
    window.addEventListener("pageshow", onFrontChanged);

    window.SharpMUSH.TabBadge = {
        // Something new arrived, `n` of it (one line, or how far mail's or an application's unread count rose): marks
        // the tab, adding n to its count when counts, unless the tab, or another tab showing the same character, is in
        // front. False when one was.
        note: function (counts, n) {
            if (inFront() || seenElsewhere()) return false;
            watchTitle();
            marked = true;
            if (counts) count += n > 0 ? Math.floor(n) : 1;
            showIcon();
            writeTitle();
            showAppBadge();
            return true;
        },

        // Takes the mark away now, as coming back to the tab does, or as another tab showing the same character
        // coming to the front does.
        clear: clear,

        // Whether this tab is in front, for the shared connection to tell the other tabs that hold it.
        inFront: inFront,

        // What the mark holds, for tests: whether it is shown and its count.
        state: function () { return { marked: marked, count: count }; }
    };
})();
