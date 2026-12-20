# Portal themes

The portal's look comes from three layers, each laid over the one before:

1. **`tokens.css`**: the default value of every CSS custom property the portal paints with (Phosphor's).
2. **The theme**: thirteen colours and a set of style choices, turned into a `:root` rule by
   `ThemeResolver.Resolve`. Every other colour (status, code, syntax, shadows, gradients) is derived from those
   thirteen, so each stays readable on that theme's surfaces.
3. **The theme's stylesheet**: CSS staff write for anything the colours and choices do not reach. It loads last.

## Choosing a theme (players)

Each character has its own theme and accent, stored with the character, so a player can tell their windows apart
and the choice follows them to every device. To set it, open the account menu (the profile card at the bottom of
the sidebar) and choose **Theme**. The page is `/settings/theme`, also under Settings > Preferences, and each
character on the Account page has a palette button that opens it at that character.

**Game default** follows the browser's light or dark preference. An accent that would be too faint on the chosen
theme is moved toward white or black until it reads at 4.5:1.

**Colour vision** sits above the themes: Typical, Protan (red-weak), Deutan (green-weak), Tritan (blue-weak) or
Mono (no colour). No browser reports colour blindness (there is no media query for it, and operating-system colour
filters act after the page is drawn), so the player says which applies. With no theme chosen, the default becomes
that vision's pair, dark or light by the browser's preference. With a theme chosen, the theme stays and only its
derived status colours (`danger`, `success`, `info`, `special`, `secret`) and code colours change to the vision's set. It is
stored with the character (`CharacterAppearance.Vision`) like the theme and accent.

**Image filters** give pictures the theme's tone (its `imagery`): Directive's smoky monochrome, Fantasy's sepia,
and so on. That covers banners and covers, and also pictures put in the game: avatars, portraits, galleries, room,
thing and exit pictures, scene headers and sidebar rows, maps, and wiki and schema images. A player turns them off to see every picture in
its own colours, under any theme: **Image filters** in the account menu switches it for the acting character, and
the Theme page sets it for each character. It is stored with the character (`CharacterAppearance.ImageFilters`, on
unless turned off) and reaches the page as `data-image-filters="on"` or `"off"` on `<html>`, beside the theme's
parts. Under `"off"`, `shell.css` sets `--image-filter: none` after the theme layers, and the theme's resolved CSS
repeats that rule after its own stylesheet (`ResolvedTheme.ImageFiltersOffRule`), so a stylesheet that sets
`--image-filter` on `:root` does not put the tone back. A stylesheet that writes `filter` on pictures itself is not
covered by the switch; use `--image-filter` instead. Signed out, the browser keeps the last character's choice.

**Reduce motion** holds the portal still: a theme's background stops moving, and nothing slides or springs. It is
on whenever the browser reports `prefers-reduced-motion: reduce`, and a player can turn it on for a character in the
account menu or on the Theme page. It is stored with the character (`CharacterAppearance.ReduceMotion`, off unless
turned on) and reaches the page as `data-reduce-motion="on"` or `"off"` on `<html>`. Under `"on"`, `globals.css`
zeroes the movement durations and sets `--ambient-play: paused`, as the media query does, and the portal's scripts
scroll at once instead of smoothly. A stylesheet that moves something keys it off both: the media query and
`[data-reduce-motion="on"]`. Signed out, the browser keeps the last character's choice.

## Built-in themes

`BuiltInThemes.All` (`SharpMUSH.Contracts/Models/Portal/PortalThemes.cs`):

- **Phosphor** (dark) and **Daylight** (light), the default looks: the phosphor accent on warm charcoal or warm
  paper, titles in Space Grotesk, a fine grain, and the `lifted` frame (cards on an elevation shadow, a glow on the
  Home hero).
- **Directive Light** (`directive-light`) and **Directive** (`directive`, dark), after the title screen and menus of a
  mobile tactics game, the dark one the light one inverted: a grey field under a soft light between letterbox bars,
  condensed capitals (Saira Condensed) after a corner triangle with a yellow slab under them (`designator`), square
  tiles on a soft drop with a yellow stripe down the left edge, a register cross and a corner triangle (`dossier`),
  yellow on the primary control, a yellow wireframe hanging from the top of the page that turns once every
  three minutes (still under reduced motion), and pictures in smoky monochrome (`smoke`). Their layout themes carry a look too.
- One per MSSP genre, with the ids the telnet layout themes use: `fantasy`, `historical`, `horror`, `modern`,
  `mystery`, `romance`, `science-fiction`, `spiritual`.
- Anime: `magical-girl`, `shojo`, `idol`, `slice-of-life`, `shonen`, `sports`, `mechmachine`, `real-robot`, `super-robot`, `isekai`, `yokai`.
- Cartoons and comics: `comic-book`, `rubber-hose`, `eighties-cartoon`.
- Neon and space: `cyberpunk`, `synthwave`, `space-opera`, `starship-console`.
- Console and tabletop role-playing games: `heart-realm`, `crystal-epic`, `crystal-epic-16bit`, `calling-card`, `jrpg`,
  `adventurers-handbook`, `trailblazer`. Each evokes a style with its own drawings and an OFL face, never a game's
  name, logo, art or font. Their layout themes also carry a look (border, title ornaments, bullet, gauge).
- Fan-game settings: `gothic-punk`, `dragonrider`, `fleet-command`, `gaslight`, `desert-planet`, `arcane-academy`,
  `steampunk`, `frontier`, `wasteland`. Settings that games on the MU* lists come back to, drawn the same way, and their
  layout themes carry a look too.
- Game menus: `archivist`, `arena`, `ashen`, `relic-slate`, `precinct`. Each takes the menus
  of a kind of modern game (an android archive, a shooter's lobby, a soulslike, an ancient-tech tablet, a painterly
  detective RPG) and shows off the menu settings below, never a game's name,
  logo, art or font.
- Creature games: `wild-tamer`, `data-partner`. One takes the look of a game about catching creatures in tall grass
  (field-guide cards, fat capsule buttons, health bars that change colour), the other of a game about raising a
  digital partner (a wireframe world, cards as a handheld's screen, block meters). Their own drawings and names, never
  a franchise's creatures, logos or devices.
- Chinese history and building: `vermilion-court` (light: a palace hall's gold roofs, red columns and painted beams)
  and `three-realms` (dark: three camps' banners on a ridge over a river, bamboo-slip records, cinnabar seals). Their
  drawings are made for SharpMUSH, never taken from one dynasty's, novel's or game's art.
- Japan: `torii` (a tunnel of vermilion gates at night), `inkwash` (ink mountains in mist on washi),
  `modern-japan` (a pale dusk over Fuji, a lattice tower and the city) and `modern-japan-night` (the same city after
  dark).
- Light-line science fiction: `lumen-grid` (cyan and amber light traces on a black grid floor, with light running
  along the floor lines now and then) and `jovian` (an indigo orbit with a gas giant, armour-plate card titles and a
  heartbeat of light through dense channels). Their own drawings and OFL faces, never a film's or game's name, logo or
  art.
- Colour vision: `protan-dark`, `protan-light`, `deutan-dark`, `deutan-light`, `tritan-dark`, `tritan-light`,
  `mono-dark`, `mono-light`. Phosphor's or Daylight's surfaces and text, with an accent, warning and missing-link
  colour picked for that vision. They draw no grain: their colours reach 4.5:1 against the flat surfaces, and the
  grain would take some below it.

Every built-in theme but the genres also has a layout theme of the same id for the game's terminal output
(`LayoutThemes.Own`, `SharpMUSH.Library/Markup/LayoutThemes.cs`), its colours copied by hand: background `bg`,
surface `surface-2`, foreground `text`, primary `accent`, secondary `accent-2` (else `text`), tertiary `accent-3`
(else `warn`), muted `text-faint`, and the status colours the resolver derives, each moved toward white or black
until it reaches 3:1 (primary, muted) or 4.5:1 (the rest) against `bg`. A new built-in portal theme needs one too:
`PortedLayoutThemeTests` fails until it has it. The genres keep MarkupString's genre layout themes. `sharpmush`,
Phosphor's teal on black, is the game's default `layout_theme`. Every genre
theme has a texture, a card frame and a title face no other genre uses
(`ThemeResolverTests.EachGenreHasATextureAndFrameOfItsOwn`), except that a night version of a theme
(`modern-japan-night`) keeps its day theme's title face; the colour vision themes keep Phosphor's or Daylight's frame and title face, without the grain.

### How the colour vision sets were picked

`ThemeVision` (`SharpMUSH.Contracts/Models/Portal/ThemeVision.cs`) holds each vision's status and code colours for
dark and light themes. They were searched for by simulating the vision (Machado, Oliveira and Fernandes 2009, at
full severity, so they also hold for the milder "-anomaly" forms) and keeping colours as far apart in OKLab as the
4.5:1 floor allows. `ThemeVisionTests` checks the result the same way: on each vision theme, the accent, warning,
missing-link and four status colours are at least 0.12 apart as that reader sees them (danger and missing-link may
match, since both mean something is wrong), the secret colour as far from the status colours and warning, and the code
colours at least 0.08. Mono sees lightness only, so it checks only the pairs read side by side (danger and success,
accent and missing link, warning and danger, accent and warning, info and special, secret and special, secret and
danger) and keeps the typical code colours.

A staff theme can name the vision it is made for under **Colour vision** in the editor; it then derives that
vision's status and code colours.

## Making themes (staff)

`/admin/themes` (Admin > Portal > Themes) needs the `layout.admin` permission. Built-in themes are read-only;
**Duplicate** starts an editable copy. **Try on the portal** paints the whole portal with the unsaved draft.

### Colours

The thirteen colour tokens:

| Token | Used for |
|---|---|
| `bg` | The page |
| `surface` | Cards and panels |
| `surface-2` | Raised rows, the current sidebar row |
| `surface-3` | Sidebars and the top bar |
| `rail-bg` | The icon rail |
| `text`, `text-dim`, `text-faint` | Body, secondary and hint text |
| `border`, `border-soft` | Borders and dividers |
| `accent` | Links, the current item, primary buttons (a character's own accent replaces it) |
| `warn` | Unsaved and changed |
| `link-missing` | Links to wiki pages that do not exist, alerts |

The contrast report lists every pair that must reach 4.5:1 (WCAG AA for text) and flags any that fall short.

A theme may also colour the band across the top of every card, behind its title (`card-head`, in Complex and Custom,
under **Card heading**). It is optional: `none` (or `inherit`, or an empty field) leaves the band to the frame, which
draws its own or none. Set, the
portal draws the band in that colour and works out the title (`--card-title-ink`), the secondary text and buttons
(`--card-head-ink`) and the links (`--card-head-link`) on it, each the theme's own colour where it already reads (7:1
for the title, 6:1 for the rest, which leaves room for a texture drawn over the band) and otherwise moved toward white
or black until it does. A mid-grey band that neither reaches gets whichever of white or black reads better. The page then carries `data-card-head="filled"`
(`plain` otherwise), which re-inks the buttons in the band. The editor shows the band with its three inks.

The status colours (`danger`, `success`, `info`, `special`, `secret`) are optional too, under **Status colours**. A
theme that sets one starts from it instead of the portal's; either way it is moved until it reads on the page and its
surfaces at 4.5:1, and MudBlazor's matching colours follow. A reader who chose a colour vision gets the colours made
for it, whatever the theme sets.

### Generating colours

The **Generate colours** panel makes all thirteen from a MarkupString `ThemePalette`, the same palettes the game's
layout themes (`layout_theme`, a layout function's `theme` option) use:

- **From one colour.** Pick a seed, a harmony and a contrast level. This runs
  `ThemePalette.Generate(seed, harmony, mode, contrast)`. The harmony picks the other hues: `monochrome` keeps the
  seed's, `analogous` takes its neighbours, `complementary` its opposite, `split` the two either side of the
  opposite, `triadic` and `tetradic` three or four evenly round the wheel. Contrast (0 to 1) raises every colour from
  the minimum toward 7:1.
- **From a preset.** `ThemePalette.Presets`: `terminal`, the eight genre palettes (`fantasy`, `historical`,
  `horror`, `modern`, `mystery`, `romance`, `science-fiction`, `spiritual`), and base16 schemes (`nord`, `dracula`,
  `gruvbox-dark`, `solarized-dark`, `solarized-light`, `tokyo-night`, `catppuccin-mocha`, `catppuccin-latte`). A
  generated palette (a genre, or anything with a seed) is made again for the theme's light or dark mode. A base16
  scheme is fixed colours and brings its own mode.
- **From JSON.** Anything `ThemePalette.TryParse` reads: a preset's name, or an object with any of `preset`,
  `base16` (sixteen colours), `seed` with `harmony` and `contrast`, `mode`, and `colors` setting roles:

  ```json
  {"seed": "#6b4fa8", "harmony": "triadic", "contrast": 0.3, "mode": "light"}
  {"preset": "nord", "colors": {"primary": "#88c0d0"}}
  ```

`ThemeGenerator.FromPalette` maps the palette's roles onto the tokens: background is the page and surface the cards
(in a light theme the cards take the palette's background and the page sits a step darker), foreground is the text
with the dim and faint shades mixed toward the page, primary is the accent, warning is `warn` and error is
`link-missing`. Every colour that carries text is then moved toward white or black until it reads at 4.5:1 on every
surface, so a generated theme passes the contrast report. Generating replaces only the colours; style choices and
the stylesheet stay.

The same from C#, in a plugin or a tool:

```csharp
using MarkupString;
using SharpMUSH.Library.Models.Portal;

var palette = ThemePalette.Generate(new RgbColor(0x6b, 0x4f, 0xa8), ThemeHarmony.Triadic, ThemeMode.Light, contrast: 0.3);
// or ThemePalette.Preset("nord"), or ThemePalette.TryParse(json, out var palette, out var error)

var (colors, dark) = ThemeGenerator.FromPalette(palette);
// colors: the thirteen colour tokens. POST them to api/themes as the Tokens of a PortalThemeRequest
// (with style choices if you like); the caller needs layout.admin.
```

### Style choices and parts

A theme's look is a set of named parts, never CSS of its own. `ThemeStyles` holds only the names; the CSS for each
value is one rule in `SharpMUSH.Client/wwwroot/css/themes/`, keyed on a data attribute:

| File | Attributes |
|---|---|
| `faces.css` | `data-font-display`, `data-font-body` |
| `shape.css` | `data-corners`, `data-titles` |
| `textures.css` | `data-texture`, `data-texture-strength` |
| `frames.css` | `data-frame-marks`, `data-frame-edge`, `data-frame-shadow` |
| `titles.css` | `data-ornament-glyphs`, `data-ornament-underline`, `data-effect-color`, `data-effect-shadow`, `data-highlight` |
| `imagery.css` | `data-imagery` |
| `menus.css` | `data-selection`, `data-buttons`, `data-material`, `data-meters` |
| `motion.css` | `data-motion`, `data-atmosphere` |

Seven of the settings come from game menus, and any theme can take any of them. A theme that names none gets the
first choice of each, which is how the portal looked before they existed:

- **Current line** (`selection`): how the current page in a menu is marked. `standard` (each menu's own mark: a glowing bar in the
  main menu, a raised row in a section's sidebar), `bar` (a squared block in the text colour), `skew` (a slanted accent plate), `halo` (a pool of light behind the
  words), `brackets` (corner ticks), `lift` (a raised, tilted card), `stroke` (a brush stroke under the words), `lantern` (a small lantern hung
  beside the line and a rule under it), `pennant` (a swallowtail flag on a pole behind the line), `gate` (a beam over the line on two
  posts), `wash` (a pale ink smear), `platform` (a block in the text colour with a line-coloured edge), `trace`
  (a line of light with a bright head), `lockon` (a bar of light at the left and reticle corners closing on the right end, like a target lock), `hand`
  (the line steps in and a white pointing glove sits in the space it leaves, as a console role-playing game's menu cursor). The
  rules set the `--select-*` variables that `.phosphor-nav-link.active` in `shell.css` and `.kit-row--current` in
  `Kit/SidebarRow.razor.css` read.
- **Buttons** (`buttons`): the cut of the portal's capsule buttons and MudBlazor's filled and outlined ones, and how
  each looks pressed. `standard`, `skew` (slides into its shadow), `keycap` (a thick base it sinks into), `notch` (two
  corners cut), `bar` (square ends, spaced capitals), `brush` (a painted shape that tips), `plaque` (a name board with pointed ends and a
  thick foot it sinks into), `seal` (a square-cut chop with a double rim that stamps down, tilted), `capsule` (round and ringed,
  on a thick lip that flattens when pressed), `console` (corners cut, lit from inside in `accent-3` when pressed),
  `lacquer` (vermilion lacquer with a black lip and a grain), `ink` (an arched dry-brush stroke that soaks wider when
  pressed), `pill` (a rounded plate that rings like a ticket gate), `lightring` (round ends in a glow ring that flares when
  pressed), `blade` (angled ends and spaced capitals, sinking onto an accent-2 keel), `neon` (a lit tube in spaced capitals
  that flares when pressed). The rules set the `--button-*` variables that
  `Kit/CapsuleButton.razor.css` and `shell.css` read, among them the capsule's fills (`--button-fill`,
  `--button-press-fill`, `--button-plain-fill`) and the mask of a stroke drawn behind its words (`--button-stroke`).
  `--button-fill` (the button's whole background, as a `background` value: a colour, gradients or pictures), `--button-press-fill` and `--button-ink` reach
  every primary filled button too, whatever the cut, so a stylesheet that sets them restyles both kinds of button.
- **Card material** (`material`): what cards are made of, under their frame. `solid`, `glass` (blurs the page behind
  it), `hologram` (accent light and scanlines), `veil` (fades out at the sides), `cardstock`, `felt`, `wood`, `lcd` (a
  fine dot grid, as a handheld's screen), `silk` (a fine weave), `bamboo` (the seams of bound slips), `lacquer` (black
  lacquer with a soft sheen), `washi` (paper fibre), `lightline` (dark glass lit at the edges), `gradient` (a menu window lit from its four corners: `surface-2` at the
  top left, `surface` at the top right, `surface-3` at the lower left and `bg` at the lower right). It sets
  `--card-material`, the fill under `--card-marks`, and `--card-backdrop`.
- **Meters** (`meters`): MudBlazor's progress bars, such as a loading or import bar. `bar`, `segmented`, `slanted`, `slats` (slanted segments), `pips`,
  `hairline`, `vital` (fat and ringed; a sheet's stat bar turns the warning colour under half and the danger colour
  under a fifth), `abacus` (beads on a rod), `arrows` (a row of arrows), `brush` (a tapering ink stroke), `route` (stops
  on a line, as on a rail map), `orbs` (ten round sockets with a rim and a shine, the filled
  ones glowing in the bar's colour).
- **Motion** (`motion`): how cards and menu lines arrive and what loops. `calm` (fades only), `still` (nothing moves,
  not even the atmosphere), `snappy` (cards rise, menu lines slide in), `drift` (the background drifts slowly),
  `wobble` (cards are dealt in, the current line floats and tilts), `bob` (the current line bobs), `unfurl` (cards open downward like a scroll), `nudge` (cards rise, and the
  current line's marker nudges back and forth toward it, as a pointer does; made for the `hand` selection). Arrivals use
  `--duration-enter`, which reduced motion zeroes; under reduced motion, or with the player's reduce-motion toggle,
  `globals.css` also stops every loop.
- **Atmosphere** (`atmosphere`): a layer `ThemeTexture` draws over the texture and under the page. `none`,
  `vignette`, `fog`, `embers`, `motes`, `crt` (dark corners and scanlines), `slashes`, `datastream` (thin trails of
  `accent-3` and `accent-2` falling far behind the page), `sky-lanterns` (a few lanterns rising slowly), `smoke` (low smoke
  drifting across), `petals` (blossom falling), `circuit` (circuit traces with a band of light sweeping along them), `heartbeat`
  (dense channels round a heart a third of the way down the page, which beats a double pulse of light out along them).
  The last two draw a rim, a dark groove and a moving glow, each masked by the same channels; `still` motion or reduced
  motion leaves them unlit. The rest move slowly, behind the page and never on it: `neon-rain` (rain falling in two
  depths past far neon in the accents, each drop taking the colour of the light behind it), `sweep` (a band of light
  running down the texture's lines), `glint` (a faint sheen crossing the texture's glass or plates now and then),
  `radar` (a beam turning about the texture's centre, lighting its contacts as it passes), `orbit` (a gentler light
  turning round a circle, with motes rising), `twinkle` (the texture's stars flaring and fading), `blink` (a console's
  readouts lighting in turn), `starlight` (stars drifting past in three depths), `stage-lights` (glitter in the
  spotlight beams and lightsticks swaying along the foot), `beacon` (two warning lights flashing in turn), `rays` (rays
  turning very slowly about a sun below the window). Its colours are the theme's.

  Besides a still, a deep and a moving layer, the atmosphere has a lit layer on top (`--atmosphere-lit`, with
  `--atmosphere-lit-size`, `--atmosphere-lit-repeat`, `--atmosphere-lit-mask` and `--atmosphere-lit-motion`): light
  that shows only through its mask, usually the drawings the texture names as catching light (`--texture-lit-mask`,
  and `--texture-lit-at` for the point a turning light turns about). `--atmosphere-lit-follow` gives the lit layer the
  texture's own movement (its drift and its layers' loop), so the light stays on the drawings it lights. `--atmosphere-still-motion` gives the still layer a loop of its own, and
  `--texture-layer-motion` the texture's drawn layers (the readout rolls upward). A drawing that animates itself, as
  the turning crystals do, names a still drawing beside it, `var(--ambient-flow, <moving>), var(--ambient-rest,
  <still>)`, so only the still one shows under `still` motion or reduced motion.
- **Highlight** (`highlight`): light on the page itself. A card never moves; it gets at most a still lit edge
  (`--card-highlight`, drawn by `KitCard`). The page title carries the motion (`--title-motion`, in `PageHeader`),
  which stops with the atmosphere. `none`, `neon` (the title hums and now and then stutters like a tube), `pulse`
  (its glow swells and fades slowly), `glitch` (it tears into the two accents for a moment), `firelight` (it warms and
  cools as if lit by a flame).

A component that shows a picture put in the game marks its `<img>` `game-picture` (the wiki's Markdown marks its own
`wiki-img`); `shell.css` gives both `filter: var(--image-filter)`.

`ThemeResolver.Resolve` returns them as `ResolvedTheme.Parts`, with `data-scheme` (`dark` or `light`) for rules that
differ between the two (`[data-scheme="dark"][data-texture="paper"]`). `ThemeProvider` puts them on `<html>` (the
boot script in `index.html` does it first, from the cached theme); `ThemeSwatch` puts another theme's on itself.

Drawings are SVG files under `wwwroot/themes/drawings/` (`shared/` for noise, clouds and starfields several parts
use), black on clear, used as CSS masks. `layers.css` paints them: the page texture (`ThemeTexture`) and every card's
marks (`ThemeMarks`) are one layer per colour, filled with `--text`, `--accent`, `--accent-2`, `--accent-3` or
`--border` (and on cards `--card-ink-grain`) wherever that colour's mask (`--texture-mask-accent`,
`--card-mask-accent`, ...) is. So every drawing takes the theme's colours. `accent-2` and `accent-3` are two
decorative colours that never carry text; a theme that sets none gets `link-missing` and `warn`.

The editor has three modes, stored as the `mode` style token:

- **Simple**: one menu per setting. A texture, frame, ornament or effect picks all its parts
  (`ThemeStyles.Frames`, `Ornaments`, `Effects`); a theme's own part values are ignored.
- **Complex**: a menu per part (`ThemeStyles.PartKeys`), the two decorative colours, the status colours and the card
  heading colour.
- **Custom**: Complex, and the theme's stylesheet. Only a Custom theme's stylesheet applies; a theme with a
  stylesheet and no mode counts as Custom.

`ThemePartsCssTests` checks that every choice has a rule, every rule names a choice, every drawing a rule names
exists and is used, drawings carry no colour, and the parts CSS loads nothing but drawings.

### The stylesheet

In Custom mode the **Stylesheet** box takes CSS for everything else. It is unlayered and loads after the theme's
`:root` rule, so it wins over the colours and over every part rule (those sit in `@layer themes`). A theme without
one shows a starter: every variable with this theme's value, commented out; the rules its parts apply, from
`css/themes/`, rewritten as commented-out `:root` rules (`ThemeStylesheet.PartRules`); and an empty rule for each
part of the portal listed below. The starter changes nothing until it is edited, and is not stored if left as it
is.

**Where things belong:**

1. **Variables first.** A `:root` rule reaches every page at once and survives portal updates that move classes
   around. Uncomment a line in the starter's `:root` and change its value.
2. **The shell**, then **cards and page headers**, then **content**, then **controls**: rules for the parts in the
   table below, for what a variable cannot say (a gradient behind the rail, a border on one side only).

Colour tokens set in a `:root` rule count as the theme's own: they replace the colour pickers (the editor says
which), the contrast report checks them, and MudBlazor's palette uses them. A character's own accent is set once more
after the stylesheet, so a theme that sets `--accent` still shows each character's.

Component classes are doubled in the starter (`.kit-card.kit-card`). A component's own scoped rule carries an
attribute as well as the class, and a rule here needs the same weight to win; a single class that does nothing is
the sign to double it.

#### Variables

| Group | Properties |
|---|---|
| Surfaces | `--bg`, `--surface`, `--surface-2`, `--surface-3`, `--rail-bg`, `--card-bg` (may be a gradient or layered images), `--card-head` (the card heading band's colour; optional, and checked like the colours above), `--card-head-bg` (the band's background layers, which may draw a gradient or picture over `var(--card-head)`), `--code-bg` |
| Text | `--text`, `--text-dim`, `--text-faint`, `--rail-ink` (rail icons, derived from `--text-dim` so they read on the rail), `--title-color`, `--code-text`, `--card-title-ink`, `--card-head-ink`, `--card-head-link` (a card's title, secondary text and buttons, and links on its heading band; derived from `--card-head` when that is set), `--kicker-ink` (the line above a page title; `--text-faint` by default) |
| Lines | `--border`, `--border-soft` |
| Accent | `--accent`, `--accent-dim`, `--accent-on` (text on an accent fill), `--rail-accent` (the accent on the icon rail, derived so it stands out from the rail), `--accent-2`, `--accent-3` (decorative, drawings only) |
| Status | `--warn`, `--link-missing`, `--danger`, `--success`, `--info`, `--special`, `--secret` (each optional; set in `:root`, the theme's starts from it) |
| Syntax | `--syntax-command`, `--syntax-function`, `--syntax-substitution`, `--syntax-dbref`, `--syntax-reference`, `--syntax-at-command`, `--syntax-danger` (softcode); `--syntax-string`, `--syntax-link`, `--syntax-heading`, `--syntax-emphasis` (help) |
| Shape | `--radius`, `--radius-lg`, `--radius-card`, `--radius-row`, `--card-border-style`, `--card-border-width`, `--card-shadow`, `--elev-1` (a lifted card's shadow), `--shadow`, `--button-fill`, `--button-ink`, `--button-shadow` (primary filled buttons' background, words and edge) |
| Type | `--font-ui`, `--font-display`, `--font-mono`, `--font-kicker` (the small uppercase labels), `--kicker-tracking`, `--font-title-weight`, `--title-transform`, `--title-tracking`, `--title-style` |
| Decoration | `--page-backdrop` (layers over the page, under everything), `--rail-fill` and `--rail-glass`, `--topbar-fill`, `--topbar-glass` and `--topbar-edge`, `--sidebar-fill` and `--sidebar-edge` (layers over the rail, the phone top bar and the phone sidebar, their backdrop-filter and their rule), `--card-frame` (a border-image framing every card), `--page-emblem` and `--page-emblem-room` (a picture at the right of page titles, left out on phones, and the room kept for it), `--divider` and `--divider-width` (a border-image along dividers and the rules in wiki pages and help, such as `linear-gradient(...) 100% 0 0` for a gradient across the rule's thickness, and how thick), `--texture`, `--texture-size`, `--texture-opacity`, `--texture-mask-<colour>` and `--texture-ink-<colour>` (colour: `text`, `accent`, `accent-2`, `accent-3`, `border`), `--letterbox-h` and `--letterbox-bg` (bars across the top and bottom of the window right of the rail that stay put while the page scrolls, under the section sidebar, and the background layers drawn in them; wide screens only), `--pagebar-bg` and `--pagebar-glass` (the section sidebar's background and the backdrop-filter behind it), `--card-marks`, `--hero-marks` (over the Home hero), `--card-mask-<colour>` and `--card-ink-<colour>` (also `grain`), `--logo-inner` (the SharpMUSH mark's inner strokes), `--ornament-before`, `--ornament-after`, `--title-underline`, `--title-underline-height`, `--title-underline-pad`, `--title-shadow`, `--image-filter` |

`ThemeStylesheet.Variables` is the list the starter is written from.

#### Parts of the portal

| Section | Selector | Reaches |
|---|---|---|
| Shell | `.phosphor-shell` | The whole page behind everything: background and texture |
| Shell | `.phosphor-rail` | The icon rail on the far left |
| Shell | `.phosphor-sidebar` | The main navigation sidebar |
| Shell | `.phosphor-topbar` | The bar along the top |
| Shell | `.phosphor-pagebar` | A section's own sidebar (Wiki, Settings, Admin...) |
| Shell | `.phosphor-main` | The page area |
| Shell | `.phosphor-bottomnav` | The tabs along the bottom on a phone |
| Cards | `.kit-card.kit-card`, `.kit-card-head.kit-card-head`, `.kit-card-title.kit-card-title` | Every card, its header row and title |
| Cards | `.kit-link-card.kit-link-card` | The linked cards on overview pages |
| Page headers | `.kit-page-head.kit-page-head`, `.kit-page-kicker.kit-page-kicker`, `.kit-page-title.kit-page-title`, `.kit-page-desc.kit-page-desc` | A page's header, the line above its title, the title, the line under it |
| Content | `.wiki-content`, `.mush-help-md` | Rendered wiki pages and help |
| Controls | `.mud-button-root`, `.mud-input`, `.mud-chip`, `.mud-table` | Buttons, fields, chips, tables (MudBlazor) |

`ThemeStylesheet.Hooks` is the list; a test fails if one stops naming a class the portal renders.

#### What saving refuses

The stylesheet is written into the page for every visitor, so `ThemeStylesheet.Validate` refuses, after reading CSS
escapes (a disguised `\75 rl(` is `url(`):

- `<` anywhere, even in a string (write it as `%3C` inside a `data:` URL);
- `@import`, `@charset`, `@namespace`;
- a `url()` that is not a path on this site (`/uploads/paper.png`), a fragment (`#grain`), or a
  `data:image/png|jpeg|gif|webp|avif|svg+xml` URL: nothing loads from another site, so no visitor's address is
  handed to one;
- `image-set()` and `src()` (use `url()`), `expression()`, `javascript:` and `vbscript:` URLs, `behavior`,
  `-moz-binding`;
- braces that do not balance, a comment that is not closed, and more than 64 KiB.

A colour token (one of the theme's colours, `--card-head` or a status colour) set anywhere but a plain `:root` rule,
or to anything but a `#rrggbb` or `#rgb` colour, saves, with a warning under the stylesheet: the contrast report
cannot read it, so the page wears that colour while the report checks the theme's own. A status colour set on `body`
gets no warning; packages use that to keep their own.

## Themes from packages

A theme package (`kind: theme`, see `examples/packages/README.md`) installs its themes from Admin → Packages, like
any package, and every open portal tab lists them without a reload. In the Themes editor they carry a **Package**
tag, and the editor says which package and version installed one. They are read-only, as a built-in theme is:
**Duplicate** makes a copy of the game's own to change. A new version of the package replaces them; uninstalling it
removes them, and is refused while one is the game's default. Characters who chose a theme that is removed see the
game's default.

## Writing portal CSS

Component CSS never writes a colour of its own: a hex colour or `rgb()` there stays the same on every theme, and
reads as dark text on a light theme's surface or the reverse. Use the variables above. A tint is
`color-mix(in srgb, var(--danger) 12%, transparent)`; a dark wash under text over a picture is
`rgba(var(--scrim-ink), 0.6)`; a raised menu's shadow is `var(--shadow-pop)`. Pure black and white shades for depth
are fine, as is a fallback inside `var()`. `ThemeVariableTests.NoComponentStylesheetWritesAColourOfItsOwn` enforces
this; a new colour belongs in `tokens.css` and, when it must follow the theme, in `ThemeResolver.Derive`.

Sizes are the same: every `font-size` (and the size in a `font` shorthand), `padding` and `gap` is a step of the
type or space scale in `tokens.css`, never a length of its own (`SizeTokenTests` enforces this, in stylesheets and
in `style` attributes). A size relative to the text around it (`em`, `%`) is allowed.

| Type step | Size | For |
|---|---|---|
| `--text-xs` | 11px | Badges, kickers, mono labels |
| `--text-sm` | 13px | Meta text: dates, counts, the line under a title |
| `--text-base` | 15px | Body text, rows, buttons |
| `--text-md` | 17px | A card or section title |
| `--text-lg` | 20px | A panel heading |
| `--text-xl` | 24px | A page title |
| `--text-2xl` | 32px | A hero title |
| `--text-3xl` | 44px | A display figure |

The space scale is `--space-1` (2px) to `--space-8` (48px): 2, 4, 8, 12, 16, 24, 32 and 48px. The terminal keeps
its own `--text-terminal`, since the terminal fits its columns around it. The sizes are rem, so a reader's browser
font size scales the whole portal.

Motion is the same: a transition or animation names what changes and takes one of the pairs in `tokens.css`, never
a time or curve of its own (`MotionTokenTests` enforces this).

| Pair | For |
|---|---|
| `--motion-fade` | Colour, background, border, opacity, filter, shadow |
| `--motion-enter` | Something moving or growing into view |
| `--motion-move` | Something moving or resizing in place (a panel's width, a sliding track) |
| `--motion-exit` | Something leaving; shorter than it took to arrive |
| `--motion-spring` | A turn or a switch's thumb: it starts from rest and overshoots a little, so not something arriving or a panel pinned to an edge |
| `--motion-sweep` | One pass of a loading placeholder's sheen |

`transition: background var(--motion-fade), transform var(--motion-enter);`

Under reduced motion `globals.css` sets `--duration-enter`, `--duration-exit`, `--duration-spring` and
`--duration-sweep` to zero, so nothing moves; colour changes still fade, since they move nothing. A loop (`infinite`) keeps its own timing; one
that only decorates, like the unread pulse, stops under reduced motion with a rule of its own. Script that scrolls checks `(prefers-reduced-motion: reduce)` before asking for
`behavior: 'smooth'`.

While something loads, a page holds its place with a placeholder of the same size, so the content arrives without
moving the page: `SkeletonRows` for a list or table (rows of the height that arrives), `SkeletonLines` for text,
`SkeletonCard` for a card, or the `kit-skeleton` class on a block sized like what it stands for. They are tinted
`--skeleton`, fade in only after `--delay-skeleton` (a quicker answer shows none), and are crossed by a
`--skeleton-sheen` once per `--motion-sweep`, three times, so the movement ends within five seconds (WCAG 2.2.2);
under reduced motion they stand still. The shapes are `aria-hidden`; a visually hidden "Loading..." stands in for them,
not a live region.
A progress bar is for an action the visitor started, not for a page loading.

The Monaco editor paints with its own dark theme whatever the portal's, so its frame reads `--editor-bg`, which no
theme derives.
