// The pointer's side of the tabletop overlay: dragging tokens, and saying which point of the map was pressed.
// A point is told in the units the map is drawn in, which the drawing's own matrix gives at any zoom.
export function open(root, dotNet) {
    const slack = 5;
    let drag = null;
    let over = 0;

    function point(event) {
        const ground = root.querySelector("svg");
        const matrix = ground && ground.getScreenCTM();
        return matrix && new DOMPoint(event.clientX, event.clientY).matrixTransform(matrix.inverse());
    }

    function tell(name, at, ...more) {
        if (at) dotNet.invokeMethodAsync(name, ...more, at.x, at.y).catch(() => { });
    }

    function hover(at, token) {
        const now = performance.now();
        if (now - over < 60) return;
        over = now;
        tell("Over", at, token);
    }

    function down(event) {
        const token = event.target.closest("[data-token]");
        if (!token || event.button !== 0) return;
        // The map would take the press for the start of its own drag.
        event.stopPropagation();
        // A second finger takes nothing from the first.
        if (drag || token.dataset.movable !== "true") return;
        const at = point(event);
        if (!at) return;
        drag = { token, id: token.dataset.token, pointer: event.pointerId, x: event.clientX, y: event.clientY, offX: Number(token.dataset.x) - at.x, offY: Number(token.dataset.y) - at.y, moved: false };
        token.setPointerCapture(event.pointerId);
    }

    function move(event) {
        if (!drag) {
            if (event.target.closest("[data-reach]")) hover(point(event), null);
            return;
        }
        if (event.pointerId !== drag.pointer) return;
        const [east, south] = [event.clientX - drag.x, event.clientY - drag.y];
        if (!drag.moved && Math.hypot(east, south) < slack) return;
        if (!drag.moved) {
            drag.moved = true;
            drag.token.classList.add("ttop-token--held");
            dotNet.invokeMethodAsync("Held", drag.id).catch(() => { });
        }
        drag.token.style.translate = `calc(-50% + ${east}px) calc(-50% + ${south}px)`;
        const at = point(event);
        if (at) hover({ x: at.x + drag.offX, y: at.y + drag.offY }, drag.id);
    }

    async function up(event) {
        if (!drag || event.pointerId !== drag.pointer) return;
        const held = drag;
        drag = null;
        if (!held.moved) return;
        // The click that ends a drag is no choice of the token.
        const swallow = (click) => { click.stopPropagation(); click.preventDefault(); };
        window.addEventListener("click", swallow, { capture: true, once: true });
        setTimeout(() => window.removeEventListener("click", swallow, { capture: true }), 0);
        const at = event.type === "pointerup" && point(event);
        try {
            if (at) await dotNet.invokeMethodAsync("Dropped", held.id, at.x + held.offX, at.y + held.offY);
        } catch { /* The page is going away. */ }
        held.token.classList.remove("ttop-token--held");
        held.token.style.translate = "";
    }

    function click(event) {
        if (event.target.closest("[data-press]")) tell("Pressed", point(event));
    }

    function touch(event) {
        if (event.target.closest("[data-token]")) event.stopPropagation();
    }

    function key(event) {
        // The page would scroll.
        if (event.key.startsWith("Arrow") && event.target.closest("[data-token]") || event.key === " " && event.target.closest(".ttop-door")) event.preventDefault();
    }

    const listeners = [["pointerdown", down], ["pointermove", move], ["pointerup", up], ["pointercancel", up], ["click", click], ["touchstart", touch], ["touchmove", touch], ["keydown", key]];
    for (const [name, listener] of listeners) root.addEventListener(name, listener, { passive: name !== "keydown" && name !== "pointerdown" });
    return { dispose() { for (const [name, listener] of listeners) root.removeEventListener(name, listener); } };
}
