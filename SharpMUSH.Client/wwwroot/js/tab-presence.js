// Which characters this browser's other tabs are playing, over a BroadcastChannel. Play asks before it connects a
// character on its own, so opening Play in a second tab can say the character is already playing in another one
// instead of quietly opening a second connection. TabPresence is the C# side.
//
// Each tab says which characters it plays (set) and answers a question about one of them (elsewhere). Nothing is
// stored: a closed tab simply stops answering. Without BroadcastChannel, no other tab is ever found.
(function () {
    "use strict";
    window.SharpMUSH = window.SharpMUSH || {};

    var NAME = "sharpmush.play-presence";
    var WAIT_MS = 250;
    var tab = Math.random().toString(36).slice(2) + Date.now().toString(36);
    var playing = {};
    var asks = {};
    var channel = null;

    function open() {
        if (channel !== null) return channel;
        if (typeof window.BroadcastChannel !== "function") return null;
        try { channel = new window.BroadcastChannel(NAME); } catch (e) { return null; }
        channel.onmessage = function (event) {
            var message = event && event.data;
            if (!message || message.from === tab) return;
            if (message.type === "who" && playing[message.key]) {
                channel.postMessage({ type: "here", key: message.key, to: message.from, from: tab });
            } else if (message.type === "here" && message.to === tab && asks[message.key]) {
                asks[message.key](true);
            }
        };
        return channel;
    }

    window.SharpMUSH.TabPresence = {
        // The characters this tab plays now, as keys (the account's character ids).
        set: function (keys) {
            playing = {};
            for (var i = 0; i < (keys || []).length; i++) playing[keys[i]] = true;
            open();
        },

        // Whether another tab of this browser plays the character: true once one answers, false after a short wait.
        elsewhere: function (key) {
            var ch = open();
            if (ch === null || !key) return Promise.resolve(false);
            return new Promise(function (resolve) {
                var done = false;
                var timer = window.setTimeout(function () { finish(false); }, WAIT_MS);
                function finish(found) {
                    if (done) return;
                    done = true;
                    window.clearTimeout(timer);
                    delete asks[key];
                    resolve(found);
                }
                asks[key] = finish;
                ch.postMessage({ type: "who", key: key, from: tab });
            });
        }
    };
})();
