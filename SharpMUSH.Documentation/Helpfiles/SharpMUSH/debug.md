<!-- help-article
{
  "corpus": "help",
  "id": "debug",
  "lookup": "debug",
  "aliases": [],
  "sections": [
    {
      "id": "debugging-example",
      "heading": "Debugging example",
      "lookup": "debug debugging example"
    },
    {
      "id": "debugging-a-package-from-the-portal",
      "heading": "Debugging a package from the portal",
      "lookup": "debug debugging a package from the portal"
    }
  ],
  "redirects": {
    "DEBUG2": "debug debugging example"
  }
}
-->
# DEBUG

**Flag: DEBUG (all types)**

The DEBUG flag is used for debugging MUSHcode. When an object is set DEBUG, all parser evaluation results will be shown to the object's owner and to any dbrefs in the object's DEBUGFORWARDLIST, in the format:

```text
#dbref! <string to evaluate> :
#dbref!  recursive evaluation of functions in string
#dbref! <string to evaluate> => <evaluated string>
```

Because the parser does recursive evaluations, you will see successive messages evaluating specific parts of an expression. This enables you to pinpoint exactly which evaluation is going wrong.

Objects run under this flag are computationally expensive, and can generate large amounts of spam, so this flag should only be set when needed, and cleared afterwards.

There's also a DEBUG attribute flag, which only affects a single attribute; see [attribute flags] for more information. You can also use the "}" command prefix to run a command with DEBUG output just once.


::: seealso
- [VERBOSE]
- [PUPPET]
- [}]
:::

## Debugging example

```sharp
> @create Test
> @set Test=DEBUG
> &cmd test=$wc *: say String %0 has [strlen(%0)] letters and [words(%0)] words.
> wc This is my test string

#14! String %0 has [strlen(%0)] letters and [words(%0)] words. :
#14!  strlen(%0) :
#14!   %0 => This is my test string
#14!  strlen(%0) => 22
#14!  words(%0) :
#14!   %0 => This is my test string
#14!  words(%0) => 5
#14! String %0 has [strlen(%0)] letters and [words(%0)] words. =>
String This is my test string has 22 letters and 5 words.

Test says, "String This is my test string has 22 letters and 5 words."
```

## Debugging a package from the portal

Staff who manage packages can capture a package's output without setting anything by hand. In the portal, open **Admin**, then **Packages**, open the menu on an installed package, and choose **Capture debug output**.

1. Choose the package's objects and what to capture: each expression and its result (DEBUG), each command it runs (VERBOSE), and what a thing hears (AUDIBLE with `@forwardlist`).
2. Run the command that fails, on the page, in any terminal, or by asking a player to try it again. Everything your character is told while the capture runs is kept on the page.
3. Choose **Finish and put back**, then read or copy the output.

The output goes to the character you play, through each object's `@debugforwardlist` and `@forwardlist`. Every flag and attribute the capture set goes back to what it was when you finish, when you leave the page, when the page stops checking in for a minute, after 15 minutes, or when the server next starts after a restart.

Rooms and exits never get AUDIBLE, because that would carry their sound into other rooms. A thing forwards what it hears only if it may forward to you: it controls you, is a wizard or has pemit_all, or passes your `@lock/forward`.
