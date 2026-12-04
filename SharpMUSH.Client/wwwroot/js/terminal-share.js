// The page's side of the terminal sockets this browser's tabs share (terminal-share-worker.js holds them). A
// character's session runs over one socket however many tabs show it: the first tab opens it, the others join.
// SharedTerminalSocket is the C# side.
//
// attach() answers with the socket opened, or joined with the frames the session has sent, or null where there is
// no shared worker (the tab then keeps a socket of its own). Live frames wait here until start(), so the backlog the
// C# side queues comes ahead of them. A tab pings the worker while it lives and lets go of its sockets when it is
// hidden for good (pagehide), so the worker knows when no tab is left.
(function () {
    "use strict";
    window.SharpMUSH = window.SharpMUSH || {};

    // Raised when the messages between the page and the worker change, so a page never talks to a worker of
    // another version still running for older tabs.
    var VERSION = 2;
    var PING_MS = 5000;
    var ATTACH_TIMEOUT_MS = 30000;

    var port = null;
    var nextId = 1;
    var attachments = {};
    var pending = {};

    function workerUrl() {
        return new URL("js/terminal-share-worker.js", document.baseURI).href;
    }

    function connect() {
        if (port !== null) return port;
        if (typeof window.SharedWorker !== "function") return null;
        try {
            var worker = new window.SharedWorker(workerUrl(), { name: "sharpmush-terminal-" + VERSION });
            port = worker.port;
        } catch (e) {
            return null;
        }
        port.onmessage = function (event) { receive(event.data); };
        port.start();
        window.setInterval(function () { port.postMessage({ op: "ping" }); }, PING_MS);
        window.addEventListener("pagehide", function (event) {
            if (event.persisted) return;
            for (var id in attachments) {
                if (Object.prototype.hasOwnProperty.call(attachments, id)) {
                    port.postMessage({ op: "detach", id: Number(id), linger: true });
                }
            }
            attachments = {};
        });
        return port;
    }

    function deliver(id, method, arg) {
        var held = attachments[id];
        if (!held) return;
        if (!held.started) {
            held.queue.push([method, arg]);
            return;
        }
        if (arg === undefined) held.dotnet.invokeMethodAsync(method);
        else held.dotnet.invokeMethodAsync(method, arg);
    }

    function receive(message) {
        if (!message || typeof message.id !== "number") return;
        switch (message.op) {
            case "opened":
            case "failed":
                if (pending[message.id]) pending[message.id](message);
                return;
            case "message":
                deliver(message.id, "Message", message.text);
                return;
            case "holders":
                deliver(message.id, "Holders", message.count);
                return;
            case "closed":
                deliver(message.id, "Closed");
                if (attachments[message.id] && attachments[message.id].started) delete attachments[message.id];
                else if (attachments[message.id]) attachments[message.id].closed = true;
                return;
        }
    }

    window.SharpMUSH.SharedTerminal = {
        // Opens or joins the socket for key at url. Null where the browser has no shared worker.
        attach: function (key, url, dotnet) {
            var p = connect();
            if (p === null) return Promise.resolve(null);
            var id = nextId++;
            attachments[id] = { dotnet: dotnet, started: false, queue: [], closed: false };
            return new Promise(function (resolve) {
                var timer = window.setTimeout(function () { answer({ op: "failed" }); }, ATTACH_TIMEOUT_MS);
                function answer(message) {
                    window.clearTimeout(timer);
                    delete pending[id];
                    var opened = message.op === "opened";
                    if (!opened) {
                        delete attachments[id];
                        p.postMessage({ op: "detach", id: id, linger: false });
                    }
                    resolve({
                        id: id,
                        opened: opened,
                        joined: !!message.joined,
                        token: message.token || null,
                        holders: message.holders || 1,
                        backlog: message.backlog || []
                    });
                }
                pending[id] = answer;
                p.postMessage({ op: "attach", id: id, key: key, url: url });
            });
        },

        // The backlog is queued on the C# side: what arrived since goes after it, then live.
        start: function (id) {
            var held = attachments[id];
            if (!held) return;
            held.started = true;
            var queue = held.queue;
            held.queue = [];
            for (var i = 0; i < queue.length; i++) {
                if (queue[i][1] === undefined) held.dotnet.invokeMethodAsync(queue[i][0]);
                else held.dotnet.invokeMethodAsync(queue[i][0], queue[i][1]);
            }
            if (held.closed) delete attachments[id];
        },

        send: function (id, text) {
            if (port !== null && attachments[id]) port.postMessage({ op: "send", id: id, text: text });
        },

        // The socket stopped answering: the worker closes it for every tab, and each connects again.
        drop: function (id) {
            if (port === null) return;
            delete attachments[id];
            port.postMessage({ op: "drop", id: id });
        },

        // Lets go of this tab's hold; with linger the worker keeps the socket a little while for a page coming back.
        detach: function (id, linger) {
            if (port === null) return;
            delete attachments[id];
            port.postMessage({ op: "detach", id: id, linger: !!linger });
        }
    };
})();
