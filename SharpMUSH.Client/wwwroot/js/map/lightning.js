// Lightning, for every view alike: it follows from the time alone.

/** Lightning: once in this long, and how it comes and goes, in milliseconds. It never flickers. */
const BOLT_MS = 17000, RISE_MS = 130, FALL_MS = 850;

/** How bright lightning is at a time, 0 to 1, and when that next changes, both for every view alike. */
export function lightning(now) {
    const turn = Math.floor(now / BOLT_MS), start = turn * BOLT_MS + 2000 + Math.abs(Math.sin(turn * 78.233) * 43758.5453) % 1 * (BOLT_MS - 6000), since = now - start;
    if (since < 0) return { bright: 0, next: start };
    if (since < RISE_MS) return { bright: since / RISE_MS, next: now + 40 };
    if (since < RISE_MS + FALL_MS) return { bright: (1 - (since - RISE_MS) / FALL_MS) ** 2, next: now + 40 };
    return { bright: 0, next: (turn + 1) * BOLT_MS };
}
