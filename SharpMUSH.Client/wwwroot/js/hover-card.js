// Hover cards: a small panel that shows while the pointer is over its host or focus is inside it (an exit's preview in
// Play's sidebar, a guide tip). The host is marked data-hover-host and holds its card, marked data-hover-card and
// popover="manual".
//
// A card opens in the browser's top layer (the Popover API), above every page box, so nothing a theme or a layout puts
// on the boxes around it (overflow, clip-path, a mask, a filter, a transform, an isolated stacking context, a z-index)
// can hide or cut it. It is placed beside its host with CSS anchor positioning: each host gets an anchor name of its
// own here, and the card's CSS says which side of the anchor it sits on. Where the browser has no anchor positioning,
// the card is placed from the host's box instead, by the side its data-hover-card value names (start: before the host;
// below; below-end: below, its end edge on the host's).
//
// The card stays while the pointer crosses from the host to it (it is inside the host, so the pointer never left), and
// closes a moment after the pointer and focus have both gone (--delay-hover-leave), so a path that grazes the edge does
// not close it. Only one card shows at a time: opening one closes the others at once, so a pointer moving quickly down a
// list never leaves a trail of them. Two stay: a card inside the other's host, and a card the keyboard is in, which
// would lose its focus. Escape closes the card in front (the one opened last, wherever focus is), and it stays closed until
// the pointer or focus comes back into the host. A touch opens nothing, by hover or by the focus a tap gives a control: a tap goes
// straight to the control. Without anchor positioning a placed card does not follow its host, so a scroll or a resize
// closes it.
(function () {
    'use strict';
    window.SharpMUSH = window.SharpMUSH || {};

    var HOST = '[data-hover-host]';
    var CARD = '[data-hover-card]';
    var DEFAULT_DELAY = 250;
    var anchors = 0;
    // The hosts whose cards are open, in the order they opened; the last is the one in front.
    var open = [];
    // How the reader last pressed: 'touch' between a tap and the next key, so the focus a tap gives opens nothing.
    var lastPress = '';

    function hostOf(node) {
        return node && node.closest ? node.closest(HOST) : null;
    }

    function cardOf(host) {
        return host.querySelector(CARD);
    }

    function isOpen(card) {
        try { return card.matches(':popover-open'); } catch (e) { return false; }
    }

    // A time written as CSS writes one ("0.25s", "250ms"), in milliseconds.
    function parseDelay(text) {
        var m = /^\s*(-?[\d.]+)\s*(ms|s)\s*$/.exec(text || '');
        if (!m) return DEFAULT_DELAY;
        var n = parseFloat(m[1]) * (m[2] === 's' ? 1000 : 1);
        return isFinite(n) && n >= 0 ? n : DEFAULT_DELAY;
    }

    function supportsAnchors() {
        return !!(window.CSS && window.CSS.supports && window.CSS.supports('anchor-name: --a'));
    }

    // Where a card goes without anchor positioning: beside the host's box, by its side, kept on the screen.
    function place(side, host, card, view) {
        var left;
        var top;
        if (side === 'start') {
            left = host.left - card.width;
            top = Math.min(host.top, view.height - card.height);
        } else {
            left = side === 'below-end' ? host.right - card.width : host.left;
            top = host.bottom + card.height > view.height ? host.top - card.height : host.bottom;
        }
        left = Math.max(0, Math.min(left, view.width - card.width));
        top = Math.max(0, top);
        return { left: left, top: top };
    }

    // Names the host as what the card is placed beside.
    function anchor(host, card) {
        if (!host.__hoverAnchor) {
            host.__hoverAnchor = '--hover-host-' + (++anchors);
            host.style.setProperty('anchor-name', host.__hoverAnchor);
        }
        card.style.setProperty('position-anchor', host.__hoverAnchor);
    }

    // Places an open card where the browser has no anchor positioning.
    function settle(host, card) {
        if (supportsAnchors()) return;
        var spot = place(card.getAttribute('data-hover-card'), host.getBoundingClientRect(), card.getBoundingClientRect(),
            { width: window.innerWidth, height: window.innerHeight });
        card.style.left = spot.left + 'px';
        card.style.top = spot.top + 'px';
    }

    // Closes the cards of the other hosts as one opens.
    function closeOthers(host) {
        open.slice().forEach(function (other) {
            if (other === host || other.contains(host) || host.contains(other)) return;
            var card = cardOf(other);
            if (card && card.contains(document.activeElement)) return;
            hide(other);
        });
    }

    function show(host) {
        clearTimeout(host.__hoverHide);
        host.__hoverHide = 0;
        if (host.__hoverDismissed) return;
        var card = cardOf(host);
        if (!card || typeof card.showPopover !== 'function') return;
        closeOthers(host);
        if (isOpen(card)) return;
        anchor(host, card);
        try { card.showPopover(); } catch (e) { return; }
        if (open.indexOf(host) < 0) open.push(host);
        settle(host, card);
    }

    function hide(host) {
        clearTimeout(host.__hoverHide);
        host.__hoverHide = 0;
        var at = open.indexOf(host);
        if (at >= 0) open.splice(at, 1);
        var card = cardOf(host);
        if (card && isOpen(card)) {
            try { card.hidePopover(); } catch (e) { /* already gone */ }
        }
    }

    function held(host) {
        var active = document.activeElement;
        var hovered = false;
        try { hovered = host.matches(':hover'); } catch (e) { hovered = false; }
        return hovered || (!!active && host.contains(active));
    }

    // The pointer or focus left: close after the delay, unless it came back by then.
    function leave(host) {
        clearTimeout(host.__hoverHide);
        var delay = parseDelay(window.getComputedStyle(host).getPropertyValue('--delay-hover-leave'));
        host.__hoverHide = setTimeout(function () {
            host.__hoverHide = 0;
            if (held(host)) return;
            host.__hoverDismissed = false;
            hide(host);
        }, delay);
    }

    // The pointer or focus came into the host from outside it, not from one of its parts to another: a card
    // Escape closed may open again.
    function enter(host, e) {
        if (!(e.relatedTarget && host.contains(e.relatedTarget))) host.__hoverDismissed = false;
        show(host);
    }

    document.addEventListener('pointerover', function (e) {
        if (e.pointerType === 'touch') return;
        var host = hostOf(e.target);
        if (host) enter(host, e);
    });

    document.addEventListener('pointerout', function (e) {
        if (e.pointerType === 'touch') return;
        var host = hostOf(e.target);
        if (host && !(e.relatedTarget && host.contains(e.relatedTarget))) leave(host);
    });

    document.addEventListener('pointerdown', function (e) {
        lastPress = e.pointerType || '';
    }, true);

    document.addEventListener('focusin', function (e) {
        if (lastPress === 'touch') return;
        var host = hostOf(e.target);
        if (host) enter(host, e);
    });

    document.addEventListener('focusout', function (e) {
        var host = hostOf(e.target);
        if (host && !(e.relatedTarget && host.contains(e.relatedTarget))) leave(host);
    });

    // Capture, so the Escape that closes a card is not also the one that closes the sheet or dialog behind it.
    document.addEventListener('keydown', function (e) {
        lastPress = '';
        if (e.key !== 'Escape') return;
        while (open.length && !(cardOf(open[open.length - 1]) && isOpen(cardOf(open[open.length - 1])))) open.pop();
        // A card opened by its own button (popovertarget, the tap that opens a Play settings tip) never went through
        // show(); the one open last in the page is the one in front.
        var host = open[open.length - 1] || openedNatively();
        if (!host) return;
        host.__hoverDismissed = true;
        hide(host);
        // Cancelled too: an Escape left to the browser is also a close request, which would close the menu
        // (popover="auto") the card sits in.
        e.preventDefault();
        e.stopPropagation();
    }, true);

    function openedNatively() {
        if (typeof document.querySelectorAll !== 'function') return null;
        var cards = document.querySelectorAll(CARD + ':popover-open');
        var card = cards[cards.length - 1];
        return card && typeof card.closest === 'function' ? card.closest(HOST) : null;
    }

    // A card its own button opens (popovertarget, by a tap) does not go through show(), and is placed here.
    function placing(when) {
        return function (e) {
            if (!e.target.matches || !e.target.matches(CARD)) return;
            var host = hostOf(e.target);
            if (!host) return;
            if (e.newState === 'open') when(host, e.target);
            else if (!isOpen(e.target) && open.indexOf(host) >= 0) open.splice(open.indexOf(host), 1);
        };
    }

    document.addEventListener('beforetoggle', placing(anchor), true);
    document.addEventListener('toggle', placing(function (host, card) {
        // It may have closed again before the browser told of its opening.
        if (!isOpen(card)) return;
        if (open.indexOf(host) < 0) open.push(host);
        settle(host, card);
    }), true);

    function closePlaced() {
        if (supportsAnchors()) return;
        open.slice().forEach(hide);
    }

    window.addEventListener('scroll', closePlaced, true);
    window.addEventListener('resize', closePlaced);

    window.SharpMUSH.HoverCard = { parseDelay: parseDelay, place: place };
})();
