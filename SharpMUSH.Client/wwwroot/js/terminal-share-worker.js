// A shared worker holding the terminal sockets this browser's tabs share: one socket per key (the server, the
// presence class and the character), whichever tabs show it. terminal-share.js is each page's side.
//
// The first tab to attach a key opens the socket and talks to the server as a tab of its own would (its hello or
// resume, its login). A tab attaching while that socket is open joins it, once the first frame has gone (the server
// reads anything ahead of it as a command at the login screen): it gets the session's latest resume token
// frame and the frames since the socket opened (at most BACKLOG of them), then every frame as it comes. Every tab's
// lines go out on the socket. When the last tab lets go the socket closes, after LINGER_MS when a page was only
// going away (a reload comes back to it). A tab that stops pinging is taken to have gone: it is told its hold was let
// go, so a page that was only frozen (a phone in another app) reconnects when it wakes rather than talking to nothing.
// A tab that finds the socket dead (its ping went unanswered) drops it for every tab, which all connect again.
//
// The reads the portal repeats for a character (shared-polls.js) run here too, once for the browser's tabs.
"use strict";

importScripts("shared-polls.js");

var BACKLOG = 1000;
var LINGER_MS = 10000;
var STALE_MS = 20000;

// key -> { key, url, ws, opener, holders: [{ port, id, front }], backlog: [{ text, heard }], token, tokenFrame,
//          waiting: [fn], linger, opened, greeted }
var sessions = {};
// port -> last time it was heard from
var ports = new Map();

var polls = self.SharpMUSHSharedPolls({
    fetch: function (url, init) { return fetch(url, init); },
    setInterval: function (fn, ms) { return setInterval(fn, ms); },
    clearInterval: function (id) { clearInterval(id); },
    now: function () { return Date.now(); }
});

function frameType(text) {
    if (typeof text !== "string" || text.charAt(0) !== "{") return null;
    try {
        var frame = JSON.parse(text);
        return frame && typeof frame.type === "string" ? frame : null;
    } catch (e) {
        return null;
    }
}

function post(holder, message) {
    message.id = holder.id;
    try { holder.port.postMessage(message); } catch (e) { /* the page is gone: reaped on the next sweep */ }
}

function announce(session) {
    for (var i = 0; i < session.holders.length; i++) {
        post(session.holders[i], { op: "holders", count: session.holders.length });
    }
    fronts(session);
}

// Tells each tab how many of the others holding the socket are in front, for the tab's unread mark.
function fronts(session) {
    var inFront = 0;
    for (var i = 0; i < session.holders.length; i++) if (session.holders[i].front) inFront++;
    for (var j = 0; j < session.holders.length; j++) {
        post(session.holders[j], { op: "fronts", count: inFront - (session.holders[j].front ? 1 : 0) });
    }
}

// The one tab that sounds, notifies and keeps the saved log for a frame, so tabs showing one character do it once: a
// tab in front if there is one (there the player sees the line, and an out-of-sight sound stays quiet), else the
// longest holding. Every tab still shows every frame.
// A tab still waiting for its answer reads the frame in its backlog, as heard, so it is never the one.
function keeper(session) {
    var first = null;
    for (var i = 0; i < session.holders.length; i++) {
        var holder = session.holders[i];
        if (!holder.answered) continue;
        if (holder.front) return holder;
        if (first === null) first = holder;
    }
    return first;
}

// The frames a joining tab needs: the resume token frame says what the socket server reads and which session this
// is; the rest is the session's output, each with whether a tab has heard it (alerted and logged it). Neither
// reattached nor bye is kept: they are answers to the tab that opened.
function remember(session, text, heard) {
    var frame = frameType(text);
    if (frame !== null) {
        if (frame.type === "resumeToken") {
            session.token = typeof frame.token === "string" ? frame.token : null;
            session.tokenFrame = text;
            return;
        }
        if (frame.type === "reattached" || frame.type === "bye" || frame.type === "pong") return;
    }
    session.backlog.push({ text: text, heard: heard });
    if (session.backlog.length > BACKLOG) session.backlog.splice(0, session.backlog.length - BACKLOG);
}

