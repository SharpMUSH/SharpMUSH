<!-- help-article
{
  "corpus": "help",
  "id": "compatibility-identity",
  "lookup": "compatibility identity",
  "aliases": [],
  "sections": [
    {
      "id": "time-precision",
      "heading": "Time precision",
      "lookup": "compatibility identity time precision"
    },
    {
      "id": "objids-and-stamped-dbrefs",
      "heading": "Objids and stamped dbrefs",
      "lookup": "compatibility identity objids and stamped dbrefs"
    },
    {
      "id": "pennmush-objids",
      "heading": "PennMUSH objids",
      "lookup": "compatibility identity pennmush objids"
    },
    {
      "id": "a-destroyed-object-s-dbref-is-not-reused",
      "heading": "A destroyed object's dbref is reused late",
      "lookup": "compatibility identity a destroyed object s dbref is not reused"
    },
    {
      "id": "number-precision",
      "heading": "Number precision",
      "lookup": "compatibility identity number precision"
    },
    {
      "id": "a-result-that-rounds-to-zero-from-below-is-0",
      "heading": "A result that rounds to zero from below is `0`",
      "lookup": "compatibility identity a result that rounds to zero from below is 0"
    },
    {
      "id": "fraction-representation",
      "heading": "Fraction representation",
      "lookup": "compatibility identity fraction representation"
    }
  ]
}
-->
# Compatibility Identity

SharpMUSH and PennMUSH differ in object identity and numeric representation. Object timestamps and objids use milliseconds here, automatic dbref allocation does not reuse purged objects, and some numeric results use a different textual form. The sections below explain these differences and the portable alternatives.

## Time precision

SharpMUSH stores object creation and modification times to the millisecond. PennMUSH stores whole seconds. Every function that reports one of those times answers whole seconds by default (see [compatibility arguments]), so a PennMUSH call gets a PennMUSH answer.

Because an objid carries the millisecond value, `[num(<obj>)]:[csecs(<obj>)]` does not rebuild one here, as it does in PennMUSH. Ask for the field the objid holds:

```sharp unchecked
> think [num(me)]:[csecs(me,ms)]
#1:1789000000123
```
That is the same two fields as `objid(me)`; whole seconds are not:

```sharp
> think strmatch(objid(me),[num(me)]:[csecs(me,ms)])
1
> think strmatch(objid(me),[num(me)]:[csecs(me)])
0
```

## Objids and stamped dbrefs

**A choice.**

**PennMUSH** functions that answer an object, such as `lcon()`, `con()`, `next()`, `where()`, `room()`, `rloc()`, `pmatch()` and `entrances()`, answer a bare dbref like `#12`.<br>
**SharpMUSH** answers its objid, `<dbref>:<creation time in milliseconds>`, like `#12:1790000000000`. Where PennMUSH's `unparse_dbref` produces a bare dbref in a message, SharpMUSH may produce the stamped form too.<br>
**Why.** A dbref is reused once its object is gone (see A destroyed object's dbref is reused late). Code that stores an objid it was given stops matching when the object goes, instead of pointing at whatever takes the number next.<br>
**Workaround.** Use `num()` for the dbref alone. Compare with `strmatch(num(<a>),num(<b>))` or `strmatch(objid(<a>),objid(<b>))`, never the text of one form against the other.

**Example.** The parity case `reach.refs` in `tools/parity/scenarios/69-mortal-reach.scn`.

## PennMUSH objids

A PennMUSH objid is `<dbref>:<creation time in seconds>`. An object imported from PennMUSH keeps its creation time, in whole seconds, so its SharpMUSH objid is the same number with `000` after it.

- **In attributes.** The import rewrites each objid in an attribute's text whose stamp is from 100000000 to 99999999999 to the millisecond form, under the number its object was imported as, and the import report lists where. A stamp outside that range, such as in `#3:12`, is left alone.
- **Typed or stored elsewhere.** An object reference reads a stamp from 100000000 to 99999999999 as seconds, so `#3:972377319` names the object `#3:972377319000` names. Objids kept outside the game, such as in SQL tables, still find their objects.
- **Compared as text.** An objid stored in seconds is not the same text as `objid()`'s answer. Put both through `objid()` before comparing: `strmatch(objid(<stored>),objid(%#))`.
- **Built from `csecs()`.** `[num(<obj>)]:[csecs(<obj>)]` names an imported object, but not one created here (see Time precision above). Use `objid(<obj>)`. The import report lists code that builds objids this way.

```sharp unchecked
> think objid(#3:972377319)
#3:972377319000
```

## A destroyed object's dbref is reused late

**A choice.**

**PennMUSH** puts a purged object's dbref, now garbage, on a free list; `new_object()` takes from it first (`free_get()`, `src/db.c`, `src/destroy.c`), so the last dbref purged is the next one created, about twenty minutes after the `@destroy`.<br>
**SharpMUSH** keeps the purged object on the recover list under its dbref (see [@recover]) for 30 days, or for good if it is a character. Once the entry is gone the dbref is free, and new objects take the free dbref that has waited longest (see [garbage]).<br>
**Why.** Code that stored the bare dbref would silently point at the next object to take it. Reusing late and oldest first gives a game time to notice; `@recover/refs` lists such code.<br>
**Workaround.** Store objids (`objid()`) rather than bare dbrefs: an objid stops matching once its object is gone, whatever takes the number.

Until purged, the object is only `GOING`, with `isdbref()` 1 on both servers. A second `@nuke` purges it at once; PennMUSH would answer `1` and create `#50` again:

```sharp unchecked
> @create Scratch
Created Scratch (#50:1789000000123).
> @nuke #50
> @nuke #50
> think isdbref(#50)
0
> @create Scratch
Created Scratch (#51:1789000000456).
```

## Number precision

`float_precision` is the number of decimal places every floating-point result is written with, trailing zeros dropped, as in PennMUSH. SharpMUSH defaults to 6, the same as PennMUSH, and caps the setting at 15. `round()` cannot ask for more places than the setting allows.

```sharp
> think pi()
3.141593
> think round(pi(),6)
3.141593
```

## A result that rounds to zero from below is `0`

**A choice.**

**PennMUSH** writes it `-0`, the sign C's `printf` leaves on it.<br>
**SharpMUSH** writes `0`.<br>
**Why.** `-0` and `0` are the same number, but compared as text, by `switch()`, `strmatch()` or a `$`-command pattern, they are different answers.<br>
**Workaround.** Compare numbers with `eq()`, which is true for `-0` and `0` on both servers.

PennMUSH answers `-0` to the first line:

```sharp
> think fdiv(-1,10000000000000000)
0
> think eq(-0,0)
1
```

## Fraction representation

**A choice.**

**PennMUSH** answers the simplest fraction within one part in 10^10. `frac()` walks the convergents of a continued fraction and stops at the first one inside that tolerance. Its own help says so: "dividing the numerator by the denominator of the results will not always return the original `<number>`, but something close to it".<br>
**SharpMUSH** answers the exact fraction of its argument, reduced. When no simpler fraction is within PennMUSH's tolerance, the two agree, which covers every number of six decimal places or fewer. When one is, SharpMUSH stays exact and PennMUSH does not.<br>
**Why.** Every number softcode can hand it is a decimal, so an exact rational always exists, and dividing the result out gives back exactly the number that went in.<br>
**Workaround.** `round()` the number first if you want a simpler fraction than the one it names.

```sharp
> think fraction(pi())
3141593/1000000
> think fraction(0.3333334)
1666667/5000000
> think fraction(-2.75)
-11/4
```

PennMUSH answers `348987/111086` for the first of those, off by 1.8e-11.
