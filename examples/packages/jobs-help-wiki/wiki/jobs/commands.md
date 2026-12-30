Every `+job` switch, with the AnomalyJobs and Volund spellings it also takes. `<#>` is a job number.

| Switch | What it does |
|---|---|
| (none) | `+jobs` lists; `+job <#>` reads; `+jobs <bucket>` lists a bucket |
| `/list`, `/bucket <bucket>` | one bucket's open jobs. `/pending` lists as `+jobs` does |
| `/all` | every open job; `/all <#>` reads one with its log |
| `/mine` `/new` `/overdue` `/player` `/held` | lists |
| `/who <player>` `/from <player>` `/search <text>` | lists |
| `/old`, `/finished [<bucket>]` | closed jobs |
| `/<page>` after any list's switches | that page of it: `+jobs/2`, `+job/old/3 <bucket>` |
| `/next` `/scan` `/brief` `/catchup` | unread jobs |
| `/last <#>=<n>` `/act <#>` | the last few messages; the log |
| `/reply <#>=<text>` | public reply |
| `/note`, `/add`, `/comment`, `/staffcomment <#>=<text>` | staff-only note |
| `/mail <#>=<text>` | public reply, mailed even to someone who turned mail off |
| `/claim` `/unclaim <#>` | handle a job, or stop |
| `/assign <#>=<names>` | set the handlers; `+<role>` assigns a role |
| `/unassign <#>=<names>` | take these off the handlers |
| `/watch`, `/tag` and `/unwatch`, `/untag <#>` | follow a job |
| `/addhelper` `/remhelper <#>=<player>` | someone who may read and answer it |
| `/source <#>` | who filed it (Job Admin) |
| `/state <#>=staff/player/held`, `/hold <#>` | whose turn it is |
| `/approve` `/deny` `/complete` `/cancel <#>[=<text>]` | close it |
| `/status <#>=<text>` | the one-line update the player reads; empty clears it |
| `/check` `/uncheck <#>=<step>` | tick or untick a checklist step |
| `/scene <#>=<scene>` | attach a scene log (the filer, a helper or staff) |
| `/audit` | approvals made at once that nobody has checked |
| `/audit <#>` `/revert <#>=<why>` | keep one, or undo it |
| `/reopen`, `/revive <#>` | open it again |
| `/delete <#>` | remove it (Job Admin) |
| `/due <#>=<when>` | `3d`, `12h`, `1w`, `8d 5h`, a date, or `none` |
| `/priority`, `/esc <#>=<level>` | low, normal, high (green, yellow, red) |
| `/name <#>=<title>` | retitle |
| `/trans`, `/bucket <#>=<bucket>` | move to another bucket |
| `/merge <from>=<into>` | fold one job into another |
| `/edit <#>/<entry>=<old>/<new>` | fix your own message |
| `/format <#>/<entry>=markdown/softcode` | how a message shows |
| `/create`, `/new <bucket>/<title>=<text>` | file a job in a bucket, as `+request` does |
| `/query <player>/<title>=<text>` | ask a player something |
| `/options mail=on/off` | job mail |

A switch can be shortened to any start that only it has: `/rep` is `/reply`, and `/soft` is `/softcode`.

Checkout, job locks and progress percentages are not kept: handlers and states say the same.
