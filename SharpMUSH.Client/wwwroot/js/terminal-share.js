// The page's side of the terminal sockets this browser's tabs share (terminal-share-worker.js holds them). A
// character's session runs over one socket however many tabs show it: the first tab opens it, the others join.
// SharedTerminalSocket is the C# side.
//
// attach() answers with the socket opened, or joined with the frames the session has sent. A socket nobody shares (no
// key, or a browser without shared workers) is held here in the page instead, through the same messages, so a socket
// given up while still opening is closed: a browser opens one socket to a server at a time, and one left opening (a
// phone that changed networks under it) would hold up every later one. Live frames wait here until start(), so the backlog the
// C# side queues comes ahead of them. A tab pings the worker while it lives and lets go of its sockets when it is
// hidden for good (pagehide), so the worker knows when no tab is left.
(function () {
    "use strict";
    window.SharpMUSH = window.SharpMUSH || {};

    // Raised when the messages between the page and the worker change, so a page never talks to a worker of
    // another version still running for older tabs.
    var VERSION = 4;
    var PING_MS = 5000;
    var ATTACH_TIMEOUT_MS = 30000;

    var port = null;
    var local = null;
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
                if (Object.prototype.hasOwnProperty.call(attachments, id) && attachments[id].port === port) {
                    port.postMessage({ op: "detach", id: Number(id), linger: true });
                    delete attachments[id];
                }
            }
        });
        return port;
    }

    // Sockets of the tab's own, answering as the worker does.
    function localPort() {
        if (local !== null) return local;
        var sockets = {};
        var reply = function (message) { receive(message); };
        local = {
            postMessage: function (message) {
                switch (message.op) {
                    case "attach": {
                        var id = message.id;
                        var ws;
                        try {
                            ws = new WebSocket(message.url);
                        } catch (e) {
                            reply({ op: "failed", id: id });
                            return;
                        }
                        var held = { ws: ws, opened: false };
                        sockets[id] = held;
                        ws.onopen = function () {
                            held.opened = true;
                            reply({ op: "opened", id: id, joined: false, token: null, holders: 1, backlog: [], heard: [] });
                        };
                        ws.onmessage = function (event) {
                            if (typeof event.data === "string") reply({ op: "message", id: id, text: event.data });
                        };
                        ws.onclose = function () {
                            if (sockets[id] !== held) return;
                            delete sockets[id];
                            reply(held.opened ? { op: "closed", id: id } : { op: "failed", id: id });
                        };
                        return;
                    }
                    case "send": {
                        var open = sockets[message.id];
                        if (!open || open.ws.readyState !== 1) {
                            reply({ op: "closed", id: message.id });
                            // The page's own socket can say so at once: the C# side keeps the line for the next socket.
                            throw new Error("The connection is closed.");
                        }
                        open.ws.send(message.text);
                        return;
                    }
                    case "detach":
                    case "drop": {
                        var gone = sockets[message.id];
                        if (!gone) return;
                        delete sockets[message.id];
                        try { gone.ws.close(message.op === "drop" ? 4000 : 1000); } catch (e) { /* already closing */ }
                        return;
                    }
                }
            }
        };
        return local;
    }

    // Whether this tab is in front, as the tab's unread mark judges it.
    function inFrontNow() {
        var badge = window.SharpMUSH.TabBadge;
        return !!(badge && badge.inFront());
    }

    function portOf(id) {
        var held = attachments[id];
        return held ? held.port : null;
    }

    function deliver(id, method) {
        var held = attachments[id];
        if (!held) return;
        var call = Array.prototype.slice.call(arguments, 1);
        if (!held.started) {
            held.queue.push(call);
            return;
        }
        held.dotnet.invokeMethodAsync.apply(held.dotnet, call);
    }

    function receive(message) {
        if (!message || typeof message.id !== "number") return;
        switch (message.op) {
            case "opened":
            case "failed":
                if (pending[message.id]) pending[message.id](message);
                return;
            case "message":
                // heard: another tab holding the socket sounds, notifies and keeps the log for this frame.
                deliver(message.id, "Message", message.text, !!message.heard);
                return;
            case "holders":
                deliver(message.id, "Holders", message.count);
                return;
            case "fronts":
                // How many other tabs holding this socket are in front (tab-badge.js reads it).
                if (attachments[message.id]) attachments[message.id].othersInFront = message.count;
                return;
            case "seen":
                // Another tab holding this socket came to the front: what this tab marked was seen there.
                // A hold this tab let go of since says nothing about what it marks now.
                if (attachments[message.id] && window.SharpMUSH.TabBadge) window.SharpMUSH.TabBadge.clear();
                return;
            case "closed":
                deliver(message.id, "Closed");
                if (attachments[message.id] && attachments[message.id].started) delete attachments[message.id];
                else if (attachments[message.id]) attachments[message.id].closed = true;
                return;
        }
    }

    window.SharpMUSH.SharedTerminal = {
        // Opens or joins the socket for key at url; with no key, or no shared worker, opens one of the tab's own.
        // ticket names the C# socket asking, for abandon.
        attach: function (key, url, dotnet, ticket) {
            var p = (key === null || key === undefined) ? localPort() : (connect() || localPort());
            var id = nextId++;
            attachments[id] = { dotnet: dotnet, port: p, started: false, queue: [], closed: false, ticket: ticket };
            return new Promise(function (resolve) {
                var timer = window.setTimeout(function () { answer({ op: "failed" }); }, ATTACH_TIMEOUT_MS);
                function answer(message) {
                    window.clearTimeout(timer);
                    delete pending[id];
                    var opened = message.op === "opened";
                    if (!opened) {
                        delete attachments[id];
                        p.postMessage({ op: "detach", id: id, linger: false });
                    } else {
                        p.postMessage({ op: "front", id: id, front: inFrontNow() });
                    }
                    resolve({
                        id: id,
                        opened: opened,
                        joined: !!message.joined,
                        token: message.token || null,
                        holders: message.holders || 1,
                        backlog: message.backlog || [],
                        heard: message.heard || []
                    });
                }
                answer.ticket = ticket;
                pending[id] = answer;
                p.postMessage({ op: "attach", id: id, key: key, url: url });
            });
        },

        // The C# socket named by ticket stopped waiting for its attach (its try timed out, or a new one was asked
        // for): it fails now and lets go of its hold, so a socket still opening that no one waits for closes, rather
        // than the next attach joining it or queueing behind it.
        abandon: function (ticket) {
            for (var id in pending) {
                if (Object.prototype.hasOwnProperty.call(pending, id) && pending[id].ticket === ticket) pending[id]({ op: "failed" });
            }
            // An attach that opened while the C# socket was giving up: its answer never reached anyone, so its hold
            // is let go here (an attachment is started only by the socket that got its answer).
            for (var held in attachments) {
                if (!Object.prototype.hasOwnProperty.call(attachments, held)) continue;
                var attachment = attachments[held];
                if (attachment.ticket !== ticket || attachment.started) continue;
                delete attachments[held];
                attachment.port.postMessage({ op: "detach", id: Number(held), linger: false });
            }
        },

        // The backlog is queued on the C# side: what arrived since goes after it, then live.
        start: function (id) {
            var held = attachments[id];
            if (!held) return;
            held.started = true;
            var queue = held.queue;
            held.queue = [];
            for (var i = 0; i < queue.length; i++) held.dotnet.invokeMethodAsync.apply(held.dotnet, queue[i]);
            if (held.closed) delete attachments[id];
        },

        // This tab came to the front or went out of sight: the worker tells the other tabs holding the same sockets.
        front: function (front) {
            for (var id in attachments) {
                if (Object.prototype.hasOwnProperty.call(attachments, id)) attachments[id].port.postMessage({ op: "front", id: Number(id), front: !!front });
            }
        },

        // Whether another tab holding one of this tab's sockets is in front.
        seenElsewhere: function () {
            for (var id in attachments) {
                if (Object.prototype.hasOwnProperty.call(attachments, id) && attachments[id].othersInFront > 0) return true;
            }
            return false;
        },

        send: function (id, text) {
            var p = portOf(id);
            if (p !== null) p.postMessage({ op: "send", id: id, text: text });
        },

        // The socket stopped answering: the worker closes it for every tab, and each connects again.
        drop: function (id) {
            var p = portOf(id);
            if (p === null) return;
            delete attachments[id];
            p.postMessage({ op: "drop", id: id });
        },

        // Lets go of this tab's hold; with linger the worker keeps the socket a little while for a page coming back.
        detach: function (id, linger) {
            var p = portOf(id);
            if (p === null) return;
            delete attachments[id];
            p.postMessage({ op: "detach", id: id, linger: !!linger });
        }
    };
})();
