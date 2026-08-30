# Developer Guide

## Project layout

```
TheFloorIsLava/          Canonical C# source (build here)
  Lava/                  Overlay bake, materials, drips, autotest
tools/ApiDump/           Cecil tool to inspect Assembly-CSharp.dll
tools/                   score_coverage.py, autotest helpers
release/                 Shipped DLL, config template, Thunderstore assets
docs/                    Player and developer documentation
```

## Build

### Prerequisites

- .NET SDK
- White Knuckle with BepInEx installed locally
- Copy `Directory.Build.props.user.example` to `Directory.Build.props.user` and set `GameRoot` to your install path

Default dev path on this machine:

```
C:\Users\TFS\Documents\projects\White Knuckle
```

The newest game files were copied from Steam into that folder. BepInEx 5.4.23.5 lives there only — **do not install BepInEx into the Steam directory**.

### Compile and deploy

```powershell
cd TheFloorIsLava
dotnet build TheFloorIsLava.csproj -c Release
```

The post-build step copies `TheFloorIsLava.dll` to `$(GameRoot)\BepInEx\plugins\`.

## Architecture

```mermaid
flowchart TB
  Plugin --> HeatResistance
  Plugin --> HealthBar
  Plugin --> LavaField
  Plugin --> Grip
  Plugin --> FanningSystem
  Plugin --> EasterEgg
  Plugin --> MainMenuDecorator
  Plugin --> LipTune
  Plugin --> AutoRunner
  Patches --> ModState
  Plugin --> ModState
  GameRefs --> ENT_Player
  LavaField --> LavaOverlayBuilder
  LavaField --> LevelGeom
  LavaOverlayBuilder --> LavaOverlayMesh
  LavaOverlayBuilder --> LavaSurfaceProject
  LavaField --> LavaMaterials
```

| File | Role |
|------|------|
| `Plugin.cs` | Run lifecycle, damage tick, subsystem orchestration |
| `Config.cs` | BepInEx config bindings |
| `Patches.cs` | Harmony hooks: spawn, level activate, grip blocks |
| `GameRefs.cs` | Reflection over player, hands, grip, kill, run flags |
| `HeatResistance.cs` | Mod heat buffer (absorbs lava before player HP) |
| `HealthBar.cs` | Hearts (vanilla HP) + heat resistance bar |
| `Grip.cs` | Infinite stamina on lava + grip regen |
| `ModState.cs` | `RunActive` / on-lava flags for patches |
| `FanningSystem.cs` | Fan cycles, cooling spots, gust VFX |
| `EasterEgg.cs` | Gesture + 3D dropped HP bar / Mass banisher |
| `MainMenuDecorator.cs` | Nest/menu lava overlays |
| `RunTrace.cs` | Optional bake diagnostic log file |
| `Lava/LavaField.cs` | Overlay roots, queue/retry bake, feet-ray contact |
| `Lava/LavaOverlayBuilder.cs` | Per-level classify + mesh bake |
| `Lava/LavaSurfaceProject.cs` | Deck rays, morph, drip skirts |
| `Lava/LavaMaterials.cs` / `LavaField.LavaTexture.cs` | Magma materials and albedo |
| `Lava/LevelGeom.cs` | Floor collider classification helpers |
| `Lava/AutoRunner.cs` / `CoverageProbe.cs` | AutoTest / coverage scoring |
| `Lava/LipTune.cs` | Live numpad lip/drip tuning |

Contact test: a single downward ray from the player's feet against baked overlay colliders (no zone grid).

## Harmony patches

| Target | Effect |
|--------|--------|
| `ENT_Player.Start` | Start mod run on player spawn |
| Level activate / handhold load hooks | Queue overlay bake when rooms cook |
| `CL_GameManager.ChangeState` | Stop run on die/win |
| Grip / hand stamina methods | Blocked while on lava |

## Reflection API (White Knuckle)

Verified against the July 2026 `Assembly-CSharp.dll` (The Nest era):

| Symbol | Usage |
|--------|-------|
| `ENT_Player.hands` | Hand array for grip read/write |
| `ENT_Player.Hand.gripStrength` | Per-hand stamina |
| `ENT_Player.infiniteStamina` | Toggled on lava entry |
| `ENT_Player.isGrounded` | Feet / vertical check helper |
| `ENT_Player.Kill(string)` | Death at 0 player HP |
| `CL_GameManager.runHasEnded` | Run stop detection |
| `WorldLoader` / `M_Level` | Level activate + overlay host |
| `CL_Prop` | Easter-egg grabbable clone template |

Level floors: static or kinematic non-trigger colliders, not under `CL_Handhold`.

## ApiDump tool

Inspect game types after a White Knuckle update:

```powershell
dotnet run --project tools/ApiDump/ApiDump.csproj -- "C:\path\to\White Knuckle_Data\Managed"
```

Subcommands: `hand`, `prop`, `nest`, `probe`, `grab`, `body`, `findtype`.

## BepInEx settings

`BepInEx/config/BepInEx.cfg`:

```
HideManagerGameObject = true
```

Required for White Knuckle plugin loading.

## Release

1. Bump version in `Plugin.cs`, `release/manifest.json`, `release/VERSION.txt`, and Thunderstore staging `manifest.json`.
2. Add a matching section at the top of `CHANGELOG.md`.
3. `dotnet build -c Release`
4. Copy DLL and config into `release/` per `release/THUNDERSTORE.md`.
5. Dependency: `BepInEx-BepInExPack-5.4.2305` (BepInEx 5.4.23.5).
6. Tag and publish a GitHub Release with notes from the changelog.
