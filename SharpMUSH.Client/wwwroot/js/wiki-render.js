// wiki-render.js — client-side post-render pass for wiki articles.
//
// Two jobs, both invoked from WikiDisplay.razor's OnAfterRenderAsync via JSInterop:
//   1. Mermaid: Markdig's Diagrams extension emits `<pre class="mermaid">…</pre>` for
//      ```mermaid fences; mermaid.js turns those into SVG. We initialise once with a
//      strict security profile (wiki pages are user-editable) and run it after each render.
//   2. Anchor scrolling: Blazor WASM has no built-in scroll-to-fragment, and its global
//      <a> click interceptor resolves bare `#frag` links against <base href="/">, sending
//      them to the site root. We intercept `a[href^="#"]` clicks in the capture phase
//      (before Blazor sees them), scroll to the target, and update the hash ourselves —
//      and scroll to the URL fragment on load / hashchange for deep links.
//
// Loaded as a classic script before blazor.webassembly.js (see index.html), so the global
// is present by the time OnAfterRenderAsync fires.
(function () {
    "use strict";

    window.SharpMUSH = window.SharpMUSH || {};

    let _initialised = false;
    let _mermaidInitialised = false;

    // A smooth scroll is movement, so a reader who asked for reduced motion jumps instead.
    function scrollBehavior() {
        return document.documentElement?.dataset.reduceMotion === "on" || window.matchMedia("(prefers-reduced-motion: reduce)").matches ? "auto" : "smooth";
    }

    // The element a fragment names: its id as written, or, for a heading whose id was pinned with capitals
    // ({#Where-They-Live}), the article heading whose id reads the same in lower case, since a [[Page#heading]]
    // link writes the fragment in lower case.
    function target(id) {
        const exact = document.getElementById(id);
        if (exact) return exact;
        const lower = id.toLowerCase();
        const byId = Array.from(document.querySelectorAll(".WikiContent [id]")).find(el => el.id.toLowerCase() === lower);
        if (byId) return byId;
        // A heading pinned with {#id} is still named by its text: [[Dragons#Lairs]] finds "## Lairs {#hoards}".
        // The link wrote the id the server makes from that text (no leading digits: "3 Lairs" is "lairs"), or,
        // for a heading whose text makes none ("2026"), the text itself.
        const slug = text => text.trim().toLowerCase().replace(/[^\p{L}\p{N}_.]+/gu, "-").replace(/^[^\p{L}]+|-+$/gu, "");
        const headings = Array.from(document.querySelectorAll(".WikiContent :is(h1,h2,h3,h4,h5,h6)"));
        const wanted = slug(id);
        return headings.find(el => wanted.length > 0 && slug(el.textContent) === wanted)
            || headings.find(el => el.textContent.trim().toLowerCase() === id.trim().toLowerCase())
            || null;
    }

    function scrollToHash() {
        const raw = window.location.hash;
        if (!raw || raw.length < 2) return;
        let id;
        try { id = decodeURIComponent(raw.slice(1)); } catch { id = raw.slice(1); }
        const el = target(id);
        if (el) el.scrollIntoView({ behavior: scrollBehavior(), block: "start" });
    }

    // Capture-phase handler: only acts on in-page fragment links inside wiki content,
    // so it never swallows real navigation links.
    function onDocumentClick(ev) {
        const anchor = ev.target && ev.target.closest ? ev.target.closest('a[href^="#"]') : null;
        if (!anchor) return;
        if (!anchor.closest(".WikiContent, .wiki-toc")) return;

        const href = anchor.getAttribute("href");
        if (!href || href.length < 2) return;
        let id;
        try { id = decodeURIComponent(href.slice(1)); } catch { id = href.slice(1); }
        const el = target(id);
        if (!el) return;

        // Stop Blazor's interceptor from turning "#frag" into a root navigation.
        ev.preventDefault();
        ev.stopPropagation();
        el.scrollIntoView({ behavior: scrollBehavior(), block: "start" });
        if (window.history && window.history.replaceState) {
            // Against the page's own address: a bare "#frag" resolves against <base href="/">, the site root.
            window.history.replaceState(null, "", window.location.pathname + window.location.search + href);
        } else {
            window.location.hash = href;
        }
    }

    window.SharpMUSH.WikiRender = {
        // Idempotent one-time setup. Called on the wiki view's first render.
        init: function () {
            if (_initialised) return;
            _initialised = true;

            // Mermaid is NOT initialised here any more. It is 2.57 MB and most wiki pages carry no
            // diagram at all, so it is fetched by render() below only once a page actually has one.

            // One global capture-phase listener handles every wiki page.
            document.addEventListener("click", onDocumentClick, true);
            window.addEventListener("hashchange", scrollToHash);
        },

        // Called after every article render: turn any new mermaid blocks into SVG, then
        // honour a deep-link fragment once the content (and its ids) exist in the DOM.
        render: async function () {
            // Only pay for mermaid on a page that has a diagram to draw. The selector is the same one
            // that drives the run below, so "is there anything to render?" and "what do we render?"
            // cannot disagree.
            const selector = ".WikiContent .mermaid:not([data-processed])";
            if (document.querySelector(selector)) {
                try {
                    await window.SharpMUSH.Assets.ensure("mermaid");
                    if (!_mermaidInitialised) {
                        _mermaidInitialised = true;
                        window.mermaid.initialize({
                            startOnLoad: false,
                            securityLevel: "strict", // no HTML labels / click handlers in diagrams
                            // Pair with the fixed diagram canvas in WikiDisplay.razor.css. SVGs retain
                            // their palette when the reader switches the surrounding portal theme.
                            theme: "dark",
                            themeVariables: { background: "#1f2020", edgeLabelBackground: "#1f2020" }
                        });
                    }
                    await window.mermaid.run({ querySelector: selector });
                } catch (e) {
                    // A diagram that will not draw leaves its source visible as a code block, which is
                    // the same thing an unsupported diagram type already does. The rest of the article
                    // and the anchor scroll below must still work.
                    console.warn("SharpMUSH.WikiRender: mermaid render failed", e);
                }
            }
            scrollToHash();
        }
    };
})();
