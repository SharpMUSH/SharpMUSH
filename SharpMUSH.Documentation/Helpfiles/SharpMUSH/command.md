<!-- help-article
{
  "corpus": "help",
  "id": "command",
  "lookup": "@command",
  "since": "0.9.0",
  "aliases": [],
  "sections": [
    {"id": "alias-clone", "heading": "Aliases, clones and switches", "lookup": "@command switches", "aliases": ["@command/alias", "@command/clone", "@command/delete", "@command/disable", "@command/enable", "@command/quiet"]},
    {"id": "restrict", "heading": "Restricting a command", "lookup": "@command restrictions", "aliases": ["@command/restrict"]},
    {"id": "args", "heading": "Naming arguments", "lookup": "@command arguments", "aliases": ["@command/args"]},
    {"id": "permanent", "heading": "Making changes permanent", "lookup": "@command permanent changes"},
    {
      "id": "added-commands",
      "heading": "Adding commands",
      "lookup": "@command added commands",
      "aliases": ["@command/add"]
    },
    {"id": "tokens", "heading": "Token commands", "lookup": "@command tokens"},
    {
      "id": "examples",
      "heading": "Added command example",
      "lookup": "@command examples"
    }
  ],
  "redirects": {
    "@command2": "@command added commands",
    "@command3": "@command examples"
  }
}
-->
# @command

`@command <command>`<br>
`@command/<switch> <command>`<br>
`@command/alias <command>=<alias>`<br>
`@command/clone <command>=<clone>`<br>
`@command/restrict <command>=<restriction> [" <error message>]`<br>
`@command/args <command>=[<name> ...]`

@command can be used for adding new built-in commands, altering the way a built-in command works, and displaying information about how commands currently work.

With no switches, @command shows all sorts of interesting information about how a command is parsed. Any player can use @command with no switch, while the switches are Wizard-only. Everything the switches change lasts until the server restarts.

- [@command switches]: `/alias`, `/clone`, `/delete`, `/disable`, `/enable` and `/quiet`
- [@command restrictions]: who may use a command, and the refusal message
- [@command arguments]: naming a command's arguments for its hooks
- [@command permanent changes]: configuration options, and commands that cannot be disabled
- [@command added commands]: new commands with `/add`, and how they parse
- [@command tokens]: one-character added commands, typed glued to their argument
- [@command examples]: an added command hooked to a $-command

## Aliases, clones and switches

`@command/alias <command>=<alias>`<br>
`@command/clone <command>=<clone>`

The `/alias` switch creates an alias for `<command>`, allowing players to type `<alias>` to run `<command>`. A `<command>` with switches gives an alias that carries them: after `@command/alias @pemit/noeval=@np`, `@np me=[add(1,1)]` sends `[add(1,1)]`, and `@np/list` adds `/list` to them. The `/clone` switch creates a separate copy of `<command>`, which works the same initially but can be restricted, @hooked, etc, separately.

Switches include:
- /add : Add a new command that does nothing, but can be @hook'd.
- /delete : Delete a command added with @command/add or /alias. God only.
- /disable : Disable a command added in the hardcode. A disabled command is not a command at all: what was typed goes on to $-commands and then Huh?.
- /enable : Re-enable a command disabled with @command/disable.
- /off and /on : the same as /disable and /enable.

The `/quiet` switch can be used to suppress output from @command.

## Restricting a command

`@command/restrict <command>=<restriction> [" <error message>]`

`@command/restrict` can be used to restrict who can use `<command>`. See [restrict] for more information.

`<restriction>` is a lock, or words naming who may use the command: flag and power names, `admin` (royalty or wizard), `player`, `thing`, `room`, `exit` or `any`, `god`, `noguest`, `nogagged`, `nofixed`, `noapp` (refused to an app acting for a player), each negated with `!`, and `nobody`, which disables the command. Naming a type restricts the command to it, so `@command/restrict foo=player thing` leaves it usable by players and things only, while `!player` (or `noplayer`) leaves every other type. A `<error message>` after a `"` is shown to anyone the restriction refuses, instead of "Permission denied." and the reason (the permissions that would pass the restriction, when it names only permissions, powers, WIZARD or ROYALTY); a bare `"` clears it.

