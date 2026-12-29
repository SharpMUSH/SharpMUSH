`+config health` shows the settings and changes them:

- `days`: how many days `+health` counts over when you give none. 30.
- `baseline`: how many days before the window a player's usual pace comes from. 60.
- `minimum`: how many of those days a player must have posed on to be a regular. 4.
- `months`: how many months `+health/cohorts` shows. 12.
- `dead-days`: how many days without a pose make a room dead. 90.
- `limit`: how many rows each list shows. 20.
- `zone`: the time zone for a reader with no `TZ` of their own. UTC.

For example:

`+config health/baseline=90`

Output: `[CONFIG] Done: health/baseline is 90, was 60.`
