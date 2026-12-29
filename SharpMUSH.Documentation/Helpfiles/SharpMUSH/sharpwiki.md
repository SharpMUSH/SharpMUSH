# wikimembers()
<!-- since: 1.1.0 -->

- `wikimembers(<page>)`

Returns the members of a private page, leads first, each as `<member>/<level>`: a character's objid or `role:<slug>`, then `reader`, `contributor` or `lead`. A page without members returns nothing. Only a member, or a `wiki.admin` holder, sees a private page at all; for anyone else it is #-1 NO SUCH WIKI PAGE, as [WIKI()] answers. See [wiki private pages].

## Example

```sharp
> think wikimembers(Harbour Fire)
#21:1795247513255/lead #22:1795247514515/contributor role:city-watch/reader
```

**See Also:**
- [WIKIMEMBER()]
- [wiki private pages]

# wikimember()
<!-- since: 1.1.0 -->

- `wikimember(<page>)`
- `wikimember(<page>, <player>)`

Returns your level in a private page, or *<player>*'s: `reader`, `contributor` or `lead`, and `lead` for a `wiki.admin` holder. A page without members returns nothing, and so does a player who is not in one you can see. A private page you are not in is #-1 NO SUCH WIKI PAGE, as [WIKI()] answers. A role's holders have the role's level. Asking about another player needs `wiki.admin`.

## Example

```sharp
> think wikimember(Harbour Fire)
lead
> think wikimember(Harbour Fire, *Rui)
reader
```

**See Also:**
- [WIKIMEMBERS()]
- [WIKIACCESS()]
- [wiki private pages]

# wikicategory()
<!-- since: 0.9.0 -->

- `wikicategory(<category>)`

Returns a space-separated list of the references of the published pages in a
category, its subcategories (pages in the `category` namespace) included. The
name is matched the way the portal matches it, so `Places of Note`,
`places of note` and `places_of_note` name one category, and a leading
`category:` is accepted. Categories belong to the page, not to a translation,
so the list is the same whatever your `LOCALE` is. A listed private page is in
it for everyone its namespace and categories admit; see [wiki listed pages].

The other direction, the categories one page is in, is `wiki(<page>, categories)`.
Set them with `@wiki/category <page>=<name>, <name>`.

## Example

```sharp
> think wikicategory(Help)
help:markdown_guide
> think wiki(help:markdown_guide, categories)
help
```

::: seealso
- [WIKI()]
- [WIKILIST()]
- [wiki]
- [wiki categories]
:::

# wikilist()
<!-- since: 0.9.0 -->

- `wikilist()`
- `wikilist(<namespace>)`

Returns a space-separated list of wiki page references, optionally restricted
to one namespace. Main-namespace pages appear as their slug; other pages as
`namespace:slug`; both forms are valid inputs to [WIKI()] and `@wiki`.

A page reference is its canonical slug, which does not change between locales,
so this list is the same whatever your `LOCALE` is. Pass a reference from it to
[WIKI()] with a locale to read that page's translation. Listed private pages
are in it too, though only their members read them.

## Example

```sharp
> think wikilist(help)
help:markdown_guide
```

::: seealso
- [WIKI()]
- [WIKISEARCH()]
- [wiki]
- [WIKICATEGORY()]
- [WIKIRECENT()]
:::

# wikisearch()
<!-- since: 0.9.0 -->

- `wikisearch(<text>)`

Returns a space-separated list of page references whose title or content
contains *<text>* (case-insensitive), in any locale the page has been
translated into. `*` and `?` in *<text>* are wildcards, matched anywhere in the
title or content: `wikisearch(home*)` finds what `wikisearch(home)` does. Each page appears once however many of its locales matched.
Unpublished pages and unpublished translations are never returned. A listed
private page matches by its title only, unless you are one of its members.
Limited to the first 100 matches.

## Example

```sharp
> think wikisearch(combat)
combat_primer house_rules
```

::: seealso
- [WIKI()]
- [WIKILIST()]
- [wiki]
:::

# wikirecent()
<!-- since: 0.9.0 -->

- `wikirecent()`
- `wikirecent(<count>)`

Returns a space-separated list of the most recently edited page references,
newest first. *<count>* defaults to 10 and must be 1-50; any other value is
an error.

::: seealso
- [WIKI()]
- [WIKILIST()]
- [wiki]
:::

# wikifact()
<!-- since: 0.9.0 -->

- `wikifact(<page>)`
- `wikifact(<page>, <property>[, <delimiter>])`

With only a page, returns the properties the page has facts for. With a
property, returns that property's values. A value that names a page is
returned as that page's reference. A fact that names a page you may not
read is left out. The list is separated by spaces, or by `<delimiter>` if
you give one.

Set facts with `@wiki/fact <page>/<property>=<value>`.

## Example

```sharp
> think wikifact(fireball)
pf2e:level pf2e:tradition
> think wikifact(fireball, pf2e:tradition, |)
arcane|primal
```

::: seealso
- [WIKI()]
- [wiki facts]
- [WIKIQUERY()]
:::

# wikiquery()
<!-- since: 0.9.0 -->

- `wikiquery(<condition>[, <condition>...])`

Returns a space-separated list of the references of the published pages
whose facts meet every condition. You can give up to four fact conditions,
written as `@wiki/query` takes them (see [wiki fact conditions]), plus:

- `category=<name>`: the page is in that category.
- `namespace=<name>`: the page is in that namespace.
- `sort=<property>`: order the pages by any property but a page.
- `order=desc`: highest first.

`show=` is refused: read a page's values with `wikifact()`. A page you may
not read is left out, and at most 1000 pages are returned. A condition the
wiki cannot answer returns `#-1 INVALID WIKI QUERY`. Until the fact index
is built, the result is `#-1 WIKI INDEX BUILDING`.

## Example

```sharp
> think wikiquery(pf2e:tradition=arcane, pf2e:level=1..3)
main:shield main:fireball
> think wikiquery(category=Spells, pf2e:class=Wizard)
main:shield
> think wikiquery(pf2e:tradition=arcane, sort=pf2e:level, order=desc)
main:fireball main:magic_missile main:shield
```

::: seealso
- [WIKIFACT()]
- [wiki fact queries]
- [wiki facts]
:::

# wikiaccess()
<!-- since: 0.9.0 -->

- `wikiaccess(<page>, <action>)`
- `wikiaccess(<page>, <action>, <player>)`

Returns 1 when you, or *<player>*, may take *<action>* on a wiki page, and 0
when not. *<action>* is `read`, `edit` or `delete`. The answer weighs the
global permission for the action and everything the page's namespace,
categories and the page itself require; see [wiki permissions]. `@wiki/access`
says why.

Asking about another player needs `wiki.admin`. With `#-1` for *<player>* it
answers for a visitor to the web wiki who isn't signed in, and anyone may ask.

A page you may not read, or a
draft, returns #-1 NO SUCH WIKI PAGE, as [WIKI()] does. A listed private page
you are not a member of, but may otherwise read, returns 0 for `read`: you see its title, never its
text. See [wiki listed pages].

## Example

```sharp
> think wikiaccess(combat_primer, edit)
1
> think wikiaccess(combat_primer, edit, *Alice)
0
> think wikiaccess(combat_primer, read, #-1)
1
```

**See Also:**
- [WIKI()]
- [wiki permissions]
