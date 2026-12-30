MudForge knows every terrain in `help world standard types`. For a word of your own, it guesses the ground from the word, and if it cannot guess it draws the room indoors. To choose the ground yourself, write `word=terrain`, with `|` between entries:

```sharp
> +config gmcp-mudforge/terrains=canal=water|old road=field
```

These are the terrains it draws:

- Indoors: `inside building metal`
- Towns: `city town ruins`
- Open land: `field hill hills plateau wasteland beach`
- Woods: `forest lightforest darkforest thickforest jungle taiga`
- Wet land: `swamp marsh mire`
- Water: `water river stream swim noswim ocean underwater`
- Sand and cold: `desert dunes sandy tundra ice`
- Rock: `mountain rock lava`
- Below ground: `cave underground catacomb sewer shadow crystal`
- Sky: `air cloud`
