# HybridCoop art

These five RGBA PNGs are the original outputs of the built-in ImageGen tool. They are source artwork for the mod.

| Asset | Intended use |
| --- | --- |
| [Three Prongs](Skins/three-prongs.png) | Compact mask with a small central prong |
| [Broken Tine](Skins/broken-tine.png) | Asymmetric mask with one hooked horn and a fracture |
| [Wide Horns](Skins/wide-horns.png) | Low mask with broad, blunt horizontal horns |
| [Carry Puff](Effects/carry-puff.png) | One mist sprite for mounting and dismounting, anchored at the junction of the two strokes |
| [Boss Summon](Effects/boss-summon.png) | One arrival sprite centered on the arriving player, with a transparent opening |

The mask PNGs are the single-angle source artwork. The in-game skins adapt their silhouettes with [EasyHKMP's frame-by-frame renderer](../../HKMP/Game/Client/Skin/Design/AbyssMaskDesigns.cs), which handles facing and head tilt. The two effect PNGs are concept references only. [SoulFlare](../Core/SoulFlare.cs) now draws the invitation, transfer, heartbeat and burst. [SummonLight](../Core/SummonLight.cs) draws the boss gate and moves temporary renderers for ascent and descent.

## ImageGen prompts

For each mask, the base prompt was:

> Use case: stylized-concept. Asset type: production 2D side-scroller head-only skin artwork, one isolated game sprite. Original dark subterranean insect-fantasy design. Show the full mask at a three-quarter turn, facing slightly left, from a level camera. Draw big clean contours that hold up at 40 pixels. Crisp inked dark outline, lightly weathered matte ivory ceramic, cool gray underside, two angular ink-black eye openings placed low, flat readable lighting. Simple single shape, transparent negative space. Crop to a square composition, center it, leave generous transparent border and give the chin a clean silhouette for attachment. True alpha transparency outside the sprite; no checkerboard, cloth, body, neck, prop, floor, cast shadow, background, text, logo, or watermark. Design a fresh mask silhouette and face from scratch.

- **Three Prongs** — Compact triangular face with a low flat chin and three short solid prongs. An especially small blunt central tine, two outer tines flared slightly outward and separated by deep open gaps. Add a subtle diagonal scratch near one cheek.
- **Broken Tine** — Off-center skewed, gently squared asymmetric ceramic shell. Its defining silhouette is a single tall hooked prong swept back on one side, with a blunt broken stump and a small angular chip on the other. Two eye holes form narrow unequal wedges. Keep fracture detail minimal.
- **Wide Horns** — Broad flattened angular shell tapering to a stub chin, with low horns that extend nearly horizontally left and right like flared swept fins. Make each tip blunt and curve the silhouette slightly down, emphasizing width, never height. Two narrow charcoal teardrop apertures. Texture only a hint of cool ivory ceramic.

For each effect, the base prompt was:

> Use case: stylized-concept. Asset type: single in-world 2D game VFX sprite for a hand-inked dark subterranean side scroller. True RGBA transparency in the background, negative space and between strokes. No background color or checkerboard, letters, logos, UI, figures, ground, shadows, or rendered environmental lighting. One isolated composition centered with generous transparent padding. High clarity at game scale.

- **Carry Puff** — A very small friendly handoff accent for one player lifting or setting down another: two brief upward-curving mist commas start at a shared center and spread apart. Add four tiny opal motes with generous spacing. Muted pale lavender and one near-white inner edge, translucent wisps, limited coverage. An open rounded silhouette whose empty center allows a player to stay clearly visible. Draw one static sprite usable as a short fade and scale animation in either direction.
- **Boss Summon** — A brief materialization accent for an ally arriving at a boss entrance: a tall incomplete vertical rift of four separate curved hand-inked pale edges with 6 sparse violet-ink fragments drawing inward. Cool ghost white and restrained periwinkle. A wide open transparent center that will show the arriving player. Interior mist limited to near the arcs. At a glance it reads like a quiet arrival, with clean edges and little bloom. One static sprite that can briefly expand and fade.
