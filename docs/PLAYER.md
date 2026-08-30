# Player Guide

## What the mod does

- **Lava** appears on upward-facing floors (not handholds or climb walls), baked as per-level mesh overlays.
- **Hearts (top row)** — Minecraft-style display of your **real in-game health** (steam, creatures, fall damage, projectiles, everything).
- **Heat bar (bottom row)** — heat resistance that **absorbs lava damage first**. When depleted, lava burns your actual health.
- **Grip on lava** — hand stamina does not drain from lava contact and slowly refills while you stand on heat.
- **Fanning** — press and release grab on lava to cool a floor spot and reduce or stop damage there.

## How to play

### Starting a run

When a campaign run begins, two HUD elements appear at the bottom center:

1. **Hearts** — your vanilla player health (updates from all damage sources).
2. **Heat bar** — mod heat resistance; drains on lava before your hearts take damage.

### Lava damage

Stand on glowing lava. Damage hits **heat resistance first**. When heat is gone, lava damages your **real health** (hearts).

Leave lava or cool a spot to start regenerating heat after a short delay (`HealthRegenDelay`).

At **0 player health**, the run ends through the normal death flow.

### Fanning (cool spots)

While standing on lava:

1. Press and release grab (LMB / RMB) in a fan motion.
2. The first `ActivationCycles` (default **2**) are warmup only.
3. After warmup, each cycle costs grip and cools a fixed spot under you.
4. On a cooled spot, damage is reduced or stops.
5. Spots reheat after you stop fanning.

**Both hands:** Fan left and right within the sync window for faster cooling and lower grip cost per hand.

### Performance tips

Lower-end PCs can raise these in config:

| Setting | Suggestion |
|---------|------------|
| `RenderDistance` | `25` |
| `SurfaceGridStep` | `0.6` |
| `LODUpdateInterval` | `1.0` |
| `ShowVisuals` | `false` if you only want damage logic |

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

### Lava visuals

| Key | What it does |
|-----|----------------|
| `ShowVisuals` | Show or hide lava meshes |
| `LavaTranslucency` | See-through amount (0 = opaque, higher = more transparent) |
| `TextureWorldScale` | Meters per full texture tile (higher = larger pattern) |
| `MaxTiltDegrees` | Max floor slope that still gets lava |
| `TouchDistance` | Horizontal leniency for standing on lava |
| `LavaDrips` | Enable baked drip / hang skirts on pool rims |
| `RenderDistance` | How far overlays stay visible |
| `SurfaceGridStep` | Bake sample density (smaller = denser, costlier) |

### Fanning

| Key | What it does |
|-----|----------------|
| `FanningEnabled` | Turn fanning on or off |
| `ActivationCycles` | Warmup cycles before cooling starts |
| `CoolPerCycleSingle` / `CoolPerCycleBoth` | Cool amount per fan cycle |
| `SpotRadius` | Size of a cooled spot |
| `HeatRecoveryDelay` / `HeatRecoveryTime` | How long spots stay cool |

### Debug / autotest (advanced)

| Key | What it does |
|-----|----------------|
| `RunTrace` | Write bake diagnostics to `BepInEx/TheFloorIsLava-runtrace.txt` |
| `ColorizeSurfaces` | Tint classified surfaces for coverage debugging |
| `AutoScore` / `AutoTest` | Automated coverage scoring (dev use) |
| `TuneHotkeys` | Numpad lip/drip live tuning (hold Alt for HUD) |

Legacy keys such as `MaxZones` / `WorldScanInterval` may still appear in the config file from older builds; the live path uses per-level overlay baking, not a zone grid.

## Troubleshooting

- **No lava after a room loads:** wait a second for deferred bake; check the log for `Lava overlay:` lines. Enable `RunTrace` if you need detail.
- **Black / invisible lava:** restart so materials and textures reload; confirm `ShowVisuals` is true.
- **Old zone polka-dots:** you are on a pre-1.16 DLL — replace with the current `TheFloorIsLava.dll`.
