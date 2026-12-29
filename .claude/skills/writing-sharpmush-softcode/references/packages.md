# Packages

Softcode that installs on other people's games: a folder with a `package.yaml`. Field by field: `examples/packages/README.md` in the SharpMUSH repository, or [Package Format](https://sharpmush.com/reference/package-format/).

**Contents:** Writing values · Refs · Commands · Slots: letting packages add to yours · Filling a slot · Roles, permissions and staff level · Before you publish

## Writing values

Write every softcode value as a block scalar, `|-`. YAML reads escapes in double quotes, and in a bare value it takes a leading `&` as an anchor and ` #` as a comment, so code is cut short without a word.

```yaml
format: "1.28"
package: requests
title: "Requests"
version: 1.0.0
objects:
  - ref: requests
    type: thing
    name: Requests
    attributes:
      FUN`TITLE: |-
        [name(%0)]'s requests
```

- `format:` is the lowest format that has everything the manifest uses. An older server ignores blocks it doesn't know, with a warning.
- `{{` starts a ref. Write a short constant option as `lit({"title":"left"})`. Keep any longer JSON in an attribute of its own and fill it with `json_fill()` ([platform.md](platform.md)).
- A manifest's `#` comments don't reach the game. Put them in the code (`@@ <text>;` or `@@(<text>)`).

## Refs

A manifest holds no dbrefs. `{{name}}` is an object of this package, `{{pkg/name}}` one of a package in `depends:`, `{{$master_room}}` a well-known object, `{{?key}}` an answer the installing admin gives under `configure:`.

- In code a ref installs as `` [v(PM`REFS`NAME)] ``, read from the object **running** the code. `u()` runs code as the object holding it, so your refs work there. `@include` runs it as the including object, which holds none of them, and `%!` is that object too: have the caller pass yours as an argument.
- To put attributes on an object the package doesn't create, such as the HTTP handler or a host package's object, give the entry `target:` in place of `type:` and `name:`.

## Commands

List each command the package adds under `commands:` (format 1.24). The installer adds it and hooks it to the attribute, again at every start, and takes it away on uninstall. Don't write `@command/add` and `@hook` in a `STARTUP`.

```yaml
commands:
  - name: "+request"
    object: requests
    attribute: CMD`REQUEST
```

The attribute still holds a `$`-command that matches what is typed. Command names start with `+`. An install is refused when the name belongs to a built-in or to another package.

## Slots: letting packages add to yours

A slot (format 1.28) is a named place in your package where other packages' code runs. Use one wherever you would otherwise name another package in your code, or tell people to edit an attribute of yours.

```yaml
version: 1.2.0
slots:
  - name: card
    kind: pipeline
    since: 1.2.0
    object: requests
    attribute: SLOT`CARD
    description: "A request's card. %0 the body so far, %1 the request; returns the body."
```

| Kind | What happens to several contributions | Run it with |
|---|---|---|
| `pipeline` | Each gets the result of the one before | `chain()` |
| `list` | All shown, in order | `iter()` with `u()` |
| `listener` | All run, none sees another's result | `iter()` with `u()` |
| `exclusive` | One owner | `` if(v(SLOT`<NAME>),u(v(SLOT`<NAME>),…)) `` |
| `feed` | One sender | the same |

The package manager writes the ordered `<objid>/<attribute>` list into the slot's attribute; your code never sets it. These two helpers run it, and also run a ``TRANSFORM`<point>`<name>`` that staff set by hand:

```sharp
&FUN`TRANSFORMS obj=setunion(v(SLOT`%0),iter(lattr(%!/TRANSFORM`%0`*),%!/%i0),,keep)
&FUN`FILTER obj=chain(u(%!/FUN`TRANSFORMS,%0),%1,%2,%3)
&FUN`CARD obj=box(u(%!/FUN`FILTER,CARD,u(%!/FUN`CARD`BODY,%0),%0),Request %0)
```

- An empty slot returns the value unchanged, so the host needs no test for it.
- `description` is the contract: say what `%0`, `%1` and so on are, and what to return.
- A `list` slot is also a registry: each contribution is one named entry, found by the last part of its attribute name.

## Filling a slot

```yaml
format: "1.28"
package: requests-stamp
version: 1.0.0
depends:
  - package: requests
    version: ">=1.2"
contributes:
  - slot: requests/card
    object: stamp
    attribute: TRANSFORM`CARD`STAMP
objects:
  - ref: stamp
    target: "{{requests/requests}}"
    attributes:
      TRANSFORM`CARD`STAMP: |-
        %0%r[tone(muted,Sealed by the watch.)]
```

- A package fills a slot once. Several entries go in leaves under the one attribute, and the host reads the leaves.
- Order is the admin's (`@package/slot/order`), except that a contribution runs after those of packages it depends on.
- **Don't call another package's `` FUN` ``, `` INC` `` or `` TRIG` `` attributes.** They change without notice. Use its slot, or an attribute it documents for the purpose (an `` API` `` tree). If it has neither, ask for a slot.
- `@package/slots` lists every slot on a game and who fills it; `@package/slot <package>/<slot>` shows the order and the contract. `help @package slots`.

## Roles, permissions and staff level

Declare what the code checks under `categories:`, `permissions:` and `roles:` (format 1.2), never from an `AINSTALL`. `grants:` (format 1.15) gives your own permissions to roles the game has. `help roles packages`.

An object that needs staff reach names its level, not a flag: `privilege: admin` on the object in `package.yaml` (format 1.25), or `staff` or `builder` when it needs less. `admin` is the level below God, for an object that must control every player; most system objects use it. The game turns the level into its own staff role (wizard, royalty or builder; immortal, wizard or architect under RhostMUSH's levels) and moves the object when staff switch sets, so the same manifest works on both. `flags: [WIZARD]` pins the object to the wizard role, which under RhostMUSH's levels cannot control an immortal. Don't write WIZARD or ROYALTY beside `privilege:` (the manifest is refused), and an attach entry can't take it. Declare `format: "1.25"` or later and `requires_server: ">=1.1.2"`: a lower format, or v1.1.1 and older, ignores the key and the object gets no staff role.

## Before you publish

1. Bump `version:` for every change to the package.
2. Set `requires_server:` to the first release that has every function and format you use.
3. Settings staff may change go in `` DATA`CONFIG `` leaves, never edits to code: see [data.md](data.md).
4. In [SharpMUSH.Packages](https://github.com/SharpMUSH/SharpMUSH.Packages), add a behaviour test under `tests/<package>/`: commands typed by test characters, and what each must see.
