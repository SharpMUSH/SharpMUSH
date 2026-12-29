// The pointer's side of the tabletop: dragging tokens, drawing a box round them, opening menus, and saying which point of the map was pressed.
// A point is told in the units the map is drawn in, which the drawing's own matrix gives at any zoom. In a view that looks at the map from the side
// the drawing lies on a plane (data-map-plane), whose transform says it.
export function open(root, dotNet) {
    const slack = 5;
    const longPress = 500;
    const plane = root.closest("[data-map-plane]");
    const frame = root.closest(".map-frame") ?? plane?.parentElement ?? root;
    // The card stands at the corner of the frame there.
    if (plane) frame.style.setProperty("anchor-name", "--ttop-frame");
    let drag = null;
    let box = null;
    let press = null;
    let over = 0;
    let menuKeyAt = 0;

    const on = (event, selector) => event.target instanceof Element ? event.target.closest(selector) : null;
    const menu = () => root.querySelector("[data-ttop-menu]");
    const card = () => root.querySelector("[data-ttop-card]");

    function point(event) {
        if (plane) return onPlane(event);
        const ground = root.querySelector("svg");
        const matrix = ground && ground.getScreenCTM();
        return matrix && new DOMPoint(event.clientX, event.clientY).matrixTransform(matrix.inverse());
    }

    /** The point of the plane that is seen at one of the window; null when none is, as above the horizon. */
    function onPlane({ clientX, clientY }) {
        const { left, top } = frame.getBoundingClientRect();
        const [x, y] = [clientX - left - frame.clientLeft, clientY - top - frame.clientTop];
        const style = getComputedStyle(plane);
        const m = new DOMMatrixReadOnly(style.transform);
        // What a point of the plane is on the screen, as x, y and what both are divided by, set equal to where the pointer is.
        const [a, b, c] = [m.m11 - x * m.m14, m.m21 - x * m.m24, x * m.m44 - m.m41];
        const [d, e, f] = [m.m12 - y * m.m14, m.m22 - y * m.m24, y * m.m44 - m.m42];
        const whole = a * e - b * d;
        const [east, south] = [(c * e - b * f) / whole, (a * f - c * d) / whole];
        if (!Number.isFinite(east + south) || m.m14 * east + m.m24 * south + m.m44 <= 0) return null;
        const read = (name) => parseFloat(style.getPropertyValue(name)) || 0;
        return new DOMPoint(east / (read("--map-unit") || 1) + read("--map-left"), south / (read("--map-unit") || 1) + read("--map-top"));
    }

    function call(name, ...given) {
        return dotNet.invokeMethodAsync(name, ...given).catch(() => { /* The page is going away. */ });
    }

    function hover(at, token) {
        const now = performance.now();
        if (!at || now - over < 60) return;
        over = now;
        call("Over", token, at.x, at.y);
    }

    /** The click that ends a drag or a long press is no press on what is under it. */
    function swallow() {
        const eat = (click) => { click.stopPropagation(); click.preventDefault(); };
        window.addEventListener("click", eat, { capture: true, once: true });
        setTimeout(() => window.removeEventListener("click", eat, { capture: true }), 350);
    }

    function ask(event, token, door) {
        const at = point(event) ?? { x: 0, y: 0 };
        call("Asked", token, door, at.x, at.y, event.clientX, event.clientY);
    }

    // A phone that has no right-click: a finger that stays where it is opens the menu.
    function wait(event, token, door) {
        if (event.pointerType !== "touch") return;
        stopWaiting();
        const { clientX, clientY } = event;
        press = { pointer: event.pointerId, x: clientX, y: clientY, timer: setTimeout(() => {
            press = null;
            giveUp();
            swallow();
            ask({ clientX, clientY }, token, door);
        }, longPress) };
    }

    function stopWaiting() {
        if (press) clearTimeout(press.timer);
        press = null;
    }

    function down(event) {
        // A second finger is a pinch, and ends whatever the first began.
        if (event.pointerType === "touch" && !event.isPrimary) {
            stopWaiting();
            return;
        }
        if (event.button !== 0 || root.contains(event.target) && on(event, "[popover]")) return;
        const token = on(event, "[data-token]");
        if (token) {
            // The map would take the press for the start of its own drag.
            event.stopPropagation();
            wait(event, token.dataset.token, null);
            if (drag || token.dataset.movable !== "true") return;
            const at = point(event);
            if (!at) return;
            const others = "picked" in token.dataset ? [...root.querySelectorAll("[data-token][data-picked]")].filter((other) => other !== token) : [];
            drag = { token, all: [token, ...others], id: token.dataset.token, pointer: event.pointerId, x: event.clientX, y: event.clientY, from: at, offX: Number(token.dataset.mapX) - at.x, offY: Number(token.dataset.mapY) - at.y, moved: false };
            token.setPointerCapture(event.pointerId);
            return;
        }
        const door = on(event, "[data-door]");
        wait(event, null, door ? door.dataset.door : null);
        if (event.shiftKey && root.dataset.box && !door) {
            const at = point(event);
            if (!at) return;
            event.stopPropagation();
            event.preventDefault();
            const drawn = document.createElement("div");
            drawn.className = "ttop-box";
            root.append(drawn);
            box = { drawn, at, pointer: event.pointerId };
            frame.setPointerCapture(event.pointerId);
        }
    }

    function move(event) {
        if (press && event.pointerId === press.pointer && Math.hypot(event.clientX - press.x, event.clientY - press.y) > slack) stopWaiting();
        if (box && event.pointerId === box.pointer) {
            event.stopPropagation();
            const to = point(event);
            if (!to) return;
            const [left, top, unit] = [Math.min(box.at.x, to.x), Math.min(box.at.y, to.y), "var(--map-unit)"];
            box.drawn.style.cssText = `left:calc((${left} - var(--map-left)) * ${unit});top:calc((${top} - var(--map-top)) * ${unit});width:calc(${Math.abs(to.x - box.at.x)} * ${unit});height:calc(${Math.abs(to.y - box.at.y)} * ${unit})`;
            return;
        }
        if (!drag) {
            if (on(event, "[data-reach], [data-press], [data-token]")) hover(point(event), null);
            return;
        }
        if (event.pointerId !== drag.pointer) return;
        const [east, south] = [event.clientX - drag.x, event.clientY - drag.y];
        if (!drag.moved && Math.hypot(east, south) < slack) return;
        if (!drag.moved) {
            drag.moved = true;
            for (const token of drag.all) token.classList.add("ttop-token--held");
            root.classList.add("ttop--dragging");
            call("Held", drag.id);
        }
        const at = point(event);
        if (plane && !at) return;
        const [right, down] = plane ? [`${at.x - drag.from.x} * var(--map-unit)`, `${at.y - drag.from.y} * var(--map-unit)`] : [`${east}px`, `${south}px`];
        for (const token of drag.all) token.style.translate = `calc(-50% + ${right}) calc(-50% + ${down})`;
        if (at) hover({ x: at.x + drag.offX, y: at.y + drag.offY }, drag.id);
    }

    function letGo(held) {
        root.classList.remove("ttop--dragging");
        for (const token of held.all) {
            token.classList.remove("ttop-token--held");
            token.style.translate = "";
        }
    }

    /** Puts what is dragged back where it was. */
    function giveUp() {
        const held = drag;
        drag = null;
        if (!held?.moved) return;
        letGo(held);
        call("Dropped", held.id, null, null);
    }

    async function up(event) {
        if (press?.pointer === event.pointerId) stopWaiting();
        if (box && event.pointerId === box.pointer) {
            const [drawn, from, to] = [box.drawn, box.at, point(event)];
            box = null;
            drawn.remove();
            swallow();
            if (to && event.type === "pointerup") call("Boxed", Math.min(from.x, to.x), Math.min(from.y, to.y), Math.max(from.x, to.x), Math.max(from.y, to.y));
            return;
        }
        if (!drag || event.pointerId !== drag.pointer) return;
        const held = drag;
        const at = event.type === "pointerup" ? point(event) : null;
        if (!at) {
            giveUp();
            return;
        }
        drag = null;
        if (!held.moved) return;
        swallow();
        await call("Dropped", held.id, at.x + held.offX, at.y + held.offY);
        letGo(held);
    }

    function click(event) {
        if (!on(event, "[data-press]")) return;
        const at = point(event);
        if (at) call("Pressed", at.x, at.y);
    }

    function touch(event) {
        if (on(event, "[data-token]")) event.stopPropagation();
    }

    /** With Shift the browser's own menu opens, as everywhere in the portal. */
    function context(event) {
        const keyed = Date.now() - menuKeyAt < 1000;
        menuKeyAt = 0;
        if (event.shiftKey && !keyed || !event.target.isConnected || on(event, "[popover]")) return;
        const row = on(event, "[data-token-row]");
        if (!row && !frame.contains(event.target)) return;
        event.preventDefault();
        event.stopPropagation();
        // A long press asked already.
        if (!press && event.pointerType === "touch") return;
        stopWaiting();
        giveUp();
        const token = on(event, "[data-token]");
        ask(event, row ? row.dataset.tokenRow : token ? token.dataset.token : null, on(event, "[data-door]")?.dataset.door ?? null);
    }

    /** The contextmenu that follows Shift+F10 can carry the Shift. */
    function menuKey(event) {
        if (event.key === "ContextMenu" || event.key === "F10" && event.shiftKey) menuKeyAt = Date.now();
    }

    function key(event) {
        // The page would scroll.
        if (event.key.startsWith("Arrow") && on(event, "[data-token]") || event.key === " " && on(event, ".ttop-door")) event.preventDefault();
    }

    function shortcut(event) {
        const typing = on(event, "input, textarea, select, [contenteditable]");
        if (event.defaultPrevented || typing || menu()?.matches(":popover-open") || document.querySelector("[role=dialog]")) return;
        if (event.key === "Escape") {
            if (drag?.moved) giveUp();
            else call("Escaped");
        } else if (event.key.toLowerCase() === "z" && (event.ctrlKey || event.metaKey) && !event.shiftKey && root.dataset.undo) {
            event.preventDefault();
            call("Undone");
        }
    }

    function steer(event) {
        const list = on(event, "[role=menu]");
        const opened = menu();
        if (!opened || !list || !opened.contains(list)) return;
        const items = [...list.querySelectorAll("button:not(:disabled)")].filter((item) => item.offsetParent);
        const at = items.indexOf(document.activeElement);
        const go = (index) => { event.preventDefault(); items[(index + items.length) % items.length]?.focus(); };
        if (event.key === "ArrowDown") go(at + 1);
        else if (event.key === "ArrowUp") go(at - 1);
        else if (event.key === "Home") go(0);
        else if (event.key === "End") go(items.length - 1);
        else if (event.key === "ArrowRight" && document.activeElement?.getAttribute("aria-haspopup")) { event.preventDefault(); document.activeElement.click(); }
        else if (event.key === "ArrowLeft" && list.classList.contains("ttop-items--sub")) { event.preventDefault(); opened.querySelector("[aria-expanded=true]")?.focus(); }
    }

    // The card follows what Blazor says of it. One that comes while a menu is open waits, so it never covers the menu.
    function settle() {
        const at = card();
        if (!at?.isConnected || !at.showPopover) return;
        const wanted = at.dataset.open === "true";
        if (at.matches(":popover-open") !== wanted && !(wanted && menu()?.matches(":popover-open"))) at.togglePopover(wanted);
    }
    const watcher = new MutationObserver(settle);
    watcher.observe(root, { subtree: true, childList: true, attributes: true, attributeFilter: ["data-open"] });
    settle();

    const listeners = [["pointerdown", down], ["pointermove", move], ["pointerup", up], ["pointercancel", up], ["touchstart", touch], ["touchmove", touch], ["keydown", key]];
    // Before the map's own listeners, which are on the same element.
    for (const [name, listener] of listeners) frame.addEventListener(name, listener, { capture: true, passive: name !== "keydown" && name !== "pointerdown" });
    root.addEventListener("click", click);
    root.addEventListener("keydown", steer);
    document.addEventListener("contextmenu", context, { capture: true });
    document.addEventListener("keydown", menuKey, { capture: true });
    window.addEventListener("keydown", shortcut);

    return {
        /** Shows the menu that was just drawn at a point of the window, and wholly in it. */
        menu(key, left, top) {
            const shown = menu();
            if (!shown?.showPopover) return;
            const fresh = !shown.matches(":popover-open");
            if (fresh) {
                const closed = (event) => {
                    if (event.newState !== "closed") return;
                    shown.removeEventListener("toggle", closed);
                    call("MenuClosed", key);
                    settle();
                };
                shown.addEventListener("toggle", closed);
                shown.showPopover();
            }
            const { width, height } = shown.getBoundingClientRect();
            shown.style.left = `${Math.max(8, Math.min(left, innerWidth - width - 8))}px`;
            shown.style.top = `${Math.max(8, Math.min(top, innerHeight - height - 8))}px`;
            const lists = shown.querySelectorAll("[role=menu]");
            if (fresh || lists.length > 1 && !lists[1].contains(document.activeElement)) [...lists[lists.length - 1].querySelectorAll("button:not(:disabled)")].find((item) => item.offsetParent)?.focus({ preventScroll: true });
        },
        /** Where a menu goes that the card opens. */
        under() {
            const at = card()?.getBoundingClientRect();
            return at ? [at.left, at.bottom + 4] : null;
        },
        dispose() {
            stopWaiting();
            watcher.disconnect();
            for (const [name, listener] of listeners) frame.removeEventListener(name, listener, { capture: true });
            root.removeEventListener("click", click);
            root.removeEventListener("keydown", steer);
            document.removeEventListener("contextmenu", context, { capture: true });
            document.removeEventListener("keydown", menuKey, { capture: true });
            window.removeEventListener("keydown", shortcut);
        },
    };
}

/** The picture chosen in a file input, no larger than a token ever needs, as { name, data } in base 64; null when it is none. */
export async function picture(input) {
    const file = input.files?.[0];
    input.value = "";
    if (!file) return null;
    try {
        const drawn = await createImageBitmap(file);
        const scale = Math.min(1, 640 / Math.max(drawn.width, drawn.height));
        const canvas = new OffscreenCanvas(Math.max(1, Math.round(drawn.width * scale)), Math.max(1, Math.round(drawn.height * scale)));
        canvas.getContext("2d").drawImage(drawn, 0, 0, canvas.width, canvas.height);
        const bytes = new Uint8Array(await (await canvas.convertToBlob({ type: "image/webp", quality: .9 })).arrayBuffer());
        let text = "";
        for (let at = 0; at < bytes.length; at += 32768) text += String.fromCharCode(...bytes.subarray(at, at + 32768));
        return { name: file.name, data: btoa(text) };
    } catch {
        return null;
    }
}
