// Play's sounds and notifications: the sound and browser notification an alert rule raises, and the notification
// sound a kind of line (pages, channel lines, the rest) plays. TerminalAlerts is the C# side.
//
// The portal's own sounds are made here with Web Audio, so there are no files to fetch or license. A sound from a
// sound pack the game installed is named by its address on this site (a path starting with one "/"): it is fetched
// and decoded once, then kept. A burst of matching lines
// (a replay after a reconnect, a busy channel) plays one sound, not one for each line: a rule's sound inside
// minGapMs of the last sound is skipped, and a kind of line plays again only once it has been quiet for the
// player's quiet time (cue). A notification is raised only while the tab is not in front, and each rule's
// replaces the one before it (the rule's id is its tag), so a burst leaves one.
(function () {
    "use strict";
    window.SharpMUSH = window.SharpMUSH || {};

    var context = null;
    var lastSound = -Infinity;
    // When each kind of line last arrived while it could sound, for cue's quiet time.
    var lastCue = {};
    // Two sounds of different kinds closer than this play as one.
    var cueGapMs = 300;
    // When a pack sound waiting on its file last started, so sounds that waited on the same file start as one.
    var lastLate = -Infinity;

    function audio() {
        if (context) return context;
        var Ctor = window.AudioContext || window.webkitAudioContext;
        if (!Ctor) return null;
        try { context = new Ctor(); } catch (e) { context = null; }
        return context;
    }

    // One soft note: a wave (a sine unless named) that rises quickly and dies away, so it never clicks. glide, when
    // given, is the frequency the note slides to by its end. level scales its loudness, from 0 to 1.
    function note(ctx, frequency, at, length, peak, level, type, glide) {
        var osc = ctx.createOscillator();
        var gain = ctx.createGain();
        osc.type = type || "sine";
        osc.frequency.setValueAtTime(frequency, at);
        if (glide) osc.frequency.exponentialRampToValueAtTime(glide, at + length);
        gain.gain.setValueAtTime(0.0001, at);
        gain.gain.exponentialRampToValueAtTime(Math.max(peak * level, 0.0002), at + 0.015);
        gain.gain.exponentialRampToValueAtTime(0.0001, at + length);
        osc.connect(gain).connect(ctx.destination);
        osc.start(at);
        osc.stop(at + length + 0.02);
    }

    // The names are HighlightSound's, PlayPreferences.SoundNames' but None.
    var sounds = {
        Chime: function (ctx, t, v) { note(ctx, 659.25, t, 0.35, 0.18, v); note(ctx, 987.77, t + 0.12, 0.5, 0.15, v); },
        Ping: function (ctx, t, v) { note(ctx, 1318.5, t, 0.25, 0.14, v); },
        Knock: function (ctx, t, v) { note(ctx, 196, t, 0.12, 0.3, v); note(ctx, 196, t + 0.16, 0.12, 0.3, v); },
        Bell: function (ctx, t, v) { note(ctx, 880, t, 1.1, 0.12, v, "triangle"); note(ctx, 1760, t, 0.6, 0.04, v); },
        Pop: function (ctx, t, v) { note(ctx, 740, t, 0.14, 0.22, v, "sine", 330); },
        // Bird calls: quick sine glides high up, soft and short, so they sit under a scene rather than over it.
        Chirp: function (ctx, t, v) { note(ctx, 2600, t, 0.09, 0.08, v, "sine", 4200); },
        Tweet: function (ctx, t, v) {
            note(ctx, 3000, t, 0.07, 0.07, v, "sine", 4400); note(ctx, 3200, t + 0.13, 0.08, 0.07, v, "sine", 4600);
        },
        Warble: function (ctx, t, v) {
            for (var i = 0; i < 5; i++) note(ctx, i % 2 ? 3600 : 3000, t + i * 0.055, 0.05, 0.05, v, "sine", i % 2 ? 3000 : 3600);
        },
        Rise: function (ctx, t, v) {
            note(ctx, 523.25, t, 0.18, 0.13, v); note(ctx, 659.25, t + 0.09, 0.18, 0.13, v); note(ctx, 783.99, t + 0.18, 0.3, 0.13, v);
        }
    };

    // Pack sounds by address: the decoded audio once it has arrived, or the promise of it while it is on its way.
    var files = {};

    // An address on this site; never another site's, so a setting cannot make the page fetch from elsewhere.
    function isFile(name) {
        return typeof name === "string" && name.charAt(0) === "/" && name.charAt(1) !== "/" && name.indexOf("\\") < 0;
    }

    // Fetches and decodes a pack sound once. Resolves to the decoded audio, or null when it would not load.
    function load(ctx, url) {
        var held = files[url];
        if (held) return held.buffer ? Promise.resolve(held) : held;
        files[url] = fetch(url, { credentials: "same-origin" })
            .then(function (r) { if (!r.ok) throw new Error(String(r.status)); return r.arrayBuffer(); })
            .then(function (bytes) {
                return new Promise(function (done, fail) {
                    // The callback form too, for Safari before 14.1.
                    var decoding = ctx.decodeAudioData(bytes, done, fail);
                    if (decoding && typeof decoding.then === "function") decoding.then(done, fail);
                });
            })
            .then(function (buffer) { files[url] = { buffer: buffer }; return files[url]; },
                // Not kept, so a later sound tries again.
                function () { delete files[url]; return null; });
        return files[url];
    }

    // Plays a decoded pack sound at level, from 0 to 1.
    function playBuffer(ctx, buffer, at, v) {
        var source = ctx.createBufferSource();
        var gain = ctx.createGain();
        source.buffer = buffer;
        gain.gain.setValueAtTime(v, at);
        source.connect(gain).connect(ctx.destination);
        source.start(at);
    }

    // What plays a named sound: one of the portal's own, or a pack sound by address. A pack sound not yet loaded plays
    // once it has (a moment late, the first time only), unless another late sound started within cueGapMs. A pack
    // sound that will not load (the game removed it) plays fallback, one of the portal's own, instead. Null for a name
    // that is neither.
    function maker(name, fallback) {
        if (sounds.hasOwnProperty(name)) return sounds[name];
        if (!isFile(name)) return null;
        var instead = typeof fallback === "string" && sounds.hasOwnProperty(fallback) ? sounds[fallback] : null;
        return function (ctx, t, v) {
            var held = files[name];
            if (held && held.buffer) { playBuffer(ctx, held.buffer, t, v); return; }
            load(ctx, name).then(function (loaded) {
                var now = Date.now();
                if (now - lastLate < cueGapMs) return;
                lastLate = now;
                if (loaded && loaded.buffer) playBuffer(ctx, loaded.buffer, ctx.currentTime + 0.01, v);
                else if (instead) instead(ctx, ctx.currentTime + 0.01, v);
            });
        };
    }

    // A volume from 0 to 100 as a level from 0 to 1; anything else is full.
    function level(volume) {
        return typeof volume === "number" && isFinite(volume) ? Math.min(Math.max(volume, 0), 100) / 100 : 1;
    }

    function supported() { return typeof window.Notification === "function"; }

    function inFront() {
        return document.visibilityState === "visible" && (typeof document.hasFocus !== "function" || document.hasFocus());
    }

    window.SharpMUSH.Alerts = {
        minGapMs: 1000,

        // Plays the named sound; fallback, one of the portal's own, plays if a pack sound will not load. False when
        // it was skipped (too soon after the last) or the browser has no Web Audio, or will not play before the page
        // has been clicked.
        play: function (name, volume, fallback) {
            var make = maker(name, fallback);
            var ctx = make ? audio() : null;
            if (!ctx || level(volume) <= 0) return false;
            // A browser keeps audio suspended until the page has been clicked (after a reload, say). Notes scheduled
            // meanwhile would all play at once on the first click, so nothing is scheduled until it runs.
            if (ctx.state !== "running") {
                try { Promise.resolve(ctx.resume()).catch(function () { }); } catch (e) { /* needs a click first */ }
                return false;
            }
            var now = Date.now();
            if (now - lastSound < window.SharpMUSH.Alerts.minGapMs) return false;
            lastSound = now;
            make(ctx, ctx.currentTime + 0.01, level(volume));
            return true;
        },

        // A new line of one kind ("page", "channel", "activity") arrived: plays its sound, unless that kind has
        // arrived within quietMs, another sound has just played, or, with outOfSightOnly, the line's character is in
        // sight (shown, in a tab in front). Every line that could sound restarts its kind's quiet time, so a steady
        // stream plays once, at its start. A line in sight does not: looking away, the next one sounds. fallback, one
        // of the portal's own, plays if a pack sound will not load. False when nothing played.
        cue: function (kind, name, quietMs, volume, outOfSightOnly, shown, fallback) {
            var make = maker(name, fallback);
            if (!make) return false;
            if (outOfSightOnly && shown && inFront()) return false;
            var now = Date.now();
            var last = lastCue[kind];
            lastCue[kind] = now;
            if (typeof last === "number" && now - last < quietMs) return false;
            if (now - lastSound < cueGapMs) return false;
            var ctx = audio();
            if (!ctx || level(volume) <= 0) return false;
            if (ctx.state !== "running") {
                try { Promise.resolve(ctx.resume()).catch(function () { }); } catch (e) { /* needs a click first */ }
                return false;
            }
            lastSound = now;
            make(ctx, ctx.currentTime + 0.01, level(volume));
            return true;
        },

        // "granted", "denied", "default", or "unsupported".
        permission: function () {
            return supported() ? window.Notification.permission : "unsupported";
        },

        // Asks the browser for permission to notify. Must run from a click. Answers as permission() does.
        requestPermission: async function () {
            if (!supported()) return "unsupported";
            if (window.Notification.permission !== "default") return window.Notification.permission;
            try { return await window.Notification.requestPermission(); } catch (e) { return window.Notification.permission; }
        },

        // Raises a notification while the tab is not in front. Clicking it brings the tab back. False when
        // nothing was shown.
        notify: function (title, body, tag) {
            if (!supported() || window.Notification.permission !== "granted" || inFront()) return false;
            try {
                var shown = new window.Notification(title, { body: body, tag: tag, renotify: false });
                shown.onclick = function () { window.focus(); shown.close(); };
                return true;
            } catch (e) {
                // Some phones notify only through a service worker; there it is left out.
                return false;
            }
        },

        // For the rule editor's preview: plays a sound however recently the last one played. It runs from a click,
        // so suspended audio is woken first and the sound played once it runs.
        preview: async function (name, volume) {
            var ctx = maker(name) ? audio() : null;
            if (ctx && ctx.state !== "running") {
                try { await ctx.resume(); } catch (e) { return false; }
            }
            // A pack sound is loaded first, so the preview plays it at once rather than after the fetch.
            if (ctx && isFile(name)) await load(ctx, name);
            lastSound = -Infinity;
            return window.SharpMUSH.Alerts.play(name, volume);
        }
    };
})();
