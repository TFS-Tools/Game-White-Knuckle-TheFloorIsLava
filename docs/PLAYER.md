# Player Guide

## What the mod does

- **Lava** covers the surfaces you can stand on: floors, catwalks, beam and pipe tops, platforms, ramps. It uses the real level geometry, so it works in all regions (Silos, Pipeworks, Habitation, Abyss, Nest, Core, Chimney and new ones). The surface has bumps, and the texture flows in two layers.
- **Lava curtains** overflow the edges where a surface drops off. They glow like the surface. Where the spill is weak they are about 0.6 m long; where it is strong they hang down in long sheets (about 2 m, some tongues up to 8 m). They also hang from beams and walkways with railings. They follow the side face below the edge, or hang free under an overhang, and stop above a floor below.
- **No lava** on walls, handholds, gameplay props, very small or narrow ledges (sills, rails, small boxes), decor machines (vending machines, computer racks) and surfaces with no room for a player above them.
- **Hearts (top row)** — Minecraft-style display of your **real in-game health** (steam, creatures, fall damage, projectiles, everything).
- **Heat bar (bottom row)** — heat resistance that **absorbs lava damage first**. When depleted, lava burns your actual health.
- **Grip on lava** — hand stamina does not drain from lava contact and slowly refills while you stand on heat.
- **Fanning** — on lava, look at your feet and click grab three times to cool the spot under you for a few seconds.

## How to play

### Starting a run

When a campaign run begins, two HUD elements appear at the bottom center:

1. **Hearts** — your vanilla player health (updates from all damage sources).
2. **Heat bar** — mod heat resistance; drains on lava before your hearts take damage.

### Lava damage

Stand on glowing lava. Only the lava itself burns: a surface with no lava on it does not. Damage hits **heat resistance first**: the heat bar empties. When the heat bar is empty, lava damages your **real health** (hearts) once each second.

Heat does not build while you hang from a handhold.

Leave lava or cool a spot to start regenerating heat after a short delay (`HealthRegenDelay`).

At **0 player health**, the run ends through the normal death flow.

### Fanning (cool spots)

While you stand on lava:

1. Look down at your feet.
2. Click grab (LMB or RMB) three times within about 1.5 seconds.
3. This costs about 22% of one hand's grip and makes a cool spot under you.
4. On the cool spot, lava does not heat you. The spot stays cool for about 4.5 seconds, then shrinks and goes away.

### Performance tips

Lava is built a little at a time when a level loads. On lower-end PCs, change these settings:

| Setting | Suggestion |
|---------|------------|
| `LavaDrawDistance` | `60` |
| `BakeBudgetMs` | `1.5` (slower build, smaller frame spikes) |
| `CurtainLength` | `0` (no curtains) |
| `HeightNoise` | `0` (flat lava, fewer triangles) |
| `ShowVisuals` | `false` if you only want the damage |

## Config

Edit `BepInEx/config/com.thefloorislava.whiteknuckle.cfg` with the game **closed**, then restart.

### Balance

| Key | What it does |
|-----|----------------|
| `MaxHealth` | Maximum heat resistance (lava buffer before player HP) |
| `LavaDamagePerSecond` | Damage per second on hot lava (heat first, then HP) |
| `HealthRegenPerSecond` | Heat resistance regen per second after delay |
| `HealthRegenDelay` | Seconds without lava damage before heat regen |
| `GripRegenPerSecond` | Hand stamina regen per second on lava |

### Lava

| Key | What it does |
|-----|----------------|
| `ShowVisuals` | Show or hide the lava (damage stays on) |
| `MaxTiltDegrees` | Surfaces tilted less than this from flat get lava |
| `LavaTranslucency` | See-through amount (0 = opaque) |
| `TextureWorldScale` | Meters per lava texture tile (higher = larger pattern) |
| `SurfaceLift` | Height of the lava above the floor (raise it if you see flicker) |
| `HeightNoise` | Height of the bumps on the lava surface (0 = flat) |
| `CurtainLength` | Typical length of the overflow curtains (default 2 m; weak spills 0.3×, tongues up to 4×; 0 = off) |
| `MinPieceArea` | Surfaces smaller than this (m²) get no lava, unless they are long like a beam |
| `MinPieceWidth` | Surfaces narrower than this (m) get no lava |
| `ContactTolerance` | How close your feet must be to the lava to burn |
| `StartSafeRadius` | No lava this close to the run start point |
| `LavaDrawDistance` | Lava farther away than this is hidden |
| `BakeBudgetMs` | Time per frame used to build lava for new levels |

### Fanning

| Key | What it does |
|-----|----------------|
| `Enabled` | Turn fanning on or off |
| `SpotRadius` | Size of a cool spot |
| `SpotMergeRadius` | A new spot this close to an old one refreshes the old one |
| `SpotMaxCount` | Most cool spots at one time |
| `SpotLookupPadding` / `SpotLookupMergeFactor` | How near a spot you must stand to be on it |

### Debug / autotest (advanced)

| Key | What it does |
|-----|----------------|
| `LogStatus` | Write a status line to the BepInEx log every second |
| `RunTrace` | Write level hooks and bakes to `BepInEx/TheFloorIsLava-runtrace.txt` |
| `AutoScore` | After each level bake, measure lava coverage (`BepInEx/TheFloorIsLava-autoscore*`) |
| `AutoTest` / `AutoTestModes` / `AutoTestLevels` | Automated test run (developer use, see the developer guide) |

Old keys from older versions (for example `MaxZones`, `EdgeDripLength`, `ActivationCycles`, the `[LavaLips]` section) have no effect. You can delete them, or delete the config file to get a clean one.

## Troubleshooting

- **No lava right after a level loads:** lava is built over a few frames. Wait one or two seconds. The log shows a `Lava: '<level>' skins=…` line when a level is done.
- **Invisible lava:** make sure `ShowVisuals` is true, then restart the game.
- **Flicker on floors:** raise `SurfaceLift` to `0.04`.
- **Lava on something that should be safe:** raise `MinPieceArea` or `MinPieceWidth`, or report the level name from the log line.
- **No heat damage for the rest of a run:** you found the easter egg (look straight down, crouch, and hold both grab buttons while you stand). It turns lava damage off for that run on purpose.

## Known limits

- Water, acid and poison pools get no lava. They are hazards already.
- A floor that has a collider but no visible upward surface gets no lava, so you do not burn there. Examples: the outside of the long concrete tunnel at the Silos start, and some invisible navigation floors in the Nest.
- Endless Abyss did not start in the automated test on the December 2026 game build. The game's own level generator stopped with an error (`M_Region.GetLevels`). The mod was not tested there.
