// sharp-code.js: colours the ```sharp blocks of Markdown the portal renders in the browser (wiki pages, the
// help drawer, the welcome text) the way the help pages colour theirs. The server tokenises the code
// (api/help/highlight, SharpCodeHighlighter.cs); this file finds the blocks and puts the answer in.
//
// root is an element, or a CSS selector naming the containers to look in (".WikiContent").
// collect(root, batch) marks each block under root that has not been coloured with the batch and returns
// their text, in order. apply(root, batch, html) puts each answer in the block it marked, if the block still
// holds the text it was read with: a page that re-rendered in between keeps its new content. Each block
// keeps its place in the batch, so a block removed meanwhile does not shift the answers of the rest.
(function () {
    "use strict";

    window.SharpMUSH = window.SharpMUSH || {};

    // The blocks under root that match `block`, which is relative to the container.
    function find(root, block) {
        if (typeof root === "string") {
            const within = root.split(",").map(function (r) { return r.trim() + " " + block; }).join(", ");
            return Array.from(document.querySelectorAll(within));
        }
        return root && root.querySelectorAll ? Array.from(root.querySelectorAll(block)) : [];
    }

    window.SharpMUSH.SharpCode = {
        collect: function (root, batch) {
            const blocks = find(root, "pre > code.language-sharp:not([data-sx])");
            blocks.forEach(function (code, i) {
                code.setAttribute("data-sx", String(batch));
                code.sxSource = code.textContent;
                code.sxIndex = i;
            });
            return blocks.map(function (code) { return code.sxSource; });
        },

        apply: function (root, batch, html) {
            const blocks = find(root, 'pre > code.language-sharp[data-sx="' + String(batch) + '"]');
            blocks.forEach(function (code) {
                const answer = html && html[code.sxIndex];
                if (typeof answer === "string" && code.textContent === code.sxSource) {
                    code.innerHTML = answer;
                }
                code.setAttribute("data-sx", "done");
            });
        }
    };
})();
