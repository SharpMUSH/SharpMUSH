<!-- help-article
{
  "corpus": "help",
  "id": "tabletop-command",
  "lookup": "@tabletop",
  "since": "unreleased",
  "aliases": ["tabletop"],
  "listedIn": ["@-wizard"],
  "sections": [
    {"id": "tabletop-reading", "heading": "Reading tabletops", "lookup": "@tabletop reading", "aliases": ["@tabletop/list", "@tabletop/show", "@tabletop/get"]},
    {"id": "tabletop-creating", "heading": "Tabletops and their people", "lookup": "@tabletop creating", "aliases": ["@tabletop/create", "@tabletop/member", "@tabletop/unmember", "@tabletop/delete"]},
    {"id": "tabletop-stages", "heading": "Stages", "lookup": "@tabletop stages", "aliases": ["@tabletop/addstage", "@tabletop/copystage", "@tabletop/door", "@tabletop/ping"]},
    {"id": "tabletop-members", "heading": "Who may open a stage", "lookup": "@tabletop members", "aliases": []},
    {"id": "tabletop-tokens", "heading": "Tokens", "lookup": "@tabletop tokens", "aliases": ["@tabletop/addtoken", "@tabletop/move", "@tabletop/place", "@tabletop/open", "@tabletop/close", "@tabletop/target", "@tabletop/bar", "@tabletop/condition"]},
    {"id": "tabletop-turns", "heading": "Turns", "lookup": "@tabletop turns", "aliases": ["@tabletop/turns", "@tabletop/turn"]},
    {"id": "tabletop-settings", "heading": "Settings", "lookup": "@tabletop settings", "aliases": ["@tabletop/set"]},
    {"id": "tabletop-undo", "heading": "Taking something back", "lookup": "@tabletop undo", "aliases": ["@tabletop/undo"]}
  ]
}
-->
# @tabletop

`@tabletop[/<switch>][/quiet] <address>[=<who>,<value>]`

A tabletop is a group that plays with tokens on painted maps (see [@world]). `@tabletop` reads and changes one directly. Only wizards may use it, and it doesn't check whether `<who>` may do what it does: the tabletop package's `+tabletop` decides that, then runs it. Players use `+tabletop`.

An address is written in numbers. `5` is a tabletop, `5/2` is a stage of it (a map set up for play), and `5/2/7` is a token on that stage. `<who>` is the player whose doing it is: rules hear of them (see [tabletop rules]).

- [@tabletop reading]: `/list`, `/show` and `/get`
- [@tabletop creating]: `/create`, `/member`, `/unmember` and `/delete`
- [@tabletop stages]: `/addstage`, `/copystage`, `/door` and `/ping`
- [@tabletop members]: who may open a stage
- [@tabletop tokens]: put them down, move them, and the rest
- [@tabletop turns]: `/turns` and `/turn`
- [@tabletop settings]: `/set`
- [@tabletop undo]: `/undo`

Messages go to `%#`. `/quiet` leaves out all but the errors. What a command makes is its output, `%>`: the address of a new stage, say. After an error it begins with `#-1`.

See Also: [tabletop functions], [tabletop rules]

## Reading tabletops

- `@tabletop/list [<person>]`
- `@tabletop <address>`
- `@tabletop/show <address>=<person>[,<whose view>]`
- `@tabletop/get <address>[/<key>]`

`/list` shows every tabletop, or those `<person>` belongs to. An address alone shows all there is of a tabletop, a stage or a token. `/show` shows it to `<person>`, with only what they may see: a hidden token is left out, and so is what their tokens don't see. With `<whose view>`, `<person>` is shown what that person sees.

`/get` shows one value, or all of them. The keys are those of [tabletop()].

```sharp
> @tabletop/get 5/2/7/place
```

Output: `3,1`

## Tabletops and their people

- `@tabletop/create <storyteller>,<name>`
- `@tabletop/member <tabletop>/<part>=<person>`
- `@tabletop/unmember <tabletop>=<person>`
- `@tabletop/delete <address>`

`/create` makes a tabletop. Its number is the output.

`<part>` is `storyteller`, `player` or `watcher`. A tabletop can have several storytellers. The last one can't leave: `/delete` ends the tabletop instead.

`/delete` takes away what the address names: a tabletop with everything on it, a stage, or a token.

```sharp
> @tabletop/create Mira,Thursday
> @tabletop/member 5/player=Anna
```

Output:
```
[TABLETOP] Done: Thursday is tabletop 5.
[TABLETOP] Done: Anna is a player at Thursday.
```

## Stages

- `@tabletop/addstage <tabletop>=<storyteller>,<map>,<level>[/<reality>],<name>`
- `@tabletop/copystage[/all] <stage>=<storyteller>,[<tabletop>],[<name>]`
- `@tabletop/door <stage>=<who>,<x>,<y>,<side>,<state>`
- `@tabletop/ping <stage>=<who>,<x>,<y>`

