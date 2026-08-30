# The Floor Is Lava

BepInEx mod for [White Knuckle](https://store.steampowered.com/app/3195790/White_Knuckle/) — upward floors become lava. Hearts show your real HP, a heat bar absorbs lava first, grip regenerates on heat, and you can fan lava to cool safe spots.

**Current version:** 1.29.13

## Requirements

- White Knuckle (Steam)
- [BepInEx 5](https://docs.bepinex.dev/) in your game folder

## Install

1. Install BepInEx 5 x64 into your White Knuckle folder and run the game once.
2. Copy `release/TheFloorIsLava.dll` to `BepInEx/plugins/TheFloorIsLava.dll`.
3. Start a run. Config is created at `BepInEx/config/com.thefloorislava.whiteknuckle.cfg`.

Remove old `SpikeBalanceMod.dll` from `BepInEx/plugins/` if present.

## What you get

- **Lava overlays** on walkable floors (baked per loaded level; damage via a feet ray).
- **Hearts + heat bar** — vanilla HP on top, lava heat resistance underneath.
- **Grip on lava** — stamina does not drain from heat and slowly refills while you stand on it.
- **Fanning** — press/release grab on lava to cool a spot under you.
- **Main-menu lava** on the nest backdrop.
- Optional **Mass** banisher easter egg and drip/lip visuals (see player guide).

## Docs

- [Changelog](CHANGELOG.md) — version history
- [Player guide](docs/PLAYER.md) — how to play, fanning, config, performance
- [Developer guide](docs/DEVELOPER.md) — build, architecture, releasing

## Disclaimer

Unofficial fan mod. Not affiliated with White Knuckle's developers. Use at your own risk.
