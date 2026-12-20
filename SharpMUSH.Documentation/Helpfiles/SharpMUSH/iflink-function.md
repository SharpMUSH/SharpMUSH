<!-- help-article
{
  "corpus": "help",
  "id": "iflink-function",
  "lookup": "iflink()",
  "since": "unreleased",
  "aliases": [],
  "sections": [
    {
      "id": "who-sees",
      "heading": "Who sees it",
      "lookup": "iflink() who sees it"
    },
    {
      "id": "example",
      "heading": "Example",
      "lookup": "iflink() example"
    }
  ]
}
-->
# iflink()

`iflink(<content>[, <otherwise>])`

Shows *<content>* only to a reader whose client follows command links. Everyone else sees *<otherwise>*, or nothing. Use it for a line made only of [CMDLINK()]s, which a client without links shows as words that do nothing.

- [iflink() who sees it]: which clients get the content
- [iflink() example]: a line of actions under a message

On a line of its own in a [BOX()] body, iflink() is a section of the box, as [IFPICTURE()] is: a [RULE()] at its start divides the box, and a reader who does not see it gets the box without it. On its own line with nothing for the reader, iflink() leaves no empty line.

::: seealso
- [CMDLINK()]
- [IFPICTURE()]
- [BOX()]
- [LAYOUT FUNCTIONS]
:::

## Who sees it

Each reader's client is checked when the text is sent to them:

- The web portal and a Pueblo client see *<content>*.
- An MXP client sees *<content>* once it has said it supports `SEND`. Until it answers, it sees *<otherwise>*.
- A plain telnet client sees *<otherwise>*.

A screen reader is treated like its client: in the portal it hears *<content>*.

## Example

```sharp
> think box(Count me in.%r[iflink([rule()]%r[cmdlink(Reply,@mail/reply 1=)] - [cmdlink(Clear,@mail/clear 1)])],,20,{{"border":"ascii"}})
+------------------+
| Count me in.     |
+------------------+
```

Output: what a plain telnet client sees. The portal, Pueblo, and MXP clients that support `SEND` show a divider and the two links under the message.
