<!-- help-article
{
  "corpus": "help",
  "id": "roles",
  "lookup": "roles",
  "since": "0.9.0",
  "aliases": ["role"],
  "sections": [
    {
      "id": "roles-resolution",
      "heading": "How roles combine",
      "lookup": "roles combine"
    },
    {
      "id": "roles-umbrellas",
      "heading": "Umbrella permissions and taking one away",
      "lookup": "roles umbrellas"
    },
    {
      "id": "roles-defaults",
      "heading": "Roles a new game starts with",
      "lookup": "roles defaults"
    },
    {
      "id": "roles-approved",
      "heading": "The approved, helper and moderator roles",
      "lookup": "roles approved"
    },
    {
      "id": "roles-rhost",
      "heading": "RhostMUSH's staff levels",
      "lookup": "roles rhost"
    },
    {
      "id": "roles-totems",
      "heading": "RhostMUSH's totems",
      "lookup": "roles totems"
    },
    {
      "id": "roles-flags",
      "heading": "Roles, flags and powers",
      "lookup": "roles flags"
    },
    {
      "id": "roles-guards",
      "heading": "Guarded roles",
      "lookup": "roles guards"
    },
    {
      "id": "roles-wizard-split",
      "heading": "What a wizard's work is split into",
      "lookup": "roles wizard"
    },
    {
      "id": "roles-staff",
      "heading": "Staff permissions",
      "lookup": "roles staff"
    },
    {
      "id": "roles-seeing",
      "heading": "Who sees which roles someone holds",
      "lookup": "roles seeing",
      "since": "1.4.0"
    },
    {
      "id": "roles-hidden",
      "heading": "Hidden roles",
      "lookup": "roles hidden"
    },
    {
      "id": "roles-everyday",
      "heading": "Everyday permissions",
      "lookup": "roles everyday"
    },
    {
      "id": "roles-wizard-only",
      "heading": "What still needs game.wizard",
      "lookup": "roles wizard only"
    },
    {
      "id": "roles-packages",
      "heading": "Roles and permissions from packages",
      "lookup": "roles packages"
    }
  ],
  "redirects": {
    "roles2": "roles combine",
    "roles3": "roles defaults"
  }
}
-->
# Roles

A role is a named set of permissions. Roles decide what an object may do: in the game (being a wizard, the PennMUSH powers, controlling other objects) and in the web portal (wiki, media, packages, configuration, and so on). They work like the roles on a Discord server.

Both objects and accounts hold roles. An object holds the roles assigned to it; a character linked to an account also holds the account's. Nothing is inherited from an object's owner.

Each role sets every permission to one of three states: Allow, Deny, or neither (it leaves the permission to other roles). Each role also has a priority, which places it in the role hierarchy. See [@role] for the commands, and [@permission] for the list of permissions. A game can add permissions of its own, such as `bbs.moderate`, with `@permission/define` (see [@permission define]), and a package can bring its own (see [roles packages]).

## How roles combine

For each permission, the first of these that applies decides:

1. Player #1 holds every permission.
2. If any role held allows `administrator`, every permission is held, and overrides do not apply.
3. If the object has an override for the permission (`@permission/allow`, `@power`), the override decides.
4. If its account has an override for it (`@permission/allow/account`), that override decides.
5. If any role held allows it, it is held. A Deny on one role never cancels an Allow on another, whatever their priorities.
6. If a role held denies it, it is not held, even when the `everyone` role allows it.
7. Otherwise, the `everyone` role decides. The everyday permissions in [roles everyday] are allowed by default for holders of `everyone` when no role, including `everyone`, denies them. Other permissions nobody allows are denied.

Priority does not decide any of this, and it does not decide control. It only orders roles for management: you can manage only roles, objects and accounts below your own highest role.

## Umbrella permissions and taking one away

Some permissions are umbrellas over narrower ones: `wiki.admin` covers `wiki.read`, `wiki.drafts`, `wiki.create`, `wiki.edit` and `wiki.delete`; `media.admin` covers `media.upload`; `players.moderate` covers `players.view`; `game.wizard` covers six of the staff permissions in [roles staff]; `game.chown.any` covers `game.chown.self`; and `jobs.manage`, `queue.inspect` and `queue.control` cover their `.own` versions. A role or override that sets the umbrella but leaves the narrower permission alone applies the umbrella's setting to it. A setting on the narrower permission itself always wins within the same role. For custom permissions, a role can set a pattern such as `group.*`, which covers each one whose name starts that way: see [@role patterns].

