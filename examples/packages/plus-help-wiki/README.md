# plus-help-wiki

`+help` shows wiki pages. Each topic is a page in the wiki category "+help files", which staff edit in the
portal or with `@wiki/edit`. Players read it there or with `+help`.

This package brings the category and the pages of `+help`'s own topics. The topics of each other system
are a package of their own, which you install when you want that system's topics on the wiki. It is named
after the system: `jobs-help-wiki` for Jobs, `bboards-help-wiki` for Bulletin boards. Every system that comes
with SharpMUSH and has topics in `+help` has one.

A topic with no page is shown from the game, as it is without this package.

## Pages

A system's topic is the page `Help:<system>.<topic>`, with `_` for a space, and a subtopic is a subpage:
`+help jobs/format` is `Help:jobs.jobs/format`. A topic the game's staff wrote is `Help:<topic>`, so
`+help house rules/pets` is `Help:house_rules/pets`. Each page is in the category
`plus_help`, and a system's pages are also in a category of their own, such as `plus_help_jobs`.

Only pages in `plus_help` are `+help` topics. Adding a page to it needs `wiki.admin`, which the package sets
once when it is installed. `@wiki/require category plus_help=edit <permission>` changes it.

## Who may read a topic

A topic has the same lock on the wiki as in `+help`: the staff topics of Jobs are pages that only those who
work jobs can read. Anyone else, and a web visitor who isn't signed in, finds the page in no list or search,
and `+help` tells them there is no such topic.

`+help/restrict <topic>=<lock>` locks a topic the staff wrote, and its subtopics. `@wiki/require <page>=read <lock>`,
or the page's permissions in the portal, lock any page. The lock is a key as `@lock` takes it, such as
`role^storyteller|flag^wizard`. Someone with `wiki.admin` reads every page.

## Staff commands

| Command | What |
|---|---|
| `+help/write <topic>=<text>` | Make the topic's page, or replace its text |
| `+help/add <topic>=<text>` | The same as `/write` |
| `+help/rename <topic>=<new name>` | Rename a topic that has no page. A page keeps its name |
| `+help/delete <topic>` | Delete the page |
| `+help/restrict <topic>=<lock>` | Show it, and its subtopics, only to those who pass the lock |
| `+help/unrestrict <topic>` | Take its own lock off. The lock of a topic above it still applies |

They need `wiki.admin`. A new subtopic starts with the locks of the topics above it. A page made on the wiki
itself starts with none. A subtopic whose lock was changed on the wiki keeps it when the topic above it is
restricted or unrestricted. The text of a page is shown as written: softcode in it does not run.

## Settings

`plus-help-wiki-config` adds these to `+config`:

| Setting | Default | What |
|---|---|---|
| `help/wiki` | yes | Whether `+help` shows wiki pages. With no, it shows only built-in topics |
| `help/builtin` | none | Systems whose built-in topics it shows even when they have pages, such as `jobs`. `game` is the game's own topics |

Neither changes the wiki. The pages stay where they are.

## Updates

A new version of a system's wiki package adds its changes to your edited pages. Where both changed the same
lines, you choose which to keep. Uninstalling a package takes its pages away and leaves the ones you edited.

## Making one for your own package

A `-help-wiki` package holds only pages. It depends on `plus-help-wiki` and names it as its
`wiki_collection`, so that the pages are listed with the other +help files:

```yaml
format: "1.36"
package: weather-help-wiki
title: "Weather: +help topics on the wiki"
version: 1.0.0

depends:
  - package: weather-help
    version: ">=1.0"
  - package: plus-help-wiki
    version: ">=1.2"

wiki_collection: plus-help-wiki
locale: en

wiki:
  - page: "category:plus_help_weather"
    title: "Weather"
    categories: [plus_help]
    file: wiki/plus_help_weather.md
  - page: "help:weather.weather"
    title: "Weather"
    categories: [plus_help, plus_help_weather]
    file: wiki/weather.md
  - page: "help:weather.weather/staff"
    title: "Weather/Staff"
    categories: [plus_help, plus_help_weather]
    requires:
      view: ["role^storyteller|flag^wizard"]
    file: wiki/weather/staff.md
```

Every page needs `plus_help`. The word before the dot is the name of the `+help` source, the last part of
the package's ``SRC`<NAME>`` attribute.
