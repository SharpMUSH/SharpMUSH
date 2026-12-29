A **case file** is a private wiki page about one plot, in the Case Files category. Only its members see it: the characters and roles its lead lets in. A newcomer reads the briefing at the top, and the Developments section below keeps what has happened since, the newest first.

- `+casefile` lists the case files you are in.
- `+casefile <case file>` reads one: the page, who is in it, and your level.
- `+casefile/history <case file>` shows who changed it, and when.

Example:

```
> +casefile
```

Output: a table of your case files, with your level, how many members each has, and when it last changed.

## Levels

- `reader` reads the page.
- `contributor` reads it and posts developments.
- `lead` does all of that and lets people in and out.

A member is a character, or everyone holding a role, written `role:<slug>`. A role's holders come and go with the role.

## Opening one

`+casefile/create <title>[=<briefing>]` opens a case file. You are its lead. Opening one needs the wiki's permission to create pages, which staff usually hold. A title has no colon.

Example:

```
> +casefile/create Harbour Fire=Who set the fire at the east docks, and why.
[CASEFILE] Done: Opened Harbour Fire. You are its lead. Let people in with +casefile/add Harbour Fire=<player>.
```

Output: one line, and the page is in the Case Files category with you as its only member.

## Members

- `+casefile/add <case file>=<player>[/<level>]` lets a character in, as a reader unless you name another level. Adding someone already in changes their level.
- `+casefile/add <case file>=role:<slug>[/<level>]` lets in everyone holding a role.
- `+casefile/remove <case file>=<player or role:slug>` takes them out.

Only a lead does these, and a case file always keeps one character as its lead.

Example:

```
> +casefile/add Harbour Fire=Ines/contributor
[CASEFILE] Done: Ines is now a contributor of Harbour Fire.
```

Output: one line saying who is in it now, and at what level.

## Developments

`+casefile/post <case file>=<title>/<what happened>` adds a development at the top of the page's Developments section, dated today and signed with your name. A contributor or lead posts them.

Example:

```
> +casefile/post Harbour Fire=The ledger/Ines found a burned ledger under the pier.
[CASEFILE] Done: Posted The ledger to Harbour Fire.
```

Output: one line, and the page shows the development first under Developments.

What you type is evaluated as you, as `say` is. To keep `[`, `]` or `%` as they are, put a `\` before each.