To take a permission away from one object, use an override (`@permission/deny`). For a permission that requires an Allow, take it away from a group by leaving it off the roles they hold rather than adding a Deny role on top, because any other role's Allow wins. Everyday permissions are different: leaving one unset keeps its default Allow. Restrict one with a role Deny while removing any other role's explicit Allow, or use an object or account override.

## Roles a new game starts with

| Priority | Role | Allows |
|---|---|---|
| 40 | god | `administrator`, `protect.role` |
| 30 | wizard | every portal permission except `server.admin` and `administrator`, plus `game.wizard`, `chat.admin`, `feed.admin`, `notify.push`, `softcode.sidefx`, `oob.engine`, `ids.admin`, `server.operate`, `control.all`, `protect.role`, `control.role.wizard`, `control.role.royalty`, `control.role.councilor`, `control.role.architect` |
| 25 | moderator | `players.moderate`, `wiki.admin`, `media.admin`, `queue.inspect`, `queue.control`, `roles.admin` |
| 20 | royalty | `players.view`, `wiki.admin`, `media.admin`, `queue.inspect`, `game.royalty`, `protect.role`, `control.role.royalty` |
| 15 | builder | `diagnostics.profile`, `game.builder` |
| 12 | helper | `players.view`, `queue.inspect` |
| 11 | approved | `wiki.create`, `wiki.edit`, `game.send_image`; [isapproved()] reads it |
| 10 | player | `media.upload`, `softcode.use`, `snapshots.capture`, `snapshots.restore`, `jobs.manage.own`, `queue.inspect.own`, `queue.control.own` |
| 0 | guest | `game.guest` |
| 0 | everyone | `wiki.read` |

## The approved, helper and moderator roles

`approved` marks a character that has met the game's own bar for full participation. Nothing in the engine assigns it; a game assigns it when its own bar is met (a finished chargen, a staff review), with `@role/assign <player>=approved`. Writing and editing the wiki comes with it: by default a player who is not approved reads the wiki but cannot change any page, their own character's biography and gallery included, unless another role or an override (see [@permission]) allows it. Staff get the same through `wiki.admin` (royalty, moderator) or every permission (wizard).

`helper` and `moderator` are ordinary roles: assign them with `@role/assign`, and edit or delete them as you like. They are created only in a new game.

Setup can give a game RhostMUSH's staff levels in their place: see [roles rhost].

Permissions that act on objects still check ownership and locks. For example, `snapshots.restore` lets a player restore only objects they control.

## RhostMUSH's staff levels

Setup can give a game RhostMUSH's staff levels in place of `helper` and `moderator`, and a RhostMUSH import does. Each level is an ordinary role, ranked just above the built-in role whose permissions it copies:

| Priority | Role | Allows |
|---|---|---|
| 35 | immortal | what wizard allows, plus `server.admin`, `control.role.immortal` |
| 22 | councilor | what royalty allows, plus `control.all`, `control.role.councilor`, `control.role.architect` |
| 16 | architect | what builder allows, plus `control.all`, `protect.role`, `control.role.architect` |
| 13 | guildmaster | what player allows, plus `players.view`, `queue.inspect` |

RhostMUSH's royalty is the `wizard` role. What a package gives wizards it also gives immortals; what it gives royalty, councilors; and what it gives builders, architects. As in RhostMUSH, each level controls what is held below it: an architect controls players and their things, a councilor architects too. Immortal, councilor and architect are guarded (see [roles guards]), which keeps each below the levels above it, and a wizard controls a councilor or an architect but not an immortal. The setup step removes the roles of the set not chosen, except any role someone holds.

## RhostMUSH's totems

RhostMUSH's totems are roles. A RhostMUSH import makes each totem a role named `totem-` and the totem's name (SHINY is `totem-shiny`), in the Totems category, at priority 1, that allows nothing, and gives it to the objects that held the totem. Imported softcode reads `hastotem()` as `hasrole()`, `andtotem()` and `ortotem()` as `and()` and `or()` of `hasrole()`, `ltotems()` from `roles(<object>,Totems)`, and `@totem` as `@role/assign` and `@role/unassign`, which only someone who may assign the role can run. hasrole() and roles() answer only about someone whose roles the asker may see (see [roles seeing]), so an imported object that asks about other players must belong to staff.

## Roles, flags and powers

The privilege flags and the PennMUSH powers are roles and permissions:

