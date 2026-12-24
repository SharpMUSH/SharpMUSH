// What crosses the air over a level or comes down through it: birds, bats, leaves, snow. Only where each is; a view draws it.

/** How long a wing takes from one frame to the next, and how long a bird flaps and then glides, in milliseconds. */
const FLAP_MS = 130, FLAPS_MS = 2100, GLIDE_MS = 1700;
/** How far past the view a creature comes from and leaves to, in tiles. */
const MARGIN = 3;
/** How long after a view opens the first may come, in milliseconds. */
const FIRST_MS = 3500;

/**
 * What is in the air over a level. `step(now, view)` moves it on to a time in milliseconds and gives what is there, each with
 * the point of the ground it is over and its height, in tiles, which `cut` of the sheet it is, whether it heads west, and how much of it
 * shows; `view` is the part of the map in view, in tiles, `upright` where height is not drawn as a way north. Creatures come from outside that view, cross it and are gone; snow and
 * leaves come down anywhere in it.
 */
export class Flock {
    constructor(flights, random = Math.random) {
        this.random = random;
        this.kinds = flights.map(flight => ({ flight, flying: [], next: null }));
        this.last = null;
    }

    /** What is over a level: the flock that was there with its pictures at another size, when it is the same kinds; else another. */
    static over(flights, before) {
        if (before?.kinds.length !== flights.length || before.kinds.some(({ flight }, i) => flight.motion !== flights[i].motion || flight.count !== flights[i].count || flight.variants !== flights[i].variants)) return new Flock(flights);
        before.kinds.forEach((kind, i) => { kind.flight = flights[i]; });
        return before;
    }

    /** When the next one comes, for a view that has nothing to draw until then. */
    get next() { return Math.min(...this.kinds.map(kind => kind.next ?? 0)); }

    between(low, high) { return low + (high - low) * this.random(); }

    step(now, view) {
        // A tab that was left goes on from where it was.
        const passed = this.last === null ? 0 : Math.min(200, Math.max(0, now - this.last)) / 1000, seen = [];
        this.last = now;
        for (const kind of this.kinds) {
            const { flight } = kind, falls = flight.motion === 'fall';
            const wide = view.right - view.left, high = view.bottom - view.top, pace = Math.max(1, wide / 40);
            for (const one of kind.flying) {
                one.age += passed;
                one.x += one.vx * passed * (falls ? 1 : pace);
                one.y += one.vy * passed * (falls ? 1 : pace);
            }
            const inside = one => falls ? one.age < one.life
                : one.x > view.left - MARGIN - 1 && one.x < view.right + MARGIN + 1 && one.y > view.top - MARGIN - 1 && one.y < view.bottom + flight.height + MARGIN + 1;
            kind.flying = kind.flying.filter(inside);
            const crossing = falls ? flight.height / flight.speed : (wide + 2 * MARGIN) / (flight.speed * pace), gap = () => 1000 * crossing / flight.count * this.between(0.6, 1.8);
            if (kind.next === null) {
                kind.next = falls ? now : now + this.between(0, Math.min(FIRST_MS, gap()));
                // Snow is falling already when the map opens.
                if (falls) for (let i = 0; i < flight.count * 0.7; i++) kind.flying.push(this.fall(flight, view, this.random()));
            }
            if (now >= kind.next && kind.flying.length < flight.count) {
                kind.flying.push(falls ? this.fall(flight, view, 0) : this.cross(flight, view, high));
                kind.next = now + gap();
            }
            for (const one of kind.flying) seen.push(this.shown(flight, one, now));
        }
        return seen;
    }

    cross({ speed, height, variants }, view, high) {
        const west = this.random() < 0.5, way = this.between(-0.4, 0.4), fast = speed * this.between(0.85, 1.15);
        return {
            x: west ? view.right + MARGIN : view.left - MARGIN, y: view.top + (view.upright ? 0 : height) + high * this.between(0.05, 0.95),
            vx: Math.cos(way) * fast * (west ? -1 : 1), vy: Math.sin(way) * fast, age: 0, phase: this.random() * 6.2832, variant: Math.floor(this.random() * variants),
        };
    }

    fall({ speed, height, variants }, view, part) {
        const life = height / speed;
        return {
            x: this.between(view.left, view.right), y: this.between(view.top, view.bottom + (view.upright ? 0 : height)), vx: speed * 0.3, vy: 0,
            age: part * life, life, phase: this.random() * 6.2832, variant: Math.floor(this.random() * variants),
        };
    }

    shown({ cut, motion, height }, { x, y, vx, age, life, phase, variant }, now) {
        const turn = now + phase * 1000;
        const beat = motion === 'fly' ? (turn % (FLAPS_MS + GLIDE_MS) < FLAPS_MS ? Math.floor(turn / FLAP_MS) : 0) : Math.floor(turn / (motion === 'flutter' ? FLAP_MS * 0.7 : FLAP_MS * 3));
        const left = cut.left + variant * cut.width, top = cut.top + beat % cut.frames * cut.height;
        const at = { cut: [left, top, cut.width, cut.height], west: vx < 0, shows: 1, shadow: true };
        switch (motion) {
            case 'fall': {
                const part = age / life;
                return { ...at, x: x + 0.35 * Math.sin(age * 1.7 + phase), y, height: height * (1 - part), west: false, shadow: false, shows: Math.min(1, part * 6, (1 - part) * 6) };
            }
            case 'flutter':
                return {
                    ...at, x: x + 0.7 * Math.sin(age * 2.3 + phase), y: y + 0.6 * Math.sin(age * 3.1 + phase * 2),
                    height: height * (1 + 0.25 * Math.sin(age * 4.3 + phase)),
                };
            default:
                return { ...at, x, y, height: height * (1 + 0.06 * Math.sin(age * 1.3 + phase)) };
        }
    }
}
