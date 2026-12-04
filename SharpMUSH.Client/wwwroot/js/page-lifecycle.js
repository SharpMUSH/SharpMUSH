// Tells the portal when the page comes back to the front and when the network goes or comes back (PageLifecycle is
// the C# side). A phone that leaves the browser for another app freezes the page: its timers stop, and its sockets
// may have died meanwhile without the page hearing. Coming back is when a terminal checks its socket.
(function () {
    "use strict";
    window.SharpMUSH = window.SharpMUSH || {};

    var listener = null;
    var away = document.visibilityState === "hidden";

    function returned() {
        if (listener !== null) listener.invokeMethodAsync("PageReturned");
    }

    function hidden() {
        if (listener !== null) listener.invokeMethodAsync("PageHidden");
    }

    // Only where the page has the target to listen on (not every host that runs this script does).
    function on(target, name, handler) {
        if (target && typeof target.addEventListener === "function") target.addEventListener(name, handler);
    }

    function network(online) {
        if (listener !== null) listener.invokeMethodAsync("NetworkChanged", online);
    }

    on(document, "visibilitychange", function () {
        if (document.visibilityState === "hidden") {
            away = true;
            hidden();
            return;
        }
        if (!away) return;
        away = false;
        returned();
    });
    // From the back/forward cache: the page never unloaded, but its sockets did not survive.
    on(window, "pageshow", function (event) {
        if (event.persisted) returned();
    });
    // The Page Lifecycle API's resume, after a frozen page thaws (Chrome), which can happen without a visibility change.
    // Chrome can thaw a page that is still hidden: that is not coming back, and the visibility change will say when it is.
    on(document, "resume", function () {
        if (document.visibilityState === "hidden") return;
        away = false;
        returned();
    });
    on(document, "freeze", function () {
        away = true;
        hidden();
    });
    // A window in front again on a desktop, behind another that hid it only in part.
    on(window, "focus", returned);
    on(window, "online", function () { network(true); });
    on(window, "offline", function () { network(false); });

    window.SharpMUSH.PageLifecycle = {
        // Starts telling dotnet; answers whether the browser has a network and the page is in front now.
        start: function (dotnet) {
            listener = dotnet;
            return { online: navigator.onLine !== false, visible: document.visibilityState !== "hidden" };
        }
    };
})();