## Naming arguments

`@command/args <command>=[<name> ...]`

`@command/args` names the command's arguments for its @hooks: in order, the left side and then each right-side argument. A hook reads each as `%<name>` as well as `LSA<n>` (see [@hook]). The last name can take the rest of the arguments, in the same shapes as `@function/args` (`parts...`, `key...|value...`, `case...|result... default`, or a bare `...` for pairs); see [named arguments commands]. With no names, the names are cleared. It needs the config.admin permission and, like the other switches, lasts until the server restarts.

## Making changes permanent

Everything these switches change lasts until the server restarts. To make a change permanent, put an alias in the `command_aliases` configuration option and a restriction in `command_restrictions`. A permanent added command, hooked to a $-command, goes in a package's `commands:` list, which the server adds again on every start. Changing `command_restrictions` takes effect at once. It first puts every command it names, before or after the change, back to its original restriction, then applies the new setting. A live `@command/restrict` on one of those commands lasts only until the next restart or the next change to `command_restrictions`. HUH_COMMAND, @CHAT and GOTO are run by the game itself and cannot be disabled, and @command is always enabled.

## Adding commands

`@command/add` creates new commands which are matched before normal $-commands, and which can be set not to parse their arguments, but (via @hook) can still execute softcode like an $-command.

You can use these additional switches, along with `@command/add`, to control how the new command parses its arguments:

- /noparse : The command does not evaluate the leftside arg(s).
- /eqsplit : The parser parses leftside and rightside around =
- /lsargs : Comma-separated arguments on the left side are parsed.
- /rsargs : When used with /eqsplit, the right-side arguments are comma-separated and are parsed individually
- /rsnoparse : The command does not evaluate the rightside arg(s).

Any command added without both `/noparse` and `/rsnoparse` is provided with a `/noeval` switch automatically, so if you `@command/add` foo, then foo's arguments are parsed by default, but you can call foo/noeval. Note: when you @hook/override foo, its $-command pattern must be able to match "foo/noeval" as well for the switch to actually be used.

Commands added with `@command/add`, like other standard commands, are always case-insensitive. Until it is hooked, an added command answers "This command has not been implemented."

::: seealso
- [@hook]
- [restrict]
- [evaluation order]
- [@addcommand]
- [LISTCOMMANDS()]
- [UNIMPLEMENTED_COMMAND]
:::

## Token commands

An added command whose name is one character is a token, like `"` or `:`: what is typed straight after it is its argument. Built-in tokens and chat aliases (`+<channel>`) are matched first. A one-character alias of a longer command, such as `l` for `look`, is not a token.

```sharp
> @command/add/noparse/rsnoparse .
> @hook/override/inline .=radio,cmd`dot
> .wild hello
```

`.wild hello` runs `. wild hello`, so the hook's pattern sees `. wild hello`.

::: seealso
- [@command added commands]
- [@hook]
:::

## Added command example

```sharp
> @create Dining Machine
> &eat dining=$eat *:@remit %L=%n takes a bite of %0.
> @command/add/noparse eat
> @hook/override eat=dining machine,eat
> eat meat loaf
Walker takes a bite of meat loaf.
> eat randword(apple tomato pear)
Walker takes a bite of randword(apple tomato pear)
```

```sharp
> &drink dining=$^drink(/noeval)? (.*)$:@remit %L=%n drinks %2.
> @set dining/drink=regexp
> @command/add drink
> @hook/override drink=dining machine,drink
> drink reverse(tea)
Walker drinks aet.
> drink/noeval reverse(tea)
Walker drinks reverse(tea).
```
