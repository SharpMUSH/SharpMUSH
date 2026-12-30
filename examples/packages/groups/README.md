![Groups logo](logo.webp)

# Groups

Guilds, factions, crews and clubs. A group has members with ranks and titles, takes invitations and applications, and
can have subgroups and chat channels only its members can join. Each group is a role, and what its members may do are
permissions of the game, such as `group.navy.invite`, so any lock can ask about them.

![The list of groups with `+group`](shots/list.webp)

*The groups with `+group`: a heading for each category, and subgroups under the group they are in.*

![A group with `+group navy`](shots/group.webp)

*A group with `+group navy`, as its leader sees it: who may do what is at the end.*

![Its ranks with `+group/ranks`](shots/ranks.webp)

*Its ranks with `+group/ranks`.*

![Its channel in the web portal](shots/channel.webp)

*Its channel in the web portal, open to its members only.*

## Commands

- `+group` lists the groups by category, each subgroup under the group it is in. `+group <group>` shows one.
- `+group/accept`, `+group/apply` and `+group/leave` join and leave.
- `+group/invite`, `+group/admit`, `+group/rank`, `+group/title` and `+group/remove` manage members, for whoever has
  the permission to.
- `+group/addrank`, `+group/assign`, `+group/grant` and `+group/set` change ranks, OOC roles, permissions and settings.
- `+group/subgroup` makes a group inside a group.
- `+group/allow <group>/<player>=<channel>` lets one player onto a group's channel without making them a member. With
  the add-ons, it works for the group's boards and radio frequencies too.
- Group staff use `+group/create`, `+group/add`, `+group/channel` and `+group/delete` (`+help groups/staff`).

## Permissions

Rank 1, the leader, has every permission. The other ranks give none: a leader gives permissions to members by name, or
to all of them.

- `+group/grant navy/Wren=invite moderate` lets Wren invite players and moderate the group's channels and boards.
- `+group/grant navy/members=invite` lets every member invite players.
- `+group/revoke` takes a permission back, with the same arguments.

### OOC roles

An OOC role is a name for what a member does for the group out of character, with the permissions for it, whatever their
rank. A new group has Organizer (all six permissions every group has), Moderator (`moderate` and `title`) and Recruiter
(`invite`).

- `+group/assign navy/Wren=moderator` makes Wren a Moderator, and `+group/unassign` takes it back. Rank 1 can have one too.
- `+group/addrole navy/Quartermaster=vault` makes one of the group's own, or changes its permissions.
- `+group/roles navy` lists them and who has them.

The end of `+group navy` lists who has each permission, for members with the `moderate` or `manage` permission, rank 1,
the group's heads and group staff.

## Logo

`+group/set navy/logo=https://example.com/navy.png` puts a picture at the top right of `+group navy`, beside the
description. The web portal shows it, and so do terminals and MXP clients that draw pictures. Everyone else sees the screen
without it. `+config groups/logo-side=left` moves every group's logo to the left.

## Description

`+group/set navy/description=Ships and sails.` writes the group's description. It is kept on a wiki page named after the
group, and `+group navy` shows what the page says. The page is made the first time a description is written, and only those with the
`manage` permission in the group can edit it, with the same command or on the wiki. While a group is hidden, its page is
private to its members.

Writing on the wiki needs the wiki's own permissions, `wiki.create` for a new page and `wiki.edit` after that. For someone
who can't make pages, the description is kept on the group instead.

`+group/set navy/wiki=Fleets` links a page that is there already, and `Fleets#The Navy` one section of it. The page has to
exist, and whoever links it has to be able to read it. The wiki decides who may read and edit such a page.

`+config groups/descriptions=group` keeps descriptions on the group. A linked page is then shown only when the group has
no text of its own. Changing the setting moves nothing: descriptions already written stay where they are.

Deleting a group leaves its wiki page. The wiki's own staff can delete it.

## Categories

`+group/set navy/category=Military` puts a group under a heading in the list. `+config groups/categories=Military|Guilds|Families`
names the headings staff may use and their order; without it, any text will do and the list is alphabetical.

## Heads

Members with the `subgroups` permission in a group are the heads of every group below it: they can do there what rank 1
can, and its channels are open to them. So are its boards with `groups-bboards`, and its radio frequencies with
`groups-radio`. Rank 1 always has the permission.

- `+group/set navy/parent=fleet` puts a group under another, and so under its heads. Only group staff can.
- `+group/grant fleet/Raya=subgroups` makes a member a head.
- `+group/set navy/independent=yes` keeps the heads above out of a group. Only group staff can.

## Locks

- `role^group-navy` passes the members of Navy, and ``GROUPS`MEMBER`NAVY`RANK:1`` those at rank 1.
- `perm^group.navy.moderate` passes those with the `moderate` permission. A group can have permissions of its own, made with
  `+group/addpermission`.

## Add-ons

- `groups-bboards`: bulletin boards for a group's members, as many as it needs. `+bbread` lists them under the group's name.
- `groups-config`: the settings in `+config groups`.
- `groups-help`: the topics in `+help groups`.
- `groups-who`: a column in `+who` with the abbreviation of each player's group, in its colours. `+config groups/who-heading`
  names the column, and `+config who-where/who-columns` places it.
- `groups-profile`: a "Group" button on the portal's Characters page, once staff set `+config groups/page=yes`. Each group
  is a card with its logo and description, which opens its members by rank. A hidden group shows only to those who can see
  it, and a private one doesn't show its members.