function join(session, port, id) {
    if (session.linger !== null) {
        clearTimeout(session.linger);
        session.linger = null;
    }
    var holder = { port: port, id: id, answered: false };
    session.holders.push(holder);
    var reply = function () {
        holder.answered = true;
        var backlog = session.tokenFrame !== null ? [session.tokenFrame] : [];
        var heard = session.tokenFrame !== null ? [true] : [];
        for (var i = 0; i < session.backlog.length; i++) {
            backlog.push(session.backlog[i].text);
            heard.push(session.backlog[i].heard);
            // A frame that came while no tab held the socket (a reload's linger) is this tab's to alert for.
            session.backlog[i].heard = true;
        }
        post(holder, {
            op: "opened",
            joined: true,
            token: session.token,
            holders: session.holders.length,
            backlog: backlog,
            heard: heard
        });
        announce(session);
    };
    if (session.ws.readyState === 1 && session.greeted) reply();
    else session.waiting.push(reply);
}

function open(key, url, port, id) {
    var ws;
    try {
        ws = new WebSocket(url);
    } catch (e) {
        post({ port: port, id: id }, { op: "failed" });
        return;
    }
    var opener = { port: port, id: id, answered: false };
    var session = {
        key: key, url: url, ws: ws, opener: opener, holders: [opener], backlog: [], token: null, tokenFrame: null,
        waiting: [], linger: null, opened: false, greeted: false
    };
    sessions[key] = session;

    ws.onopen = function () {
        session.opened = true;
        opener.answered = true;
        post(opener, { op: "opened", joined: false, token: null, holders: session.holders.length, backlog: [] });
        announce(session);
    };
    ws.onmessage = function (event) {
        if (typeof event.data !== "string") return;
        var keeps = keeper(session);
        remember(session, event.data, keeps !== null);
        for (var i = 0; i < session.holders.length; i++) {
            post(session.holders[i], { op: "message", text: event.data, heard: session.holders[i] !== keeps });
        }
    };
    ws.onclose = function () {
        if (sessions[key] === session) delete sessions[key];
        if (session.linger !== null) clearTimeout(session.linger);
        // A tab still waiting for its answer hears that the socket failed; the others, that it closed.
        for (var i = 0; i < session.holders.length; i++) {
            post(session.holders[i], session.holders[i].answered ? { op: "closed" } : { op: "failed" });
        }
        session.holders = [];
    };
}

// The opener's first frame has gone: the tabs that joined meanwhile may talk on the socket now.
function greet(session) {
    session.greeted = true;
    var waiting = session.waiting;
    session.waiting = [];
    for (var i = 0; i < waiting.length; i++) waiting[i]();
}

function find(port, id) {
    for (var key in sessions) {
        if (!Object.prototype.hasOwnProperty.call(sessions, key)) continue;
        var session = sessions[key];
        for (var i = 0; i < session.holders.length; i++) {
            if (session.holders[i].port === port && session.holders[i].id === id) return { session: session, index: i };
        }
    }
    return null;
}

function letGo(session, index, linger) {
    var holder = session.holders.splice(index, 1)[0];
    // The opener went before its first frame: no one will send it, so the socket closes and the tabs waiting on it
    // open one of their own.
    if (holder === session.opener && !session.greeted) {
        try { session.ws.close(1000, "The opening tab went"); } catch (e) { /* already closing */ }
        return;
    }
    if (session.holders.length > 0) {
        announce(session);
        return;
    }
    var close = function () {
        session.linger = null;
        if (session.holders.length === 0) {
            if (sessions[session.key] === session) delete sessions[session.key];
            try { session.ws.close(1000, "No tab holds the session"); } catch (e) { /* already closing */ }
        }
    };
    if (linger) session.linger = setTimeout(close, LINGER_MS);
    else close();
}

