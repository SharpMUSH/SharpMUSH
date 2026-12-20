<!-- help-article
{
  "corpus": "help",
  "id": "package-command",
  "lookup": "@package",
  "since": "0.9.0",
  "aliases": [],
  "sections": [
    {
      "id": "package-listing",
      "heading": "Listing installed packages",
      "lookup": "@package list",
      "since": "1.2.0"
    },
    {
      "id": "package-slots",
      "heading": "Slots",
      "lookup": "@package slots",
      "since": "1.2.0"
    },
    {
      "id": "package-slot-order",
      "heading": "Slot order",
      "lookup": "@package slot order",
      "since": "1.2.0"
    },
    {
      "id": "package-export",
      "heading": "Exporting objects as a package",
      "lookup": "@package export"
    }
  ]
}
-->
# @package

`@package/list`<br>
`@package/info <package-id>`<br>
`@package/slots [<package-id>]`<br>
`@package/slot <package-id>/<slot>`<br>
`@package/scan <objects>`<br>
`@package <objects>=<package-id>[,<version>[,<description>[,<title>]]]`

@package shows the installed packages and who made them, and turns live objects into a softcode package manifest (`package.yaml`). It needs the `packages.admin` permission.

- [@package list]: the installed packages, with their authors and licenses
- [@package slots]: the slots packages declare, and the packages that fill them
- [@package export]: scanning objects and exporting them as a manifest

## Listing installed packages

`@package/list`<br>
`@package/info <package-id>`

`@package/list` lists every installed package with its version, its authors and its license, as its manifest names them. In a client that shows links, a package's id opens its `@package/info`. `@package/info <package-id>` shows one package: its version, its authors, license and homepage, where it was installed from, and when.

A package that names no author or license shows `-` in the list and `not named` in its info. The portal's Packages page shows the same credits beside each package.

### Examples

```sharp
> @package/info scene
```

## Slots

`@package/slots [<package-id>]`<br>
`@package/slot <package-id>/<slot>`

A slot is where one package runs other packages' code. A package declares one under `slots:` and fills one under `contributes:`. A softcode slot takes attributes; a plugin's slots and the server's `engine.*` slots take classes.

`@package/slots` lists every slot, its kind and its fillers in the order they run; with `<package-id>`, only that package's. `@package/slot` shows one slot, each filler with the fillers it needs in brackets. See `help @package slot order`.

An attribute slot's list is kept in the attribute it names, as `<objid>/<attribute>` words. Every install, update, rollback and uninstall rewrites it, keeping its order. The package runs it with `chain()`, `map()` or `iter()`.

### Examples

```sharp
> @package/slot board/card
```

Output:

```
=| board/card |=========================================
Kind:    pipeline
Kept in: #12:1765200000/SLOT`CARD
#  Package              Runs
1  pins                 marks/TRANSFORM`CARD
2  stamps (needs pins)  marks/TRANSFORM`CARD`STAMP
```

## Slot order

`@package/slot/order <package-id>/<slot>=<package-id> [<package-id> ...]`

The order is yours. A contribution always runs after the contributions of the packages it needs; within that, a new contribution goes last, and `@package/slot/order` puts the packages you name first, in that order, and the rest after them as they were. A package named before one it needs runs after it, and the command says so. Only a slot that takes attributes has an order to set.

### Examples

```sharp
> @package/slot/order board/card=stamps
```

Output:

```
PACKAGE: board/card runs pins, then stamps.
PACKAGE: stamps runs after pins, which it needs.
```

## Exporting objects as a package

`@package/scan <objects>`<br>
`@package <objects>=<package-id>[,<version>[,<description>[,<title>]]]`

`<objects>` is a space-separated list of dbrefs or names. The manifest is the same format the web authoring panel produces at `/admin/packages/author`.

`@package/scan` is read-only: it lists each object, the manifest ref it would be given, and any dbrefs the objects reference *outside* the selection.

`@package <objects>=<package-id>` exports the selection and pemits the resulting manifest back to you. Dbrefs that point at another selected object are converted to symbolic `{{ref}}` tokens automatically. `<version>` defaults to `1.0.0`, `<description>` defaults to an auto-generated note, and `<title>`, the name the package is listed under, defaults to the first object's name.

This single-step export only succeeds when the selection is **self-contained**: every dbref in the objects' attributes points at another selected object. If any attribute references an object outside the selection, that dbref must be classified as a well-known object or a configure parameter, which is done in the web authoring panel; `@package` will tell you which dbrefs are unresolved and point you there.

`@package` obeys the same visibility rules as `@decompile`: an object must pass your examine permission, and only the attributes you can see (VEILED attributes excluded) are scanned or written into the manifest.

::: seealso
- [chain()]
- [@decompile]
- [@plugin]
- [Messages]
:::
