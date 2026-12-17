# The Floor Is Lava

BepInEx mod for [White Knuckle](https://store.steampowered.com/app/3195790/White_Knuckle/) — every floor, ledge and beam top becomes lava. Hearts show your real HP, a heat bar absorbs lava first, grip regenerates on heat, and you can fan lava to cool safe spots.

**Current version:** 2.0.0 (tested on the December 2026 game build, Unity 6000.3)

## Requirements

- White Knuckle (Steam)
- [BepInEx 5](https://docs.bepinex.dev/) in your game folder

![Preview](docs/media/preview.gif)

[Preview video](docs/media/preview.mp4) · [Screenshots](docs/media/)

## Install

The easy way: install it from [Thunderstore](https://thunderstore.io/c/white-knuckle/) with a mod manager.

Manual:

1. Install BepInEx 5 x64 into your White Knuckle folder and run the game once.
2. Copy `release/TheFloorIsLava.dll` to `BepInEx/plugins/TheFloorIsLava.dll`, and `TheFloorIsLava/Textures/Lava/01_seamless_magma.png` to `BepInEx/plugins/TheFloorIsLava/Textures/`.
3. Start a run. Config is created at `BepInEx/config/com.thefloorislava.whiteknuckle.cfg`.

Remove old `SpikeBalanceMod.dll` from `BepInEx/plugins/` if present.

## What you get

- **Lava on all walkable surfaces** in every region, built from the real level geometry, with height noise and long overflow curtains that run down the outside of edges. Small ledges and decor machines stay clear. You burn only where you see lava.
- **Hearts + heat bar** — vanilla HP on top, lava heat resistance underneath.
- **Grip on lava** — stamina does not drain from heat and slowly refills while you stand on it.
- **Fanning** — look down and click grab three times on lava to cool a spot under you.
- **Main-menu lava** on the nest backdrop.
- An optional easter egg (see player guide).

## Docs

- [Changelog](CHANGELOG.md) — version history
- [Player guide](docs/PLAYER.md) — how to play, fanning, config, performance
- [Developer guide](docs/DEVELOPER.md) — build, architecture, releasing

## Disclaimer

Unofficial fan mod. Not affiliated with White Knuckle's developers. Use at your own risk.
