## Markdown or SharpMUSH text

What you type after a +bb command is evaluated once, as you, as `say` is, so a bracket runs a function. Put a backslash before a bracket to keep it.

Posts and comments are Markdown unless you say otherwise, laid out the same way for everyone, in the game and in the web portal. Add `/mush` to a post, comment or edit to write SharpMUSH text instead, shown as it is with no Markdown layout. What you type, +bbwrite lines included, is evaluated as you type it. A /mush post written in the portal is evaluated once, as you, when you post it. What it produced is kept, and nothing in it is evaluated again. `/md` asks for Markdown when your default is SharpMUSH text.

- `+bboptions`: your settings.
- `+bboptions format=mush`: make SharpMUSH text your default. `format=md` goes back.
- `+bboptions notify=off`: no notices of new posts or comments on any board.
