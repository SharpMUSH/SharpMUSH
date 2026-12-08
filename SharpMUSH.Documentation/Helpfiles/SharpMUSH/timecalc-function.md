<!-- help-article
{
  "corpus": "help",
  "id": "timecalc-function",
  "lookup": "timecalc()",
  "since": "0.9.0",
  "aliases": [
    "SECSCALC()",
    "timecalc"
  ],
  "sections": [
    {
      "id": "time-modifiers",
      "heading": "Time modifiers",
      "lookup": "timecalc time modifiers"
    }
  ],
  "redirects": {
    "TIMECALC2": "timecalc time modifiers"
  }
}
-->
# timecalc()

`timecalc(<timestring>[, <modifier>, ... ])`<br>
`secscalc(<timestring>[, <modifier>, ... ])`


These functions take a time, apply each modifier to it in turn, and return the result. timecalc() returns it in the same format as time(), and secscalc() as seconds since the epoch. They handle a much wider range of times than the other time functions.

`<timestring>` can be in the following formats:

YYYY-MM-DD<br>
YYYY-MM-DD HH:MM<br>
YYYY-MM-DD HH:MM:SS<br>
YYYY-MM-DD HH:MM:SS.SSS<br>
HH:MM<br>
HH:MM:SS<br>
HH:MM:SS.SSS<br>
now (Current time in UTC)<br>
An integer number of Unix seconds since 1970-01-01T00:00:00Z (with or without a unixepoch modifier). Numeric Julian-day input is not supported.

## Time modifiers

`<modifier>`s can be in the following formats:

NNN days<br>
NNN hours<br>
NNN minutes<br>
NNN.NNNN seconds<br>
NNN months<br>
NNN years<br>
start of month<br>
start of year<br>
start of day<br>
weekday N<br>
unixepoch<br>
localtime (Converts a UTC time to local time)<br>
utc (Converts a local time to UTC)

The modifiers are like those of SQLite's date functions, but a number is always read as Unix seconds, never as a Julian day. So `unixepoch` changes nothing.

Examples:
```sharp
think timecalc(now, +100 years, localtime)
Mon May 09 03:57:31 2118
think timecalc(secs(), unixepoch)
Wed May 09 12:19:21 2018
```
