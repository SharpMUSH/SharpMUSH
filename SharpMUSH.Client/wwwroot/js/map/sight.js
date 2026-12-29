// Whether anyone can see a drawing: it is drawn only while someone can. What moves follows from the time, so one that was
// out of sight comes back as it would have been.

/**
 * Follows whether an element is in sight: some of it in view, neither scrolled past nor folded away, on a tab that is in front.
 * `changed` is called each time that changes. Until the browser has looked, it is not.
 * @param {Element} element
 * @param {() => void} changed
 */
export function sight(element, changed) {
    let inView = typeof IntersectionObserver !== 'function', seen = false;
    const look = () => {
        const now = inView && document.visibilityState !== 'hidden';
        if (now === seen) return;
        seen = now;
        changed();
    };
    const observer = inView ? null : new IntersectionObserver(entries => {
        inView = entries.at(-1).isIntersecting;
        look();
    });
    seen = inView && document.visibilityState !== 'hidden';
    observer?.observe(element);
    document.addEventListener('visibilitychange', look);
    return {
        get seen() { return seen; },
        end() {
            observer?.disconnect();
            document.removeEventListener('visibilitychange', look);
        },
    };
}
