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
    },
    {
      "id": "colours",
      "heading": "Colours",
      "lookup": "debug colours"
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

Because the parser does recursive evaluations, you will see successive messages evaluating specific parts of an expression. This enables you to pinpoint exactly which evaluation is going wrong. For the colours these lines come in, see [debug colours].

Objects run under this flag are computationally expensive, and can generate large amounts of spam, so this flag should only be set when needed, and cleared afterwards.

There's also a DEBUG attribute flag, which only affects a single attribute; see [attribute flags] for more information. You can also use the "}" command prefix to run a command with DEBUG output just once, or [dbg] to see the DEBUG output of everything a command reaches, queued work included, without setting the flag.


::: seealso
- [VERBOSE]
- [PUPPET]
- [dbg]
- [}]
- [DEBUGFORWARDLIST]
- [TRACE()]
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

Staff who manage packages can read a command's debug output in the portal. Open **Admin**, then **Packages**, open the menu on an installed package, and choose **Capture debug output**.

1. Choose what else to show: each command the objects run, and what they hear.
2. Type the command that fails and choose **Run**.
3. Read the output, or choose **Copy** to copy it to the clipboard.

The page runs the command with `dbg` on the portal's background terminal, so none of it shows in your play terminal. The output is complete once everything the command queued has run; **Stop** ends it early. See [dbg].

## Colours

A client that shows colour gets DEBUG and VERBOSE lines in the reader's theme colours:

- the `#dbref!` or `#dbref]` marker, `:` and `=>` dimmed
- function names, commands and substitutions coloured as in a code example
- each matching pair of brackets in the colour of its depth, in bold
- the result in bold, or in the error colour when it is an error

The text is the same with or without colour.
