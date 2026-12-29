`+avail/find <names>[=<length>]` lists the times in the coming days when you and every player named are all free, for at least `<length>`: `2h`, `90m`, `1h30m`, or a number of hours. Names are split by spaces or commas. Without a length, it looks for the game's (2 hours as shipped).

Each line is a free time, in your zone: the day, when it starts, when it ends, and how long it lasts. A player who has set no times counts as free throughout, and is named under the list.

You count as free only when every character on your account is: a time one of them is busy is left out. The others named count with their own entries.

For example:

`+avail/find Bob Cleo=3h`

Output: a box titled `Free times`, a row for each time the three of you are free for three hours or more, such as `Sat 17 Oct  09:00  21:00  12h`, then who was counted.

Free time is counted in steps of 30 minutes: a step is free when a free entry covers all of it and no busy entry touches it.

**See also:** [[avail|help:avail.avail]]
