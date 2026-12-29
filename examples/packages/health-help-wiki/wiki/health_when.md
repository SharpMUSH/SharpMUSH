`+health/when` maps when people pose: a row per weekday, a column per hour.

Each cell is how many approved characters posed in that hour, on average, over the days in the window. Each mark compares it with the busiest hour: `.` nobody, `-` under a quarter of the busiest, `+` under half, `*` under three quarters, `#` the busiest. The marks are coloured from your theme, and read the same without colour.

Hours are shown in your time zone, from your `TZ` attribute, or the game's when you have none. `+timezone` sets it when the time package is installed.

For example:

`+health/when`

Output: a box titled `When people play` with a line of hours, `00` to `21` every three hours, and a row of marks for each day from Monday.