- The WIZARD flag is the `wizard` role, and ROYALTY the `royalty` role. `@set` assigns and removes them; `hasflag()`, `flags()` and `FLAG^` locks answer from them.
- Each power is a `game.` permission: See_All is `game.see_all`. `@power` sets an Allow override on the object, and `haspower()`, `powers()` and `POWER^` locks answer from what the object holds, so a role that allows `game.see_all` gives every holder See_All. The Builder and Guest powers are the `builder` and `guest` roles.
- Control reads permissions too, never role order: see [roles guards].

## Guarded roles

A role that allows `protect.role` is guarded. Whoever holds it, a player or an object, is controlled only by something that holds `control.role.<role>` for that role. With several guarded roles, it must pass every one. Passing a guard gives no control by itself: `control.all`, ownership, zones and control locks decide from there, with TRUST and MISTRUST as in PennMUSH.

| Guarded role | Who passes its guard |
|---|---|
| god | nobody; #1 is itself |
| immortal | immortal, god |
| wizard | wizard, immortal, god |
| councilor | councilor, wizard, immortal, god |
| royalty | royalty, councilor, wizard, immortal, god |
| architect | architect, councilor, wizard, immortal, god |

So a wizard controls another wizard's things, as in PennMUSH, while royalty controls only what it owns. `control.role.god` is #1's alone: no role, override or `administrator` gives it.

Only #1 can guard a role, take a guard off or delete a guarded role; a pass can be granted only by something that holds it, and a guarded role can be given only by something that passes its guard, so nobody can shield themselves from those above them. As #1, to guard a role and let wizards past it:

```
@role/allow curator=protect.role
@role/allow wizard=control.role.curator
```

## What a wizard's work is split into

Being a wizard (`game.wizard`) is split into groups, so a custom role can hand out one part of a wizard's work without the rest. The `wizard` role allows all of them.