// The socket stopped answering: every tab holding it hears it closed and connects again, to a socket of its own making.
function drop(session) {
    if (sessions[session.key] === session) delete sessions[session.key];
    if (session.linger !== null) clearTimeout(session.linger);
    var holders = session.holders;
    session.holders = [];
    for (var i = 0; i < holders.length; i++) post(holders[i], holders[i].answered ? { op: "closed" } : { op: "failed" });
    try { session.ws.close(4000, "Stopped answering"); } catch (e) { /* already closing */ }
}

function handle(port, message) {
    ports.set(port, Date.now());
    if (!message) return;
    switch (message.op) {
        case "ping":
            // The page asks whether this worker is still there: a worker the browser ended answers nothing.
            try { port.postMessage({ op: "pong" }); } catch (e) { /* the page is gone */ }
            return;
        case "attach": {
            var session = sessions[message.key];
            if (session && session.url === message.url && (session.ws.readyState === 0 || session.ws.readyState === 1)) {
                join(session, port, message.id);
            } else {
                open(message.key, message.url, port, message.id);
            }
            return;
        }
        case "send": {
            var held = find(port, message.id);
            // A hold this worker let go of (the page slept past STALE_MS) or a socket already gone: the tab learns it
            // is closed, so it connects again rather than typing into nothing.
            if (!held || held.session.ws.readyState !== 1) {
                post({ port: port, id: message.id }, { op: "closed" });
                return;
            }
            held.session.ws.send(message.text);
            if (!held.session.greeted && held.session.holders[held.index] === held.session.opener) greet(held.session);
            return;
        }
        case "front": {
            // A tab came to the front or went out of sight. One that came to the front saw what the others marked.
            var shown = find(port, message.id);
            if (!shown) return;
            var holder = shown.session.holders[shown.index];
            var was = !!holder.front;
            holder.front = !!message.front;
            if (holder.front && !was) {
                for (var i = 0; i < shown.session.holders.length; i++) {
                    if (shown.session.holders[i] !== holder) post(shown.session.holders[i], { op: "seen" });
                }
            }
            fronts(shown.session);
            return;
        }
        case "drop": {
            var dead = find(port, message.id);
            if (dead) drop(dead.session);
            return;
        }
        case "detach": {
            var holding = find(port, message.id);
            if (holding) letGo(holding.session, holding.index, !!message.linger);
            return;
        }
        case "watch":
            polls.watch(port, message.id, message.key, message.url, message.every, message.token);
            return;
        case "refresh":
            polls.refresh(port, message.id, message.token, message.within);
            return;
        case "unwatch":
            polls.unwatch(port, message.id);
            return;
        case "forget":
            polls.forget(port);
            return;
    }
}

// A page that crashed or was killed never says it went: when it stops pinging, its holds are let go.
function sweep() {
    var now = Date.now();
    ports.forEach(function (seen, port) {
        if (now - seen < STALE_MS) return;
        ports.delete(port);
        polls.forget(port);
        // Queued on the port: a frozen page reads it when it wakes and watches again.
        try { port.postMessage({ op: "forgotten" }); } catch (e) { /* gone */ }
        for (var key in sessions) {
            if (!Object.prototype.hasOwnProperty.call(sessions, key)) continue;
            var session = sessions[key];
            for (var i = session.holders.length - 1; i >= 0; i--) {
                if (session.holders[i].port !== port) continue;
                // Queued on the port: a frozen page reads it when it wakes.
                post(session.holders[i], { op: "closed" });
                letGo(session, i, true);
            }
        }
    });
}

setInterval(sweep, STALE_MS / 4);

self.onconnect = function (event) {
    var port = event.ports[0];
    ports.set(port, Date.now());
    port.onmessage = function (message) { handle(port, message.data); };
    port.start();
};