`/addstage` sets up one level of a map. Several stages can use the same map, and each has its own tokens, doors and turns.

`/copystage` copies a stage, to another tabletop when one is given, with its doors, its settings and the storyteller's tokens. `/all` copies the players' tokens too. Nobody takes turns on the copy.

`/door` puts a door on a side of a square. `<state>` is `closed`, `open`, `locked` or `secret`, which players see as a wall. `none` leaves what the map has there: a door of the map is closed, a side with a lock is locked, and a secret door is secret (see [@world wall]).

`/ping` shows everyone on the stage a square for a moment.

```sharp
> @tabletop/addstage 5=Mira,#50,0,The Old Crypt
> @tabletop/door 5/1=Mira,1,1,e,closed
```

Output:
```
[The Old Crypt] This is stage 5/1. Players don't see it yet.
[The Old Crypt] The door is closed.
```

## Who may open a stage

- `@tabletop/member <stage>=<person>`
- `@tabletop/unmember <stage>=<person>`

A person of the tabletop may open a stage when they are a member of it, when they have a token on it that isn't hidden, or when the stage's `open` is 1. A storyteller may open every stage.

`@tabletop` moves nobody to a stage. Which one each person is on is softcode's to say, in the package slot `tabletop/people` ([@package slots]): `+tabletop` keeps it on the person, in the attribute tree `TABLETOPS`. Code that changes it runs `@tabletop/refresh` for the person, whose map page then shows their stage, and for the tabletop, so that others see who is where. That also asks the rules again ([tabletop sheet]).

```sharp
> @tabletop/member 5/1=Anna
```

Output: `[The Old Crypt] Anna may open this stage.`

## Tokens

- `@tabletop/addtoken[/hidden] <stage>=<who>,[<character>],<x>,<y>,<name>`
- `@tabletop/move <token>=<who>,<x>,<y>` or `<token>=<who>,<directions>`
- `@tabletop/place <token>=<who>,<x>,<y>[,<stage>]`
- `@tabletop/open <token>=<who>,<x>,<y>,<side>`, and `/close`
- `@tabletop/target <token>=<who>,<tokens>`
- `@tabletop/bar <token>/<bar>=<who>,<number>`
- `@tabletop/condition <token>/<condition>=<who>,<1 or 0>`

`/move` walks: walls, shut doors, other tokens and rules can stop it, and on its turn the token's speed. `/place` puts the token on a square whatever is between, also on another stage of the tabletop.

`/open` and `/close` work a door beside the token. `/target` takes numbers with spaces between, and none takes the targets away. A bar is `7/12`, `7`, `+3` or `-3`; no number takes it away. Any name will do, and [tabletop offers] has those a game offers.

```sharp
> @tabletop/addtoken 5/1=Mira,,3,1,Ghoul
> @tabletop/move 5/1/3=Mira,w w
> @tabletop/bar 5/1/3/HP=Mira,7/12
```

Output:
```
[The Old Crypt] Ghoul is at 3,1, token 5/1/3.
[The Old Crypt] Ghoul moves to 1,1.
[The Old Crypt] Ghoul has HP 7/12.
```

## Turns

- `@tabletop/turns <stage>=<who>,<start, next or stop>`
- `@tabletop/turn <token>=<who>`

`start` asks the rules for each token's place in the order, and the highest acts first. Everyone on the stage is told whose turn it is. `next` ends that turn, and `stop` ends turns altogether: each token then moves freely. `/turn` gives the turn to one token, out of order.

```sharp
> @tabletop/turns 5/1=Mira,start
```

Output:
```
[The Old Crypt] Round 1. It is Anna's turn.
```

## Settings

`@tabletop/set <address>/<setting>=<value>`

- A tabletop has `name`, `open` (1 lets anyone look at it), `rules`, the object with its house rules, and `system`, the package whose rules it uses.
- A stage has `name`, `storyteller`, `open` (1 lets everyone at the tabletop open it), `sight` (0 shows players everything), `range` (how many squares far a token sees) and `scene`, the number of the scene played on it.
- A token has `name`, `character`, `tone`, `picture`, `cutout` (1 lets the picture stand out of the ring), `scale` (the picture's size, 50 to 200 percent), `hidden`, `size`, `speed`, `sight` and `order`, its place in the turn order. An empty value leaves it to the rules.

```sharp
> @tabletop/set 5/1/sight=0
```

Output: `[The Old Crypt] This stage: sight is 0.`

## Taking something back

`@tabletop/undo <stage>=<who>`

Takes back the last thing `<who>` did on the stage as its storyteller, to its tokens, its doors or its turns. Run again, it takes back the one before. What others did since stays, and when they changed the same thing the undo is refused. A restart of the game forgets what there was to take back.

```sharp
> @tabletop/undo 5/1=Mira
```

Output: `[The Old Crypt] Ghoul is at 3,1 again.`
