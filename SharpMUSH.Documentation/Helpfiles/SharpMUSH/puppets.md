<!-- help-article
{
  "corpus": "help",
  "id": "puppets",
  "lookup": "puppets",
  "aliases": [],
  "sections": [
    {
      "id": "puppet-example",
      "heading": "Puppet example",
      "lookup": "puppets puppet example"
    },
    {
      "id": "forwarding-to-others",
      "heading": "Forwarding to others",
      "lookup": "puppets forwarding to others"
    }
  ],
  "redirects": {
    "PUPPETS2": "puppets puppet example"
  }
}
-->
# Puppets

A thing is turned into a puppet by setting the PUPPET flag on it. A puppet object is an extension of its owner and relays everything it sees and hears to its owner, except if it is in the same room as the owner (a puppet with the VERBOSE flag will relay even if it's in the same room). Things relayed by the puppet will be prefixed by the name of the puppet.

Puppets are useful for keeping track of what is going on in two rooms at once, as extensions of a player (such as a pet, for example), or for testing code. To send what a puppet hears to other players as well, see [puppets forwarding to others].

You can control your puppets using the `@force` command. It is important to remember the DBREF numbers of your puppets so you can control them even if they are not in the same room with you. You can also have your puppets follow you by using the 'follow' command.

## Puppet example

An example of a puppet:

```sharp
  > @create Punch
  Created: Object #18.
  > drop Punch
  Dropped.
  > @set punch=puppet
  Punch is now listening.
  Punch - PUPPET set.
  > @force punch=go north
  Punch has left.
  Punch> The Finishing Place
  Punch>
  Punch> Obvious exits:
  Punch> Door <S>
  > @force #18=:waves hello
  Punch> Punch waves hello
  > #18 say Hello.
  Punch> You say, "Hello."
```

## Forwarding to others

To send what an object hears to other players or objects, set it AUDIBLE and list them in its `@forwardlist`. Each one must be controlled by the object, or the object must have the pemit_all power or pass its `@lock/forward`. Forwarded lines start with `From <name>, ` unless the object has an `@prefix`. Keep PUPPET set if the owner should hear it too; `@force` only needs control, not PUPPET. A forward list delivers even when the object is in the same room as the listener.

First #25 lets Punch forward to it:

```sharp
  > @lock/forward me=#18
```

Then Punch's owner types:

```sharp
  > @set #18=audible
  > @forwardlist #18=#25
  > @prefix #18=[name(me)]>
```

When Tom says "Hello." in Punch's room, #25 sees:

```text
Punch> Tom says, "Hello."
```

::: seealso
- [PUPPET]
- [@force]
- [@forwardlist]
- [@prefix]
- [AUDIBLE]
- [database]
:::
