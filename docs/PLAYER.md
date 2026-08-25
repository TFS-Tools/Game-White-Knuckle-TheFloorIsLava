# Player Guide

## What the mod does

- **Lava** appears on upward-facing floors (not handholds or climb walls).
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

Stand on glowing lava patches. Damage hits **heat resistance first**. When heat is gone, lava damages your **real health** (hearts).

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
| `MaxZones` | lower if climbs stall |

## Config

Edit `BepInEx/config/com.thefloorislava.whiteknuckle.cfg` with the game **closed**, then restart.

### Balance

| Key | What it does |
|-----|----------------|
| `MaxHealth` | Maximum heat resistance (lava buffer before player HP) |
| `LavaDamagePerSecond` | Damage per second on hot lava (heat first, then HP) |
| `HealthRegenPerSecond` | Heat resistance regen per second after delay |
| `HealthRegenDelay` | Seconds without lava damage before HP regen |
| `GripRegenPerSecond` | Hand stamina regen per second on lava |

### Lava visuals and placement

| Key | What it does |
|-----|----------------|
| `ShowVisuals` | Show or hide lava meshes |
| `VisualScale` | Patch size multiplier |
| `DensityMin` | How much floor is bare vs covered (0 = full, 1 = almost none) |
| `MaxTiltDegrees` | Max floor slope that still gets lava |
| `TouchDistance` | Horizontal leniency for standing on lava |
| `Spacing` | Distance between zone centers |
| `MaxZones` | Max lava zones at once |
| `WorldScanInterval` | Seconds between geometry scans |

### Fanning

| Key | What it does |
|-----|----------------|
| `Enabled` | Turn fanning on/off |
| `ActivationCycles` | Warmup cycles before cooling |
| `CoolPerCycleSingleHand` / `CoolPerCycleBothHands` | Heat removed per cycle |
| `SpotRadius` | Radius of a cooled spot |
| `HeatRecoveryDelay` / `HeatRecoveryTime` | When and how fast spots reheat |

### Debug

| Key | What it does |
|-----|----------------|
| `LogStatus` | Write lava/fan state to `BepInEx/LogOutput.log` every second |

## Easter egg hint

> *Bow to the glow. Grip the rail with both hands as if your life depended on it — hold steady.*

## Screenshots

![Lava on the floor](screenshots/01.png)
![Extra health bar](screenshots/02.png)
![Fanning a cooled spot](screenshots/03.png)
