<!-- help-article
{
  "corpus": "help",
  "id": "hearformat-command",
  "lookup": "@hearformat",
  "aliases": [],
  "sections": [
    {
      "id": "arguments",
      "heading": "Arguments",
      "lookup": "@hearformat arguments"
    },
    {
      "id": "for-every-player",
      "heading": "For every player",
      "lookup": "@hearformat for every player"
    }
  ],
  "redirects": {}
}
-->
# @hearformat

`@hearformat <object>[=<message>]`

Changes how a line somebody says, poses or emits looks to `<object>`. The attribute is evaluated for each such line the object hears while it is connected, and the object sees the result instead of the line. Everybody else sees the line as it was sent.

```sharp
> @hearformat me=%[[timefmt($H:$M)]%] %<default>
```
Output: when Walker says Hello., you see `[20:15] Walker says, "Hello."`

If the result is empty, the object sees nothing. If the code fails, gives an error (`#-1 ...`) or runs too long, the object sees the line as it was sent. `@hearformat <object>` with no `=` removes the attribute.

It covers `say`, `pose`, `semipose`, `@emit` and its relatives, whispers, and your own lines as the game shows them to you. Channel messages use [@chatformat] and pages use [@pageformat]. `@pemit` is never changed. Objects that listen, and the owner of a puppet, hear the line as it was sent.

::: seealso
- [say]
- [pose]
- [@chatformat]
- [@pageformat]
- [@speechmod]
- [renderplayers()]
:::

## Arguments

- **%0** or `%<type>`: `"` for say, `:` for pose, `;` for semipose and `|` for an emit. A whisper has type `"`.
- **%1** or `%<default>`: the line as it was sent, such as `Walker says, "Hello."`. Your own says read `You say, "Hello."`.
- **%2** or `%<speaker>`: the objid of whoever sent the line. It is empty when the line does not say who sent it, such as an `@nsemit`.

`%#` is also the speaker, or you when `%<speaker>` is empty. `%!` is the object that hears the line.

**Example**

To show lines with your name in the `highlight` colour of your theme:

```sharp
> @hearformat me=if(strmatch(%<default>,*[name(%!)]*),tone(highlight,%<default>),%<default>)
```
Output: when Bob poses waves to Walker., Walker sees the whole line in the highlight colour.

## For every player

Set on the Ancestor Player, `@hearformat` applies to every player who has none of their own. A player's own `@hearformat` replaces it.

```sharp
> @hearformat #4=u(#123/FUN`HEAR,%<default>,%<speaker>)
```
Output: every player sees what `` FUN`HEAR `` on #123 returns for the line.
