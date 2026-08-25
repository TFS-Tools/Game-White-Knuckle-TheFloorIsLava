# Developer Guide

## Project layout

```
TheFloorIsLava/          Canonical C# source (build here)
tools/ApiDump/           Cecil tool to inspect Assembly-CSharp.dll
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
  Plugin --> HealthPool
  Plugin --> HealthBar
  Plugin --> LavaField
  Plugin --> Grip
  Plugin --> FanningSystem
  Plugin --> EasterEgg
  Patches --> ModState
  Plugin --> ModState
  GameRefs --> ENT_Player
  LavaField --> LavaZone
  LavaField --> LevelGeom
```

| File | Role |
|------|------|
| `Plugin.cs` | Run lifecycle, damage tick, subsystem orchestration |
| `Config.cs` | BepInEx config bindings |
| `Patches.cs` | Harmony hooks: spawn, room load, grip blocks, scoring off |
| `GameRefs.cs` | Reflection over player, hands, grip, kill, run flags |
| `HeatResistance.cs` | Mod heat buffer (absorbs lava before player HP) |
| `HealthBar.cs` | Hearts (vanilla HP) + heat resistance bar |
| `Grip.cs` | Infinite stamina on lava + grip regen |
| `ModState.cs` | `RunActive` and `OnLavaZone` flags for patches |
| `FanningSystem.cs` | Fan cycles, cooling spots, gust VFX |
| `EasterEgg.cs` | Gesture + 3D dropped HP bar |
| `Lava/LavaField.cs` | Zone grid, world scan, merged meshes, contact test |
| `Lava/LavaZone.cs` | Single zone marker |
| `Lava/LevelGeom.cs` | Floor collider classification |

## Harmony patches

| Target | Effect |
|--------|--------|
| `ENT_Player.Start` | Start mod run on player spawn |
| `HandholdManager.LoadHandholds` | Force lava rescan on room load |
| `CL_GameManager.ChangeState` | Stop run on die/win |
| `ENT_Player.DamageGripStrength` | Blocked while `OnLavaZone` |
| `ENT_Player.HandStamina` | Blocked while `OnLavaZone` |
| `ENT_Player.Hand.DamageGripStrength` | Blocked while `OnLavaZone` |
| `ENT_Player.Hand.MinGripStrength` | Blocked while `OnLavaZone` |

## Reflection API (White Knuckle)

Verified against the July 2026 `Assembly-CSharp.dll` (The Nest era):

| Symbol | Usage |
|--------|-------|
| `ENT_Player.hands` | Hand array for grip read/write |
| `ENT_Player.Hand.gripStrength` | Per-hand stamina |
| `ENT_Player.infiniteStamina` | Toggled on lava entry |
| `ENT_Player.isGrounded` | Feet / vertical check helper |
| `ENT_Player.Kill(string)` | Death at 0 mod HP |
| `CL_GameManager.runHasEnded` | Run stop detection |
| `HandholdManager.LoadHandholds` | Room-load hook |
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

1. Bump version in `Plugin.cs`, `release/manifest.json`, `release/VERSION.txt`.
2. Add a matching section at the top of `CHANGELOG.md`.
3. `dotnet build -c Release`
4. Copy DLL and config into `release/` per `release/THUNDERSTORE.md`.
5. Dependency: `BepInEx-BepInExPack-5.4.2305` (BepInEx 5.4.23.5).