| Permission | Covers |
|---|---|
| `players.moderate` | @newpassword (not on a wizard), @sitelock, guests, @quota and @allquota, `checkpass()`, `connlog()`, `connrecord()` |
| `config.admin` | @config/set, @enable, @disable, @command, @function, @attribute and @power definitions, @hook |
| `packages.admin` | @package |
| `chat.admin` | Wizard channels (and Admin channels), channel privileges, @channel changes and nuking on channels you don't own, @wizwall, @wall, @rwall, the MOTDs and `wizmotd()`, @mail admin and stats, mail alias admin |
| `feed.admin` | @feed on every kind: defining kinds, their taps, members and limits (a kind's owner runs its own without it); see [@feed] |
| `softcode.sidefx` | side-effect functions, when the `sidefx_flag` option asks for the SIDEFX flag; see [SIDEFX] |
| `oob.engine` | sending the server's own `sharp.` packages with `oob()` or `@oob`, such as `sharp.play`, to correct what the server sent; see [oob engine] |
| `ids.admin` | [@ids/define], for owners you control |
| `wiki.admin` | wiki requirements (setting them, and skipping them), protecting and publishing pages; see [wiki permissions] |
| `server.operate` | @shutdown, @dump, @dbck, @purge, @readcache, @backup, @storage, @log, @slave, @kick, @uptime details |

## Staff permissions

These take parts of a wizard's standing over other players' things, so a role or an override can give one without `game.wizard`. `game.wizard` covers the first six, so taking it away takes them too.

| Permission | Covers |
|---|---|
| `game.chown.self` | @chown of another's object to yourself, without carrying it |
| `game.chown.any` | @chown between any owners, /preserve, @chownall, @atrchown to anyone; covers `game.chown.self` |
| `game.nuke` | @destroy and @nuke of players |
| `game.override` | setting wizard and locked attributes and locks on what you control |
| `game.flags.restricted` | setting wizard-only flags, and CHOWN_OK and DESTROY_OK, on what you control |
| `game.noforce` | nobody ranked below you may @force you |
| `game.noboot` | nobody ranked below you may @boot you; no role allows it |
| `game.override.movement` | passing enter, leave and exit locks; no role allows it |

Each can carry a reach (see [@permission reach]). On `game.noforce` and `game.noboot` a reach names who is kept out: with reach `architect`, nobody ranked at or below architect may force you.

## Who sees which roles someone holds

These may see the roles, overrides and permissions an object holds:

- the object itself
- whoever controls it, such as a thing's owner
- staff with `game.see_all`, `players.view` or `roles.admin`: by default helpers, moderators, royalty and wizards

An object may also see what its owner may. A door that staff built can ask about whoever walks up to it, and an object of yours can ask only about you and what you control.

Everyone else is refused by roles(), hasrole(), permission(), isapproved() and `@role/player`, and sees no Roles or Overrides line in `examine`. testlock(), elock() and lockfilter() refuse a `role^` or `perm^` key about someone whose roles you may not see.

```sharp
> think hasrole(*Ariel,approved)
#-1 PERMISSION DENIED: NOT CONTROLLED, NEEDS PLAYERS.VIEW
```

What stays public:

- `@role` lists the game's roles and what each allows, but not who holds them.
- The WIZARD and ROYALTY flags and the powers, which hasflag() and haspower() show as in PennMUSH.
- A lock with `role^` on a door, a channel or a board, for the player who tries it: it opens or it does not.

## Hidden roles

`game.hide.roles` hides your roles from players ranked below you, staff included. They see no WIZARD or ROYALTY flag on you in examine, flags(), lflags() or your name, no Roles or Overrides line when they examine you, only `everyone` from roles(), and a refusal from @role/player. hasflag() and hasrole() still answer, so softcode checks work as before. No role allows it.

With a reach it hides from players ranked at or below the reach instead: with reach `wizard`, other wizards do not see your roles either. A RhostMUSH import gives it to players with the HIDEBIT power, at the power's level.

```sharp
> @permission/allow *Ariel=game.hide.roles
> think roles(*Ariel)
everyone
```
Output: what royalty are told about a wizard who hides their roles. Ariel and God still get `wizard everyone`.

## Everyday permissions

Every object holds these unless a role or override denies them, so nobody notices them until one is taken away. One denied to a player is denied to everything the player owns as well. They let staff mute one thing precisely: `@permission/deny Twink=player.page` stops Twink paging, and `@permission/deny Twink=player.page/helper` stops Twink paging staff only.

| Permission | Covers |
|---|---|
| `player.page` | page, checked against each recipient; takes a reach |
| `player.create` | @create, @dig, @open, @clone and their functions |
| `player.give` | give, checked against the recipient; takes a reach |
| `player.receive` | being given things |
| `player.force` | @force |
| `player.chat` | @chat, @cemit, channel aliases, joining or running a channel; not listing, gagging, muting, hiding or leaving |
| `player.commands` | `$`-commands |
| `player.examine` | examining others' VISUAL objects; takes a reach |
| `player.modify` | control through a zone, a control lock or a SHARED player; takes a reach |
| `player.chown` | taking CHOWN_OK objects; takes a reach |
| `player.teleport` | @teleport by control or JUMP_OK; takes a reach, measured on what is moved |
| `player.password` | @password |

A role's Deny takes one from everyone holding that role, unless an override or a role other than `everyone` allows it.

## What still needs game.wizard

Everything else a wizard does still needs `game.wizard`: overrides in `examine`, @chzoneall, the preserve switches of @link, @clone and @chzone, and every check on whether the target is a wizard. A check that also takes a power, such as @halt with Halt or @sql with SQL_OK, takes that power as before. Any single command can be given its own permission with `@command/restrict <command>=PERM^<permission>`, and a function with `@function/restrict <function>=<permission>`.

A power made with `@power/add` is stored on the object as before.

A PennMUSH database imported into SharpMUSH keeps every privilege: WIZARD and ROYALTY become role assignments and each power an override, on the same objects.

## Roles and permissions from packages

A package can bring the custom permissions its softcode checks, roles that allow or deny them, and the role and permission categories they go in. Installing it creates what the game lacks and uses what the game already has without changing it. A package's role sets only custom permissions, and sits below the wizard role, so installing a package never hands out a built-in permission: allow those on its role with `@role` if you want them.

A package can also allow its own permissions on roles the game already has, such as `wizard`, so that wizards can use its staff commands at once. That may be a pattern (see [@role patterns]): the groups package allows `group.*` on `wizard`, which covers the permissions of every group, those made later included. Take one back with `@role/clear wizard=group.*`, and updates leave it cleared.

An upgrade keeps your edits. A field you changed on the package's role or permission keeps your value unless the new version changes that same field. Allowing or denying something else on its role is never undone.

Uninstalling, or a version that drops an item, removes it unless the game still relies on it: a role someone holds, a permission a role still sets, or a category with something in it is kept and becomes the game's own. Removing a permission clears every override of it.

::: seealso
- [@role]
- [@permission]
- [ROLES()]
- [HASROLE()]
- [PERMISSION()]
- [lock keys]
:::
