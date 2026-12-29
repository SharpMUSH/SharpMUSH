A long field can come in chapters, each kept in an attribute of its own, the way older games keep a
background in BG1, BG2 and so on. Staff give the field an attribute with a `*` in it, which stands for the
chapter: `BG*` keeps chapter 1 in BG1 and chapter 2 in BG2. A chapter is a word of up to 20 letters,
digits, `-` and `_`, usually a number.

## Writing chapters

- `+app/set background/2=<text>`: write chapter 2. An empty text clears it.
- `+app/write background/2`: write it over many lines.
- `+app/set background=<text>` is chapter 1.

`+app` shows every chapter in order, each under its name. A submission keeps them all, and staff see
which changed. In the web portal each chapter has its own box, with an empty one for the next.

## Setting it up

The form's Background field comes in chapters, as `BG*`. To put another long field in chapters, or to
allow Background 10 of them:

```
+apps/field/attribute personality=PERS*
+apps/field/chapters background=10
```

Output: `[APP] Done: Personality attribute: PERS*`, then `[APP] Done: Background chapters: 10`

`+apps/field/attribute background=BACKGROUND` puts Background back in one attribute.

A character who already has BG1 and BG2 from an imported database finds them as chapters 1 and 2.
The most characters, `max`, is for each chapter.

In the web portal, /apps/chargen/form shows the sections and fields as rows to edit, in order, and Save
writes them all.

**See also:** [[app|help:chargen.app]]
