// Portal interop helpers are loaded at startup, independently of the editor assets.
(function () {
    "use strict";
    window.SharpMUSH = window.SharpMUSH || {};

    // The browser's time zone, such as Europe/Paris, or "" when it gives none. The terminal reports it to the game
    // as a telnet client reports TZ through NEW-ENVIRON.
    window.SharpMUSH.timeZone = function () {
        try {
            return Intl.DateTimeFormat().resolvedOptions().timeZone || "";
        } catch (e) {
            return "";
        }
    };

    // Calls dotNet's method whenever the tab comes back into view, so settings another computer changed are read
    // again (PlaySettings). A focus and a visibility change often come together; the caller skips the second.
    window.SharpMUSH.onShown = function (dotNet, method) {
        function shown() {
            if (document.visibilityState === "visible") dotNet.invokeMethodAsync(method);
        }
        document.addEventListener("visibilitychange", shown);
        window.addEventListener("focus", shown);
    };

    // The game's identity the server wrote into index.html (PortalShell), or null when the page carries none.
    window.SharpMUSH.bootIdentity = function () {
        var el = document.getElementById("sharp-identity");
        if (!el) return null;
        try {
            return JSON.parse(el.textContent);
        } catch (e) {
            return null;
        }
    };

    // Puts a scrolling container (the onboarding shell between wizard steps) back at its top.
    window.SharpMUSH.scrollToTop = function (selector) {
        var el = document.querySelector(selector);
        if (el) el.scrollTop = 0;
    };

    // Moves focus to a heading (a wizard step's title once the step changes), so a keyboard or screen-reader
    // user carries on from there rather than from the top of the page. A heading takes focus only from script.
    window.SharpMUSH.focusHeading = function (selector) {
        var el = document.querySelector(selector);
        if (!el) return;
        if (!el.hasAttribute("tabindex")) el.setAttribute("tabindex", "-1");
        el.focus({ preventScroll: true });
    };

    // Brings the element with this id into view: an application row a link's #fragment names, drawn after
    // the page loaded and so too late for the browser's own jump.
    window.SharpMUSH.scrollToId = function (id) {
        var el = document.getElementById(id);
        if (el) el.scrollIntoView({ block: "start" });
    };

    // The space kept below a World map's drawing for the labels of the rooms along its bottom edge.
    function below(figure) {
        return parseFloat(getComputedStyle(figure).marginBottom) || 0;
    }

    // The room a World map frame has for its drawing, as [width, height]: its size, less the space kept below the
    // drawing for labels.
    window.SharpMUSH.mapFrameSize = function (frame) {
        var figure = frame && frame.firstElementChild;
        if (!figure) return null;
        return [frame.clientWidth, frame.clientHeight - below(figure)];
    };

    // The empty space a World map's frame has before its drawing, as [left, top]. A small map (data-mini) has half a frame on every
    // side of its drawing, so any room can be in the middle; in the others a drawing smaller than its frame is centred.
    function margins(frame, width, height, tall) {
        if (frame.dataset && frame.dataset.mini !== undefined) return [frame.clientWidth / 2, frame.clientHeight / 2];
        return [Math.max(0, (frame.clientWidth - width) / 2), Math.max(0, (tall - height) / 2)];
    }

    // Keeps one point of a World map's view in place after its drawing grew (or shrank) by ratio: the point at
    // (x, y) in the frame, its middle when none is given. A drawing smaller than its frame was centred in it, so the
    // point is measured from where the drawing began.
    window.SharpMUSH.mapRescale = function (frame, ratio, x, y) {
        var figure = frame && frame.firstElementChild;
        if (!figure || !(ratio > 0)) return;
        var oldWidth = figure.offsetWidth / ratio;
        var oldHeight = figure.offsetHeight / ratio;
        var tall = frame.clientHeight - below(figure);
        var atX = typeof x === "number" ? x : frame.clientWidth / 2;
        // The middle of the view: of the drawing while it was centred, else of the frame.
        var mini = frame.dataset && frame.dataset.mini !== undefined;
        var atY = typeof y === "number" ? y : oldHeight < tall && !mini ? tall / 2 : frame.clientHeight / 2;
        var before = margins(frame, oldWidth, oldHeight, tall);
        var after = mini ? before : [0, 0];
        frame.scrollLeft = (frame.scrollLeft + atX - before[0]) * ratio - atX + after[0];
        frame.scrollTop = (frame.scrollTop + atY - before[1]) * ratio - atY + after[1];
        keepCentring(frame);
    };

    // Keeps a World map's view on the same part of the map when its drawing grew by so many pixels to the west and north.
    window.SharpMUSH.mapShift = function (frame, west, north) {
        if (!frame) return;
        frame.scrollLeft += west;
        frame.scrollTop += north;
        keepCentring(frame);
    };

    // Pans and zooms a World map's frame by hand. A mouse drags the view (a click after a drag chooses nothing);
    // a pinch on a touch screen or trackpad, or the wheel with Ctrl, zooms about the point under it. One finger and
    // the plain wheel scroll the frame as the browser does; on a small map (data-mini) the plain wheel zooms about the middle of
    // the view. Zooms go to the page as factors, at most one a frame:
    // dotNet's ZoomAt(factor, x, y), with (x, y) the point in the frame to hold still.
    window.SharpMUSH.mapGestures = function (frame, dotNet) {
        if (!frame || !dotNet) return { dispose: function () { } };
        var pending = 1, at = null, queued = false;

        function zoom(factor, x, y) {
            pending *= factor;
            at = [x, y];
            if (queued) return;
            queued = true;
            window.requestAnimationFrame(function () {
                queued = false;
                var factor = pending;
                pending = 1;
                if (Math.abs(factor - 1) > 0.001) dotNet.invokeMethodAsync("ZoomAt", factor, at[0], at[1]);
            });
        }

        function local(clientX, clientY) {
            var box = frame.getBoundingClientRect();
            return [clientX - box.left - frame.clientLeft, clientY - box.top - frame.clientTop];
        }

        function onWheel(e) {
            centring.delete(frame);
            var mini = frame.dataset && frame.dataset.mini !== undefined;
            // A trackpad moving sideways, or the wheel with Shift, still scrolls a small map.
            if (!e.ctrlKey && (!mini || e.shiftKey || Math.abs(e.deltaX) > Math.abs(e.deltaY))) return;
            e.preventDefault();
            var p = e.ctrlKey ? local(e.clientX, e.clientY) : [frame.clientWidth / 2, frame.clientHeight / 2];
            zoom(Math.exp(-e.deltaY * 0.002), p[0], p[1]);
        }

        // A mouse drag: past a few pixels it pans, and the click that ends it is swallowed.
        var drag = null;
        function onPointerDown(e) {
            centring.delete(frame);
            if (e.pointerType !== "mouse" || e.button !== 0) return;
            // A room or corner a builder may drag moves that, not the view, and the wall pen draws.
            var pen = e.target && e.target.closest && e.target.closest("[data-map-pen]");
            // A drag that ends over a button on the map, or off it, still ends for the sheet it was drawn on.
            if (pen && pen.setPointerCapture) pen.setPointerCapture(e.pointerId);
            if (e.target && e.target.closest && e.target.closest("[data-map-drag], [data-map-handle], [data-map-pen]")) return;
            drag = { x: e.clientX, y: e.clientY, left: frame.scrollLeft, top: frame.scrollTop, moved: false };
            window.addEventListener("pointermove", onPointerMove);
            window.addEventListener("pointerup", onPointerUp);
        }
        function onPointerMove(e) {
            if (!drag) return;
            var dx = e.clientX - drag.x, dy = e.clientY - drag.y;
            if (!drag.moved && Math.abs(dx) + Math.abs(dy) < 5) return;
            if (!drag.moved) frame.classList.add("map-frame--dragging");
            drag.moved = true;
            frame.scrollLeft = drag.left - dx;
            frame.scrollTop = drag.top - dy;
            e.preventDefault();
        }
        function onPointerUp() {
            window.removeEventListener("pointermove", onPointerMove);
            window.removeEventListener("pointerup", onPointerUp);
            if (drag && drag.moved) {
                frame.classList.remove("map-frame--dragging");
                frame.addEventListener("click", swallow, { capture: true, once: true });
                // A drag that ends off the frame has no click to swallow; the next real one must still count.
                window.setTimeout(function () { frame.removeEventListener("click", swallow, { capture: true }); }, 0);
            }
            drag = null;
        }
        function swallow(e) {
            e.preventDefault();
            e.stopPropagation();
        }

        // Two fingers: their spread zooms and their middle pans.
        var pinch = null;
        function measure(touches) {
            var a = touches[0], b = touches[1];
            return {
                spread: Math.hypot(a.clientX - b.clientX, a.clientY - b.clientY),
                x: (a.clientX + b.clientX) / 2,
                y: (a.clientY + b.clientY) / 2
            };
        }
        function onTouchStart(e) {
            pinch = e.touches.length === 2 ? measure(e.touches) : null;
        }
        function onTouchMove(e) {
            if (!pinch || e.touches.length !== 2) return;
            e.preventDefault();
            var now = measure(e.touches);
            frame.scrollLeft -= now.x - pinch.x;
            frame.scrollTop -= now.y - pinch.y;
            if (pinch.spread > 0 && now.spread > 0) {
                var p = local(now.x, now.y);
                zoom(now.spread / pinch.spread, p[0], p[1]);
            }
            pinch = now;
        }
        function onTouchEnd(e) {
            if (e.touches.length < 2) pinch = null;
        }

        frame.addEventListener("wheel", onWheel, { passive: false });
        frame.addEventListener("pointerdown", onPointerDown);
        frame.addEventListener("touchstart", onTouchStart, { passive: true });
        frame.addEventListener("touchmove", onTouchMove, { passive: false });
        frame.addEventListener("touchend", onTouchEnd);
        frame.addEventListener("touchcancel", onTouchEnd);
        return {
            dispose: function () {
                frame.removeEventListener("wheel", onWheel);
                frame.removeEventListener("pointerdown", onPointerDown);
                frame.removeEventListener("touchstart", onTouchStart);
                frame.removeEventListener("touchmove", onTouchMove);
                frame.removeEventListener("touchend", onTouchEnd);
                frame.removeEventListener("touchcancel", onTouchEnd);
                onPointerUp();
            }
        };
    };

    // The World map's rooms by keyboard and, while editing, by drag. For every reader an arrow key on a room goes to the
    // nearest room that way (falling back to scrolling when there is none). While editing, on the chosen room a builder
    // may move ([data-map-drag], aria-pressed), arrows move it instead, through dotNet's Nudged(id, dx, dy, big,
    // resize): Shift for a bigger step, Ctrl/Cmd+Shift to move its east or south edge. A drag of such a room, or of a
    // corner of the chosen one ([data-map-handle]), follows the pointer, snapped to the figure's data-snap pixels and
    // kept inside its data-picture box, and ends in Dragged(id, dx, dy) or Stretched(id, corner, dx, dy) in the
    // figure's pixels. Escape puts it back. Alt is left alone: Alt+arrow is the browser's Back and Forward.
    window.SharpMUSH.mapEdit = function (frame, dotNet) {
        if (!frame || !dotNet) return { dispose: function () { } };

        var arrows = { ArrowLeft: [-1, 0], ArrowRight: [1, 0], ArrowUp: [0, -1], ArrowDown: [0, 1] };

        function centre(el) {
            var box = el.getBoundingClientRect();
            return [box.left + box.width / 2, box.top + box.height / 2];
        }

        // The room nearest from `from` in direction (dx, dy): ahead of it, scored by distance along the way plus twice
        // the distance off it, so a room straight ahead wins over a nearer one off to the side.
        function nearest(from, dx, dy) {
            var at = centre(from), best = null, score = Infinity;
            frame.querySelectorAll(".map-room").forEach(function (el) {
                if (el === from || el.offsetParent === null) return;
                var c = centre(el), ax = c[0] - at[0], ay = c[1] - at[1];
                var along = ax * dx + ay * dy;
                if (along <= 1) return;
                var off = Math.abs(ax * dy - ay * dx);
                var s = along + 2 * off;
                if (s < score) { score = s; best = el; }
            });
            return best;
        }

        // Focus follows the room after the page draws it again, which may give it a new element.
        function refocus(id) {
            window.requestAnimationFrame(function () {
                var el = frame.querySelector('[data-room-id="' + CSS.escape(id) + '"]');
                if (!el) return;
                if (document.activeElement !== el) el.focus({ preventScroll: true });
                el.scrollIntoView({ block: "nearest", inline: "nearest" });
            });
        }

        function onKeyDown(e) {
            var step = arrows[e.key];
            if (!step || e.altKey) return;
            var room = e.target.closest && e.target.closest(".map-room");
            if (!room || !frame.contains(room)) return;
            var id = room.getAttribute("data-room-id");
            if (id && room.hasAttribute("data-map-drag") && room.getAttribute("aria-pressed") === "true") {
                e.preventDefault();
                var resize = !!((e.ctrlKey || e.metaKey) && e.shiftKey);
                if (!resize && (e.ctrlKey || e.metaKey)) return;
                dotNet.invokeMethodAsync("Nudged", id, step[0], step[1], !!e.shiftKey && !resize, resize)
                    .then(function (now) { refocus(now || id); }, function () { });
                return;
            }
            if (e.ctrlKey || e.metaKey || e.shiftKey) return;
            var next = nearest(room, step[0], step[1]);
            if (!next) return;
            e.preventDefault();
            next.focus();
        }

        // A drag in progress: the element moving, what it started as, and how far the pointer has gone.
        var drag = null;

        function figureOf(el) { return el.closest(".map-figure"); }

        function numbers(text) {
            return (text || "").split(",").map(Number);
        }

        function onPointerDown(e) {
            // A second finger is a pinch: the map's own gestures take it, and the room goes back where it was.
            if (drag) { if (e.pointerId !== drag.pointer) abandon(); return; }
            if (e.button !== 0) return;
            var handle = e.target.closest && e.target.closest("[data-map-handle]");
            var room = !handle && e.target.closest && e.target.closest("[data-map-drag]");
            if ((!handle && !room) || !frame.contains(e.target)) return;
            var figure = figureOf(handle || room);
            var id = handle ? handle.getAttribute("data-room") : room.getAttribute("data-room-id");
            var el = frame.querySelector('[data-room-id="' + CSS.escape(id) + '"]');
            if (!el || !figure) return;
            var box = { left: el.offsetLeft, top: el.offsetTop, width: el.offsetWidth, height: el.offsetHeight };
            drag = {
                id: id, el: el, handle: handle, corner: handle ? handle.getAttribute("data-map-handle") : null,
                point: !handle && el.getAttribute("data-map-drag") === "point",
                figure: figure, x: e.clientX, y: e.clientY, dx: 0, dy: 0, box: box, moved: false,
                style: el.getAttribute("style"), pointer: e.pointerId,
                snap: Number(figure.getAttribute("data-snap")) || 0,
                picture: figure.getAttribute("data-picture") ? numbers(figure.getAttribute("data-picture")) : null,
                // A room's button is drawn in from its box by data-inset pixels: the box, not the button, meets the edge.
                inset: Number(figure.getAttribute("data-inset")) || 0,
                // The other rooms chosen with this one go along, but for those with no place on the map yet.
                along: !handle && el.getAttribute("aria-pressed") === "true" && !el.hasAttribute("data-map-unplaced")
                    ? Array.prototype.filter.call(frame.querySelectorAll('.map-room--selected[data-map-drag]'), function (other) { return other !== el && !other.hasAttribute("data-map-unplaced"); }) : [],
                origin: numbers(figure.getAttribute("data-origin"))
            };
            drag.reach = reach([el].concat(drag.along), drag.inset);
            if (handle) e.preventDefault();
            window.addEventListener("pointermove", onPointerMove);
            window.addEventListener("pointerup", onPointerUp);
            window.addEventListener("pointercancel", cancel);
            window.addEventListener("keydown", onEscape, true);
        }

        // The box around the rooms that move, whose sides stop at the picture's edge: a room with a size counts whole, a point
        // (a room with none) by its middle.
        function reach(rooms, inset) {
            var box = [Infinity, Infinity, -Infinity, -Infinity];
            rooms.forEach(function (room) {
                var point = room.getAttribute("data-map-drag") === "point";
                var inX = point ? room.offsetWidth / 2 : -inset, inY = point ? room.offsetHeight / 2 : -inset;
                box = [Math.min(box[0], room.offsetLeft + inX), Math.min(box[1], room.offsetTop + inY),
                    Math.max(box[2], room.offsetLeft + room.offsetWidth - inX), Math.max(box[3], room.offsetTop + room.offsetHeight - inY)];
            });
            return box;
        }

        function snap(value) {
            return drag.snap > 0 ? Math.round(value / drag.snap) * drag.snap : value;
        }

        // The box the drag has made, in the figure's pixels: moved whole, or with the dragged corner moved.
        function shaped(dx, dy) {
            var b = drag.box, left = b.left, top = b.top, right = b.left + b.width, bottom = b.top + b.height;
            var p = drag.picture, i = drag.point ? 0 : drag.inset;
            if (!drag.corner) {
                dx = snap(dx); dy = snap(dy);
                if (p) {
                    // Rooms that move together stop together at the picture's edge.
                    dx = Math.min(Math.max(dx, p[0] - drag.reach[0]), p[0] + p[2] - drag.reach[2]);
                    dy = Math.min(Math.max(dy, p[1] - drag.reach[1]), p[1] + p[3] - drag.reach[3]);
                }
                return { left: left + dx, top: top + dy, width: b.width, height: b.height, dx: dx, dy: dy };
            }
            if (p) p = [p[0] + i, p[1] + i, p[2] - 2 * i, p[3] - 2 * i];
            var c = drag.corner, min = Math.max(8, drag.snap);
            if (c.indexOf("w") >= 0) left = Math.min(left + snap(dx), right - min);
            else right = Math.max(right + snap(dx), left + min);
            if (c.indexOf("n") >= 0) top = Math.min(top + snap(dy), bottom - min);
            else bottom = Math.max(bottom + snap(dy), top + min);
            if (p) {
                left = Math.max(left, p[0]); top = Math.max(top, p[1]);
                right = Math.min(right, p[0] + p[2]); bottom = Math.min(bottom, p[1] + p[3]);
            }
            return {
                left: left, top: top, width: right - left, height: bottom - top,
                dx: c.indexOf("w") >= 0 ? left - b.left : right - (b.left + b.width),
                dy: c.indexOf("n") >= 0 ? top - b.top : bottom - (b.top + b.height)
            };
        }

        // What the readout under the box says: on a picture, the point it would be centred on or the size it is being
        // given, in the picture's pixels; on a square map, a size in cells. A move on a grid or hex map shows where it
        // lands by its snapped place, so says nothing.
        function readout(box) {
            if (!drag.picture) {
                var cell = drag.box.width > 0 && drag.snap > 0 ? drag.snap : 0;
                return drag.corner && cell ? Math.round((box.width + 2 * drag.inset) / cell) + " × " + Math.round((box.height + 2 * drag.inset) / cell) : "";
            }
            var o = drag.origin, zoom = o[2] || 1;
            var x = Math.round(o[0] + (box.left + box.width / 2) / zoom);
            var y = Math.round(o[1] + (box.top + box.height / 2) / zoom);
            var i = drag.point ? 0 : 2 * drag.inset;
            return drag.corner ? Math.round((box.width + i) / zoom) + " × " + Math.round((box.height + i) / zoom) : "x " + x + " · y " + y;
        }

        function onPointerMove(e) {
            if (!drag || e.pointerId !== drag.pointer) return;
            var dx = e.clientX - drag.x, dy = e.clientY - drag.y;
            if (!drag.moved && Math.abs(dx) + Math.abs(dy) < 5) return;
            e.preventDefault();
            if (!drag.moved) {
                drag.moved = true;
                frame.classList.add("map-frame--editing-drag");
                drag.el.classList.add("map-room--dragging");
                drag.along.forEach(function (other) { other.classList.add("map-room--dragging"); });
                var origin = frame.querySelector('[data-room="' + CSS.escape(drag.id) + '"]:not([data-map-handle])');
                if (origin) { origin.classList.add("map-box--origin"); drag.origin_el = origin; }
                drag.chip = document.createElement("span");
                drag.chip.className = "map-drag-readout";
                drag.chip.setAttribute("aria-hidden", "true");
                drag.figure.appendChild(drag.chip);
            }
            var box = shaped(dx, dy);
            drag.dx = box.dx; drag.dy = box.dy;
            var s = drag.el.style;
            s.left = box.left + "px"; s.top = box.top + "px"; s.width = box.width + "px"; s.height = box.height + "px";
            drag.along.forEach(function (other) { other.style.transform = "translate(" + box.dx + "px," + box.dy + "px)"; });
            drag.chip.textContent = readout(box);
            drag.chip.hidden = drag.chip.textContent === "";
            drag.chip.style.left = box.left + box.width / 2 + "px";
            drag.chip.style.top = box.top + box.height + 8 + "px";
        }

        // Puts the room back as the page drew it, so the page's next drawing, moved or not, is what shows.
        function restore() {
            if (!drag) return;
            if (drag.style === null) drag.el.removeAttribute("style"); else drag.el.setAttribute("style", drag.style);
            drag.el.classList.remove("map-room--dragging");
            drag.along.forEach(function (other) { other.classList.remove("map-room--dragging"); other.style.transform = ""; });
            if (drag.origin_el) drag.origin_el.classList.remove("map-box--origin");
            if (drag.chip) drag.chip.remove();
            frame.classList.remove("map-frame--editing-drag");
        }

        function stop() {
            window.removeEventListener("pointermove", onPointerMove);
            window.removeEventListener("pointerup", onPointerUp);
            window.removeEventListener("pointercancel", cancel);
            window.removeEventListener("keydown", onEscape, true);
        }

        function swallow(e) {
            e.preventDefault();
            e.stopPropagation();
        }

        function onPointerUp(e) {
            if (!drag || e.pointerId !== drag.pointer) return;
            stop();
            var done = drag;
            restore();
            drag = null;
            if (!done.moved) return;
            frame.addEventListener("click", swallow, { capture: true, once: true });
            window.setTimeout(function () { frame.removeEventListener("click", swallow, { capture: true }); }, 0);
            if (Math.abs(done.dx) < 0.5 && Math.abs(done.dy) < 0.5) return;
            var call = done.corner
                ? dotNet.invokeMethodAsync("Stretched", done.id, done.corner, done.dx, done.dy)
                : dotNet.invokeMethodAsync("Dragged", done.id, done.dx, done.dy);
            call.then(function (now) { refocus(now || done.id); }, function () { });
        }

        function cancel() {
            stop();
            restore();
            drag = null;
        }

        function onEscape(e) {
            if (e.key !== "Escape" || !drag) return;
            e.preventDefault();
            e.stopPropagation();
            abandon();
        }

        // Ends the drag without a change, and keeps the click that ends it from choosing anything.
        function abandon() {
            var moved = drag.moved;
            cancel();
            if (moved) {
                frame.addEventListener("click", swallow, { capture: true, once: true });
                window.setTimeout(function () { frame.removeEventListener("click", swallow, { capture: true }); }, 0);
            }
        }

        frame.addEventListener("keydown", onKeyDown);
        frame.addEventListener("pointerdown", onPointerDown);
        return {
            dispose: function () {
                frame.removeEventListener("keydown", onKeyDown);
                frame.removeEventListener("pointerdown", onPointerDown);
                cancel();
            }
        };
    };

    // Tells a World map what part of its drawing is in view, once the frame stops scrolling or changes size: dotNet's
    // ViewAt(x, y, width, height), in the drawing's pixels. A drawing narrower than its frame is centred in it, so
    // its view starts at its own edge, and the frame says how wide the empty part on each side is (--map-free-left and so on),
    // for the sheet a builder draws on.
    window.SharpMUSH.mapViewport = function (frame, dotNet) {
        if (!frame || !dotNet) return { dispose: function () { } };
        var timer = 0, wide = frame.offsetWidth, tall = frame.offsetHeight;

        function report() {
            timer = 0;
            var figure = frame.firstElementChild;
            if (!figure) return;
            // With its scroll bars counted, so a bar that comes or goes is not another size.
            if (frame.offsetWidth !== wide || frame.offsetHeight !== tall) {
                wide = frame.offsetWidth;
                tall = frame.offsetHeight;
                dotNet.invokeMethodAsync("FrameResized");
            }
            free(figure);
            var mini = frame.dataset && frame.dataset.mini !== undefined;
            var before = margins(frame, figure.offsetWidth, figure.offsetHeight, 0);
            dotNet.invokeMethodAsync("ViewAt", Math.max(0, frame.scrollLeft - before[0]), mini ? Math.max(0, frame.scrollTop - before[1]) : frame.scrollTop,
                Math.min(frame.clientWidth, figure.offsetWidth), Math.min(frame.clientHeight, figure.offsetHeight));
        }
        function free(figure) {
            var view = frame.getBoundingClientRect(), box = figure.getBoundingClientRect();
            var left = view.left + frame.clientLeft, top = view.top + frame.clientTop;
            var wide = figure.offsetWidth < frame.clientWidth, high = frame.scrollHeight <= frame.clientHeight;
            var sides = {
                left: wide ? box.left - left : 0, right: wide ? left + frame.clientWidth - box.right : 0,
                top: high ? box.top - top : 0, bottom: high ? top + frame.clientHeight - box.bottom : 0
            };
            Object.keys(sides).forEach(function (side) { frame.style.setProperty("--map-free-" + side, Math.max(0, Math.floor(sides[side])) + "px"); });
        }
        function soon() {
            if (timer) window.clearTimeout(timer);
            timer = window.setTimeout(report, 150);
        }

        frame.addEventListener("scroll", soon, { passive: true });
        var observer = typeof window.ResizeObserver === "function" ? new window.ResizeObserver(soon) : null;
        if (observer) {
            observer.observe(frame);
            if (frame.firstElementChild) observer.observe(frame.firstElementChild);
        }
        soon();
        return {
            dispose: function () {
                frame.removeEventListener("scroll", soon);
                if (observer) observer.disconnect();
                if (timer) window.clearTimeout(timer);
                timer = 0;
            }
        };
    };

    // The frames that are scrolling smoothly to a room. Setting a scroll position stops a smooth scroll, and a map's drawing
    // grows or is zoomed while its places are still being read, so the scroll is then started again from where it is.
    var centring = new WeakMap();
    var CENTRING_MS = 1000;

    function keepCentring(frame) {
        var one = centring.get(frame);
        if (one && one.room.isConnected) toMiddle(frame, one.room, false);
    }

    function toMiddle(frame, room, still) {
        var view = frame.getBoundingClientRect();
        var box = room.getBoundingClientRect();
        frame.scrollTo({
            left: frame.scrollLeft + (box.left + box.width / 2) - (view.left + frame.clientLeft + frame.clientWidth / 2),
            top: frame.scrollTop + (box.top + box.height / 2) - (view.top + frame.clientTop + frame.clientHeight / 2),
            behavior: still ? "auto" : "smooth"
        });
    }

    // What the World map last read, kept in the tab's session storage so that a reload can draw the map at once. Each text is
    // kept for one owner (a character), and keeping something for another owner drops everything of the first. The
    // least useful goes first when there is too much: windows of a map, oldest first, then the rest.
    var KEPT = "sharpmush.maps", KEPT_MOST = 40, KEPT_CHARACTERS = 1500000;

    function keptList() {
        try {
            return JSON.parse(window.sessionStorage.getItem(KEPT)) || [];
        } catch {
            return [];
        }
    }

    window.SharpMUSH.mapForget = function () {
        try {
            keptList().forEach(function (one) { window.sessionStorage.removeItem(KEPT + ":" + one.address); });
            window.sessionStorage.removeItem(KEPT);
        } catch {
            // Storage is off, so nothing was kept.
        }
    };

    window.SharpMUSH.mapKept = function (owner, address) {
        try {
            var held = keptList().some(function (one) { return one.owner === owner && one.address === address; });
            return held ? window.sessionStorage.getItem(KEPT + ":" + address) : null;
        } catch {
            return null;
        }
    };

    // Keeps text for address; null drops what was kept for it.
    window.SharpMUSH.mapKeep = function (owner, address, text) {
        try {
            var list = keptList();
            if (list.some(function (one) { return one.owner !== owner; })) {
                window.SharpMUSH.mapForget();
                list = [];
            }
            list = list.filter(function (one) { return one.address !== address; });
            window.sessionStorage.removeItem(KEPT + ":" + address);
            if (text !== null && text.length <= KEPT_CHARACTERS) list.push({ owner: owner, address: address, size: text.length });
            else text = null;
            var size = list.reduce(function (sum, one) { return sum + one.size; }, 0);
            while (list.length > KEPT_MOST || size > KEPT_CHARACTERS) {
                var at = Math.max(0, list.findIndex(function (one) { return one.address.indexOf("left=") >= 0; }));
                var gone = list.splice(at, 1)[0];
                size -= gone.size;
                if (gone.address === address) text = null;
                window.sessionStorage.removeItem(KEPT + ":" + gone.address);
            }
            window.sessionStorage.setItem(KEPT, JSON.stringify(list));
            if (text !== null) window.sessionStorage.setItem(KEPT + ":" + address, text);
        } catch {
            // No room for it, or storage is off: the next reload asks the game for everything.
            window.SharpMUSH.mapForget();
        }
    };

    // Scrolls a World map's frame so a room sits in the middle of its view, and the frame into the page's view,
    // then gives the room focus when asked. Smooth unless the reader asked for less motion, or `now` is true.
    window.SharpMUSH.mapCentre = function (frame, room, focus, stay, now) {
        if (!frame || !room) return;
        var still = now === true || document.documentElement?.dataset.reduceMotion === "on" || (window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches);
        toMiddle(frame, room, still);
        centring.delete(frame);
        if (!still) {
            var one = { room: room };
            centring.set(frame, one);
            window.setTimeout(function () { if (centring.get(frame) === one) centring.delete(frame); }, CENTRING_MS);
        }
        // A small map beside something else leaves the page where it is.
        if (!stay) frame.scrollIntoView({ block: "nearest", behavior: still ? "auto" : "smooth" });
        if (focus) room.focus({ preventScroll: true });
    };

    // Tells .NET when an element comes into view and when it leaves it, so what it shows is read only while someone can see it.
    window.SharpMUSH.watchInView = function (element, dotNet) {
        if (!element || !dotNet || typeof window.IntersectionObserver !== "function") return null;
        var last = null;
        var observer = new window.IntersectionObserver(function (entries) {
            var now = entries[entries.length - 1].isIntersecting;
            if (now === last) return;
            last = now;
            dotNet.invokeMethodAsync("InView", now).catch(function () { });
        });
        observer.observe(element);
        return { dispose: function () { observer.disconnect(); } };
    };

    // Brings the top of a World map's builder panel into the page's view once a room or cell is chosen, when it sits
    // below the map out of sight: the page scrolls only far enough to show its first lines, so the map, where the room
    // was just chosen and may be dragged next, stays in view above it. Smooth unless the reader asked for less motion.
    window.SharpMUSH.scrollToTop = function (element) {
        if (!element || !element.scrollIntoView) return;
        var still = document.documentElement.dataset.reduceMotion === "on" || window.matchMedia("(prefers-reduced-motion: reduce)").matches;
        element.scrollIntoView({ block: "start", behavior: still ? "auto" : "smooth" });
    };

    window.SharpMUSH.mapPanelIntoView = function (panel) {
        if (!panel) return;
        var still = document.documentElement?.dataset.reduceMotion === "on" || (window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches);
        var scroller = panel.parentElement;
        while (scroller && scroller !== document.body) {
            var overflow = getComputedStyle(scroller).overflowY;
            if ((overflow === "auto" || overflow === "scroll") && scroller.scrollHeight > scroller.clientHeight) break;
            scroller = scroller.parentElement;
        }
        if (!scroller || scroller === document.body) scroller = document.scrollingElement || document.documentElement;
        var view = scroller === document.scrollingElement || scroller === document.documentElement
            ? { top: 0, bottom: window.innerHeight }
            : scroller.getBoundingClientRect();
        var peek = Math.min(240, (view.bottom - view.top) / 3);
        var top = panel.getBoundingClientRect().top;
        // Scrolled past its start, it is brought back to it, under the bar that stays on top while editing.
        var bar = document.querySelector(".map-editbar");
        var start = view.top + (bar ? bar.offsetHeight : 0) + 12;
        if (top < start) {
            scroller.scrollBy({ top: top - start, behavior: still ? "auto" : "smooth" });
            return;
        }
        if (top <= view.bottom - peek) return;
        scroller.scrollBy({ top: top - (view.bottom - peek), behavior: still ? "auto" : "smooth" });
    };

    // The details of the room or place just chosen on a World map. Over the map they go to the side away from it, so they
    // do not cover it; below the map, on a narrow page, they are brought into view.
    window.SharpMUSH.mapDetails = function (stage) {
        var details = stage && stage.querySelector(".map-details");
        if (!details) return;
        if (getComputedStyle(details).position !== "absolute") {
            window.SharpMUSH.mapPanelIntoView(details);
            return;
        }
        var chosen = stage.querySelector(".map-room--selected, .map-place--selected");
        if (!chosen) return;
        var box = chosen.getBoundingClientRect(), all = stage.getBoundingClientRect();
        details.dataset.side = box.left + box.width / 2 > all.left + all.width / 2 ? "left" : "right";
    };

    // A picture's size in pixels, [width, height], or null when it does not load: the map settings take a picture
    // map's size from its backdrop.
    window.SharpMUSH.imageSize = function (url) {
        return new Promise(function (resolve) {
            var image = new Image();
            image.onload = function () { resolve([image.naturalWidth, image.naturalHeight]); };
            image.onerror = function () { resolve(null); };
            image.src = url;
        });
    };

    // The terminal output a pointer went down on (a drag of its scrollbar), until it comes up anywhere.
    // One pair of window listeners for every terminal: a pair per terminal stayed on window after the
    // terminal unmounted and kept its element, with its scrollback, alive.
    var heldTerminal = null;
    var releaseTerminal = function () { heldTerminal = null; };
    window.addEventListener('pointerup', releaseTerminal, { passive: true });
    window.addEventListener('pointercancel', releaseTerminal, { passive: true });

    // The line at the top of a terminal output's view and how far below the view's top it starts, or null.
    var topLine = function (el) {
        if (!el.querySelectorAll || !el.getBoundingClientRect) return null;
        var top = el.getBoundingClientRect().top;
        var chunks = el.querySelectorAll('.sharp-terminal-chunk');
        for (var i = 0; i < chunks.length; i++) {
            if (chunks[i].getBoundingClientRect().bottom <= top) continue;
            var lines = chunks[i].children;
            for (var j = 0; j < lines.length; j++) {
                var box = lines[j].getBoundingClientRect();
                if (box.bottom > top) return { line: lines[j], offset: box.top - top };
            }
        }
        return null;
    };

    // A terminal output just shown again, or whose lines have just changed height: on the bottom while it
    // follows, and, for a second after being shown, back on the line a reader was reading.
    var keepPlace = function (el) {
        if (!el._sharpmushReading) { el.scrollTop = el.scrollHeight; return; }
        var place = el._sharpmushPlace;
        var shownAt = el._sharpmushShownAt || 0;
        if (!place || !place.line.isConnected || Date.now() > shownAt + 1000) return;
        // Not once the reader has moved the view themselves since.
        if (heldTerminal === el || (el._sharpmushUserAt || 0) > shownAt) return;
        el.scrollTop += place.line.getBoundingClientRect().top - el.getBoundingClientRect().top - place.offset;
    };

    // Whether Up or Down in the input box walks the command history rather than moving the caret between the box's
    // lines: always while its text is one line tall, otherwise once the caret is at the start (Up) or the end (Down),
    // as a shell's multi-line prompt does.
    var walksHistory = function (input, up) {
        var text = input.value;
        if (typeof text !== 'string') return true;
        if (text.indexOf('\n') < 0) {
            var style = getComputedStyle(input);
            var line = parseFloat(style.lineHeight);
            var padding = (parseFloat(style.paddingTop) || 0) + (parseFloat(style.paddingBottom) || 0);
            if (!line || input.scrollHeight - padding < line * 1.5) return true;
        }
        if (input.selectionStart !== input.selectionEnd) return false;
        return up ? input.selectionStart === 0 : input.selectionEnd === text.length;
    };

    window.SharpMUSH.Terminal = {
        // Follows new output only while the reader is at the bottom, as a telnet client does: scrolled up to
        // reread something, the view stays where it is, the container gets sharp-terminal--reading (which
        // shows the jump button) and, once output arrives meanwhile, sharp-terminal--new.
        scrollToBottom: function (elementId) {
            var el = document.getElementById(elementId);
            if (!el) return;
            var box = el.closest('.sharp-terminal-container') || el;
            if (!el._sharpmushFollow) {
                // Only the reader leaves the bottom. A scroll the page causes (lines re-rendered, a
                // reflow while the first screen arrives) can land above it too, and latching that as
                // "reading" froze a fresh terminal at its top with the jump button showing.
                var mark = function () { el._sharpmushUserAt = Date.now(); };
                el.addEventListener('wheel', mark, { passive: true });
                el.addEventListener('touchmove', mark, { passive: true });
                el.addEventListener('keydown', mark, { passive: true });
                el.addEventListener('pointerdown', function () { heldTerminal = el; mark(); }, { passive: true });
                el._sharpmushFollow = function () {
                    var reading = el.scrollHeight - el.scrollTop - el.clientHeight > 48;
                    var byReader = heldTerminal === el || Date.now() - (el._sharpmushUserAt || 0) < 1000;
                    if (reading && !byReader && !el._sharpmushReading) {
                        el.scrollTop = el.scrollHeight;
                        return;
                    }
                    el._sharpmushReading = reading;
                    box.classList.toggle('sharp-terminal--reading', reading);
                    if (!reading) box.classList.remove('sharp-terminal--new');
                    notePlace();
                };
                // The line at the top of a reader's view, noted after each scroll (once a frame), for putting
                // the view back on it when the output is shown again (keepPlace).
                var noting = false;
                var notePlace = function () {
                    if (!el._sharpmushReading) { el._sharpmushPlace = null; return; }
                    if (noting || typeof requestAnimationFrame === 'undefined') return;
                    noting = true;
                    requestAnimationFrame(function () {
                        noting = false;
                        if (!el._sharpmushReading || !el.clientHeight) return;
                        // While keepPlace is still putting the view back, the line it puts back is the one to keep.
                        var shownAt = el._sharpmushShownAt || 0;
                        if (Date.now() <= shownAt + 1000 && (el._sharpmushUserAt || 0) < shownAt) return;
                        el._sharpmushPlace = topLine(el);
                    });
                };
                el.addEventListener('scroll', el._sharpmushFollow, { passive: true });
                // Hidden (display: none, as Play's terminal is under a channel view), the output has no height,
                // so output arriving meanwhile cannot move it to the bottom; shown again, the browser puts back
                // the old scroll offset without a scroll event, a screen or more above the newest line. A
                // follower is put back at the bottom whenever its size changes, which includes being shown.
                // Removed from the page, the output is resized to nothing too: the observer lets go of it
                // then, or it would keep the unmounted terminal and its scrollback alive.
                // The lines are laid out again as the output comes back, chunk by chunk (content-visibility,
                // shell.css), and a chunk off screen stands in at a guessed height until then, so the height
                // goes on changing after the output is shown: the lines are watched too (keepPlace).
                if (typeof ResizeObserver !== 'undefined') {
                    var track = el.firstElementChild;
                    var resized = new ResizeObserver(function () {
                        if (!el.isConnected) { resized.disconnect(); return; }
                        if (!el.clientHeight) { el._sharpmushHidden = true; return; }
                        if (el._sharpmushHidden) {
                            el._sharpmushHidden = false;
                            el._sharpmushShownAt = Date.now();
                        }
                        keepPlace(el);
                    });
                    resized.observe(el);
                    if (track) resized.observe(track);
                }
            }
            if (el._sharpmushReading) {
                box.classList.add('sharp-terminal--new');
                return;
            }
            el.scrollTop = el.scrollHeight;
        },

        // Earlier lines are about to go in above everything: holdPlace() notes how far the view is from the
        // bottom, and restorePlace(), once they are in, puts it back there, so the lines the player was
        // reading stay where they were. A view left above the bottom is reading, as if they had scrolled.
        holdPlace: function (elementId) {
            var el = document.getElementById(elementId);
            if (el) el._sharpmushHeld = el.scrollHeight - el.scrollTop;
        },

        restorePlace: function (elementId) {
            var el = document.getElementById(elementId);
            if (!el || el._sharpmushHeld === undefined) return;
            el.scrollTop = el.scrollHeight - el._sharpmushHeld;
            delete el._sharpmushHeld;
            var reading = el.scrollHeight - el.scrollTop - el.clientHeight > 48;
            el._sharpmushReading = reading;
            var box = el.closest('.sharp-terminal-container') || el;
            box.classList.toggle('sharp-terminal--reading', reading);
        },

        // Back to the newest line, following again (the jump button, or the player sending a command).
        jumpToLatest: function (elementId) {
            var el = document.getElementById(elementId);
            if (!el) return;
            el._sharpmushReading = false;
            el.scrollTop = el.scrollHeight;
            var box = el.closest('.sharp-terminal-container') || el;
            box.classList.remove('sharp-terminal--reading', 'sharp-terminal--new');
        },

        // The input box's keys. Enter sends (the .NET handler does it) and only Shift+Enter puts a new line in the
        // box. Up and Down walk the command history (.NET too), except in a box of several lines, where they move
        // between the lines until the caret is at the start (Up) or the end (Down): until then the key is kept from
        // the .NET handler, which listens on the document. A key that walks the history does not also move the
        // caret: the recalled command is in the box before the browser acts on the key, and Up would put the
        // caret at its start. Left alone, the new value leaves it at the end.
        // Page Up and Page Down in the input line page the output, as a telnet client's do, so reading back
        // does not mean leaving the line being typed. Counted as the reader's own scroll: the view stays where
        // it is put while new output arrives. Every other key, and either one with a modifier, is the input's.
        attachInputKeys: function (input, outputId) {
            if (!input || input._sharpmushPageKeys) return;
            input._sharpmushPageKeys = true;
            input.addEventListener('keydown', function (e) {
                if (e.key === 'Enter') {
                    if (!e.shiftKey && !e.isComposing) e.preventDefault();
                    return;
                }
                if (e.key === 'ArrowUp' || e.key === 'ArrowDown') {
                    if (e.ctrlKey || e.metaKey || e.altKey || e.shiftKey || e.isComposing) return;
                    if (walksHistory(input, e.key === 'ArrowUp')) e.preventDefault();
                    else e.stopPropagation();
                    return;
                }
                if (e.key !== 'PageUp' && e.key !== 'PageDown') return;
                if (e.ctrlKey || e.metaKey || e.altKey || e.shiftKey || e.isComposing) return;
                var el = document.getElementById(outputId);
                if (!el) return;
                e.preventDefault();
                el._sharpmushUserAt = Date.now();
                // A page less a line, so the line at the edge is still on screen after the move.
                var line = parseFloat(getComputedStyle(el).lineHeight) || 20;
                var page = Math.max(line, el.clientHeight - line);
                el.scrollTop += e.key === 'PageUp' ? -page : page;
                // Settled now, not on the scroll event: the input's own key handler re-renders the terminal,
                // and a render that found the view still following would put it back at the bottom.
                if (el._sharpmushFollow) el._sharpmushFollow();
            });
        },

        // The input box grows with its text, a line at a time, up to the lines its --term-input-lines asks for
        // (its CSS max-height), then scrolls. Measured again when the player types, when .NET puts text in it
        // (a history entry, the line cleared after sending: Blazor sets the value property, which raises no
        // event) and when its width changes. The terminal hears how much taller than one line it is
        // (--term-input-grown), so the jump button floats above it. Installed once per box.
        fitInput: function (input) {
            if (!input || input._sharpmushFit) return;
            input._sharpmushFit = true;
            var box = input.closest ? input.closest('.sharp-terminal-container') : null;
            function grown() {
                if (!box) return;
                var oneLine = parseFloat(getComputedStyle(input).minHeight) || 0;
                box.style.setProperty('--term-input-grown', Math.max(0, input.offsetHeight - oneLine) + 'px');
            }
            function fit() {
                input.style.height = 'auto';
                input.style.height = input.scrollHeight + 'px';
                grown();
            }
            var value = Object.getOwnPropertyDescriptor(Object.getPrototypeOf(input), 'value');
            if (value && value.get && value.set) {
                Object.defineProperty(input, 'value', {
                    configurable: true,
                    get: function () { return value.get.call(input); },
                    set: function (text) { value.set.call(input, text); fit(); }
                });
            }
            input.addEventListener('input', fit);
            var width = -1;
            // A new width wraps the text again, so the box is measured again. A new height alone (Input lines
            // changed, letting more of the text show) only moves the jump button: measuring again would set the
            // height and come straight back here.
            new ResizeObserver(function () {
                if (input.clientWidth === width) { grown(); return; }
                width = input.clientWidth;
                fit();
            }).observe(input);
            fit();
        },

        // Registers delegated handlers on the terminal output container. Clicking — or
        // pressing Enter/Space on — a command link (<a xch_cmd="...">) runs the command via
        // .NET (RunCommandLinkAsync) instead of navigating. Command links carry
        // role="button" tabindex="0" so they are keyboard-focusable. A command menu
        // (cmdmenu(), a .ms-menu whose data-commands holds its choices) opens a menu of them
        // on a click, Enter or Space, where a menu of one choice runs it at once. A right-click
        // (and a long press where the browser fires contextmenu for one; iOS Safari does not) or
        // the menu key opens it in place of the browser's menu, and lists even one choice, so
        // neither runs a command by itself.
        // Plain <a href> links are left untouched so they open normally. Returns a disposable
        // for cleanup.
        attachCommandLinks: function (outputId, dotNetRef) {
            // A status as MarkupString writes it: data-form-status and one ms-form-status-<word> class.
            function markForm(form, status) {
                var word = String(status || '').trim().toLowerCase().replace(/[^a-z0-9]+/g, '-').replace(/^-+|-+$/g, '');
                Array.prototype.slice.call(form.classList).forEach(function (name) {
                    if (name.indexOf('ms-form-status-') === 0) form.classList.remove(name);
                });
                if (!word) { form.removeAttribute('data-form-status'); return; }
                form.setAttribute('data-form-status', word);
                form.classList.add('ms-form-status-' + word);
            }

            var el = document.getElementById(outputId);
            if (!el) return { dispose: function () { } };
            var popup = null;

            function runCommand(cmd) {
                if (cmd) dotNetRef.invokeMethodAsync('RunCommandLinkAsync', cmd);
            }

            function choicesOf(menu) {
                try {
                    var parsed = JSON.parse(menu.getAttribute('data-commands') || '[]');
                    return Array.isArray(parsed) ? parsed.filter(function (c) { return c && c.command; }) : [];
                } catch (_) {
                    return [];
                }
            }

            function closeMenu() {
                if (!popup) return;
                var opener = popup._opener;
                popup.remove();
                popup = null;
                document.removeEventListener('mousedown', onOutside, true);
                if (opener && opener.isConnected) opener.focus();
            }

            function onOutside(e) {
                if (popup && !popup.contains(e.target)) closeMenu();
            }

            function openMenu(menu, x, y, listsOne) {
                var choices = choicesOf(menu);
                if (choices.length === 0) return;
                closeMenu();
                if (choices.length === 1 && !listsOne) { runCommand(choices[0].command); return; }
                popup = document.createElement('div');
                popup.className = 'ms-menu-popup';
                popup.setAttribute('role', 'menu');
                popup._opener = menu;
                choices.forEach(function (choice) {
                    var item = document.createElement('button');
                    item.type = 'button';
                    item.setAttribute('role', 'menuitem');
                    item.textContent = choice.label || choice.command;
                    item.title = choice.command;
                    item.addEventListener('click', function (e) {
                        e.preventDefault();
                        closeMenu();
                        runCommand(choice.command);
                    });
                    popup.appendChild(item);
                });
                popup.addEventListener('keydown', function (e) {
                    var items = Array.prototype.slice.call(popup.querySelectorAll('button'));
                    var at = items.indexOf(document.activeElement);
                    if (e.key === 'Escape') {
                        e.preventDefault();
                        closeMenu();
                    } else if (e.key === 'ArrowDown' || e.key === 'ArrowUp') {
                        e.preventDefault();
                        var step = e.key === 'ArrowDown' ? 1 : -1;
                        items[(at + step + items.length) % items.length].focus();
                    }
                });
                document.body.appendChild(popup);
                var box = popup.getBoundingClientRect();
                popup.style.left = Math.max(0, Math.min(x, window.innerWidth - box.width)) + 'px';
                popup.style.top = Math.max(0, Math.min(y, window.innerHeight - box.height)) + 'px';
                document.addEventListener('mousedown', onOutside, true);
                var first = popup.querySelector('button');
                if (first) first.focus();
            }

            function onClick(e) {
                if (e.button > 0) return;
                var menu = e.target.closest('.ms-menu');
                if (menu && el.contains(menu) && !menu.classList.contains('ms-expired')) {
                    e.preventDefault();
                    openMenu(menu, e.clientX, e.clientY);
                    return;
                }
                var a = e.target.closest('a[xch_cmd]');
                if (!a || !el.contains(a)) return;
                e.preventDefault();
                runCommand(a.getAttribute('xch_cmd'));
            }

            function onContextMenu(e) {
                var menu = e.target.closest('.ms-menu');
                if (!menu || !el.contains(menu) || menu.classList.contains('ms-expired')) return;
                if (choicesOf(menu).length === 0) return;
                e.preventDefault();
                // The menu key opened it already, on its keydown; the contextmenu after it leaves it open.
                if (popup && popup._opener === menu) return;
                openMenu(menu, e.clientX, e.clientY, true);
            }

            function onKeyDown(e) {
                var activate = e.key === 'Enter' || e.key === ' ' || e.key === 'Spacebar';
                var menuKey = e.key === 'ContextMenu' || (e.key === 'F10' && e.shiftKey);
                if (!activate && !menuKey) return;
                var menu = e.target.closest('.ms-menu');
                if (menu && el.contains(menu)) {
                    e.preventDefault();
                    var box = menu.getBoundingClientRect();
                    openMenu(menu, box.left, box.bottom, menuKey);
                    return;
                }
                if (!activate) return;
                var a = e.target.closest('a[xch_cmd]');
                if (!a || !el.contains(a)) return;
                e.preventDefault();
                runCommand(a.getAttribute('xch_cmd'));
            }

            // A form() the page drew, after the browser has checked what the form asks for: its id and one
            // answer per field (f1, f2, ...) in order, null for one left out (an unticked box). It goes to the
            // game as a form frame, and the server checks the answers again.
            function onSubmit(e) {
                var form = e.target.closest && e.target.closest('form.ms-form');
                if (!form || !el.contains(form)) return;
                e.preventDefault();
                var data = new FormData(form);
                var id = data.get('id');
                if (!id) return;
                markForm(form, 'sending');
                var count = 0;
                Array.prototype.forEach.call(form.elements, function (field) {
                    var match = /^f(\d+)$/.exec(field.name || '');
                    if (match) count = Math.max(count, Number(match[1]));
                });
                var answers = [];
                for (var i = 1; i <= count; i++) {
                    var value = data.get('f' + i);
                    answers.push(value === null ? null : String(value));
                }
                // Nothing sent (a terminal that cannot type) leaves the form ready, not on its way.
                Promise.resolve(dotNetRef.invokeMethodAsync('SendFormAsync', String(id), answers)).then(function (sent) {
                    if (sent === false && form.getAttribute('data-form-status') === 'sending') markForm(form, 'ready');
                }, function () {
                    if (form.getAttribute('data-form-status') === 'sending') markForm(form, 'ready');
                });
            }

            el.addEventListener('click', onClick);
            el.addEventListener('contextmenu', onContextMenu);
            el.addEventListener('keydown', onKeyDown);
            // A form's status as the player fills it in: incomplete while the browser's own checks fail
            // (a required field empty, a number out of range), ready once they pass. A form on its way is left alone.
            function onFormInput(e) {
                var form = e.target.closest && e.target.closest('form.ms-form');
                if (!form || !el.contains(form)) return;
                var now = form.getAttribute('data-form-status') || '';
                // An edit starts the form over after the game's answer; moving into it alone does not.
                var resettable = e.type === 'focusin' ? ['incomplete', 'ready'] : ['incomplete', 'ready', 'sent', 'refused'];
                if (now && resettable.indexOf(now) < 0) return;
                markForm(form, form.checkValidity() ? 'ready' : 'incomplete');
            }

            el.addEventListener('submit', onSubmit);
            el.addEventListener('input', onFormInput);
            el.addEventListener('change', onFormInput);
            el.addEventListener('focusin', onFormInput);
            return {
                // The game's word on a form it was sent: every copy drawn here is marked with it.
                status: function (id, status) {
                    Array.prototype.forEach.call(el.querySelectorAll('form.ms-form'), function (form) {
                        if (form.getAttribute('data-form') === id) markForm(form, status);
                    });
                },
                dispose: function () {
                    closeMenu();
                    el.removeEventListener('click', onClick);
                    el.removeEventListener('contextmenu', onContextMenu);
                    el.removeEventListener('keydown', onKeyDown);
                    el.removeEventListener('submit', onSubmit);
                    el.removeEventListener('input', onFormInput);
                    el.removeEventListener('change', onFormInput);
                    el.removeEventListener('focusin', onFormInput);
                },
            };
        },
    };

    // ── Wiki editor: wrap the current textarea selection with markdown markup ──
    // Mirrors the prototype WikiEditScreen toolbar. Dispatches an 'input' event so
    // Blazor's @oninput binding picks up the new value, then restores the selection.
    window.SharpMUSH.Wiki = {
        wrap: function (id, before, after, block) {
            var ta = document.getElementById(id);
            if (!ta) return;
            var s = ta.selectionStart, e = ta.selectionEnd;
            var val = ta.value;
            var sel = val.slice(s, e) || (block ? '' : 'text');
            var pre = (block && s > 0 && val[s - 1] !== '\n') ? '\n' : '';
            ta.value = val.slice(0, s) + pre + before + sel + after + val.slice(e);
            ta.dispatchEvent(new Event('input', { bubbles: true }));
            var pos = s + pre.length + before.length;
            ta.focus();
            ta.setSelectionRange(pos, pos + sel.length);
        },
    };

    // ── Help Drawer bridge ─────────────────────────────────────────────────────
    // Called by HelpDrawer.razor via JS interop to register a link interceptor on
    // the help content container. Also exposes window.SharpMUSH.Help.show(name)
    // so the Monaco hover command can open the drawer without needing a DotNetRef.
    window.SharpMUSH.Help = {
        _dotNetRef: null,

        // Called from HelpDrawer OnAfterRenderAsync — stores the DotNetRef and
        // attaches a click delegate on document to intercept help: links.
        registerLinkInterceptor: function (dotNetRef) {
            window.SharpMUSH.Help._dotNetRef = dotNetRef;

            function onClick(e) {
                var a = e.target.closest('a[href^="help:"]');
                if (!a) return;
                e.preventDefault();
                var name = a.getAttribute('href').slice(5); // strip "help:"
                dotNetRef.invokeMethodAsync('JsNavigateTo', name);
            }

            document.addEventListener('click', onClick);

            // Return a disposable object that removes the listener on dispose
            return {
                dispose: function () {
                    document.removeEventListener('click', onClick);
                    window.SharpMUSH.Help._dotNetRef = null;
                },
            };
        },

        // Called from Monaco sharpmush.showHelp command
        show: function (name) {
            var ref = window.SharpMUSH.Help._dotNetRef;
            if (ref && name) ref.invokeMethodAsync('JsNavigateTo', name);
        },
    };

    // ── File downloads ─────────────────────────────────────────────────────────
    // Hands text generated in .NET to the browser as a download, through a Blob URL.
    // The URL is released on a delay, not straight after the click: some browsers
    // start reading the blob asynchronously and drop a download revoked under them.
    window.SharpMUSH.Files = {
        saveText: function (fileName, mimeType, text) {
            var url = URL.createObjectURL(new Blob([text], { type: mimeType }));
            var a = document.createElement('a');
            a.href = url;
            a.download = fileName;
            a.click();
            setTimeout(function () { URL.revokeObjectURL(url); }, 10000);
        },
    };

})();
