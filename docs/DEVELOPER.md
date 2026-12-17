# Developer Guide

## Project layout

```
TheFloorIsLava/          Canonical C# source (build here)
  Lava/                  Lava skins, mesh reader, materials, coverage probe, autotest
tools/ApiDump/           Cecil tool to inspect Assembly-CSharp.dll
tools/                   run_autotest.ps1, run_autotest_all.ps1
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

Copy the newest game files from Steam into that folder after each game update (keep its `BepInEx`, `winhttp.dll` and `doorstop_config.ini`). BepInEx 5.4.23.5 lives there only — **do not install BepInEx into the Steam directory**.

```powershell
robocopy "C:\Program Files (x86)\Steam\steamapps\common\White Knuckle\White Knuckle_Data" "C:\Users\TFS\Documents\projects\White Knuckle\White Knuckle_Data" /MIR /XD "C:\Users\TFS\Documents\projects\White Knuckle\White Knuckle_Data\Mods\Tools"
```

Then copy `White Knuckle.exe`, `UnityPlayer.dll`, `UnityCrashHandler64.exe` and `MonoBleedingEdge\` the same way.

Tested game build: December 2026 Steam build, **Unity 6000.3**, BepInEx 5.4.23.5.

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
  Plugin --> AutoRunner
  Patches --> ModState
  GameRefs --> ENT_Player
  LavaField --> SurfaceFilter
  LavaField --> MeshReader
  LavaField --> LavaPatchBuilder
  LavaPatchBuilder --> LavaPatch
  LavaPatchBuilder --> LavaMaterials
  LavaField --> CoverageProbe
```

| File | Role |
|------|------|
| `Plugin.cs` | Run lifecycle, damage tick, subsystem orchestration |
| `Config.cs` | BepInEx config bindings |
| `Patches.cs` | Harmony hooks: spawn, level activate/destroy, grip blocks |
| `GameRefs.cs` | Reflection over player, hands, grip, kill, run flags |
| `HeatResistance.cs` | Mod heat buffer (absorbs lava before player HP) |
| `HealthBar.cs` | Hearts (vanilla HP) + heat resistance bar |
| `Grip.cs` | Infinite stamina on lava + grip regen |
| `ModState.cs` | `RunActive` / on-lava flags for patches |
| `FanningSystem.cs` | Fan cycles, cooling spots, gust VFX |
| `EasterEgg.cs` / `MassBanisher.cs` | Gesture + dropped HP bar; Mass suppression |
| `MainMenuDecorator.cs` | Lava on the main-menu backdrop |
| `RunTrace.cs` | Optional trace log file |
| `Lava/LavaField.cs` | Level queue, per-frame bake budget, foot contact test |
| `Lava/SurfaceFilter.cs` | Which renderers and colliders are lava-able level geometry |
| `Lava/MeshReader.cs` | Mesh triangles, also from non-readable meshes (GPU readback) |
| `Lava/LavaPatchBuilder.cs` | Builds one lava skin (pieces, height noise, curtains) |
| `Lava/LavaPatch.cs` | Skin component, registry, "is this point on lava" query |
| `Lava/LavaMaterials.cs` / `LavaTexture.cs` | Magma materials (crust, glow, curtain) and texture |
| `Lava/CoverageProbe.cs` / `AutoRunner.cs` | Coverage score and automated test |

### How lava is built

1. `M_Level.OnLevelActivate` (Harmony postfix) queues the level. A level is scanned again at 0.6, 1.5, 3, 6 and 12 s, because objects switch on over time.
2. `SurfaceFilter` keeps enabled `MeshRenderer`s that are not handholds, props, the player, dynamic rigidbodies, LOD1+ or effect/transparent materials, and that overlap a solid collider. **No asset names of a region are used**, so new regions work without code changes.
3. `MeshReader` reads the mesh. Most White Knuckle level meshes are not CPU-readable, so it copies the vertex and index buffers back from the GPU (`Mesh.GetVertexBuffer` + `AsyncGPUReadback` with a callback). Results are cached per mesh.
4. `LavaPatchBuilder` builds the skin:
   - It keeps triangles whose world normal is within `MaxTiltDegrees` of up, and groups them into connected **pieces** (triangles that share a vertex).
   - It drops a piece when it is narrower than `MinPieceWidth` (width = 2 × area / perimeter), or smaller than `MinPieceArea` and shorter than 2.5 m. It also drops a piece when rays up from its largest triangles find less than 1.3 m of headroom, and pieces under 8 m² on decor renderers (the game names them `Prop_…`).
   - It splits each kept piece with **one split level for the whole piece** (edges about 0.6 m), so shared edges split the same way and the raised surface has no cracks. Vertices go up by `SurfaceLift` plus `HeightNoise` × Perlin noise. High points get a darker vertex color, low points a brighter one, so the relief shows on the unlit shader.
   - **Curtains:** on each open edge it makes two physics tests. Solid material just past and under the edge (a wall, a thicker slab) or another object's floor within 12 cm below means no drop-off and no curtain. A railing stands above the edge and does not count. A slow, domain-warped "flow" noise (0..1) decides how much lava spills at each place. The column length is `CurtainLength` × (0.3 + flow × (sheet noise 0.9–2.3 + sparse tongues)), from 0.3× to 4×, and a ray down shortens it above another object's floor (the object's own lower parts, such as an I-beam flange, do not count). Each column (every 0.1 m, 9 vertices) first rolls out over the rim (3–8 cm, more where the flow is strong), then looks for a side face of the same mesh under the edge (ray–triangle test on a grid of steep triangles) and stays in front of it. It does not jump more than 6 cm in under the rim (an I-beam web, a walkway frame). With no face, it hangs down from the last face point with a slow sway. Submesh 3 draws the curtains again with an additive glow material. Before a build, `LavaField` reads the meshes of the solid renderers around and below the object (`CollectNeighbors`). Their faces join the side-face grid. Each column first looks down from the skin edge (`FindDropStart`): when the first face below is the back of a downward face, the start is inside a solid, so it moves out until the drop is free. Each row then checks outward (`InsideMesh`, then physics with back faces on) and moves out in front of the outer face. It fades out over the last 28 % of its length.
   - It puts the skin **as a child of the source renderer**. The skin moves, hides and unloads with the level. Submeshes: 0 crust, 1 curtain, 2 additive glow (same triangles as 0, other scroll direction).
   - `LavaPatch` keeps only the unsplit source triangles for the hit test.
   - **Frame budget:** `Build` is an iterator. It pauses when `BakeBudgetMs` is used up and goes on in the next frame. Level scans also check only a few renderers per frame. Each `LavaField` owns its own builder.
5. Damage: the player must be grounded, a foot ray must hit a solid upward surface, and `LavaPatch.IsLavaAt` must find a skin triangle at that point. What you see is what burns.
6. Materials and the texture are made once in `Plugin.Awake` with the built-in `Particles/Standard Unlit` shader (there is no custom shader, because a custom shader needs a Unity Editor build). The main-menu lava draws them before the first run.

## Harmony patches

| Target | Effect |
|--------|--------|
| `ENT_Player.Start` | Start mod run on player spawn |
| Level activate / handhold load hooks | Queue overlay bake when rooms cook |
| `CL_GameManager.ChangeState` | Stop run on die/win |
| Grip / hand stamina methods | Blocked while on lava |

## Reflection API (White Knuckle)

Verified against the December 2026 `Assembly-CSharp.dll` (Unity 6000.3):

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

## Automated test

`tools/run_autotest.ps1 -Mode GM_Endless_Pipeworks -Levels 3` builds the mod, sets `AutoTest` in the dev config, starts the game, and waits for `BepInEx/TheFloorIsLava-autotest-done.txt`. The test:

1. Builds a synthetic fixture (floor, beam, ramp, upside-down box, wall, steep slab) and checks lava placement.
2. Loads the gamemode, teleports through `-Levels` levels (default 6), and waits for each bake. God mode is on and lava damage is off, except in step 3.
3. **Damage test** (after the first level): it puts the player on a lava floor 4–15 m away with god mode off. Heat must reach 100 %, then HP must go down. Then it puts the player back on the lava-free start spot: there must be no lava contact and heat must not rise. It saves a HUD screenshot (`…_damage_hud.png`).
4. Scores coverage per level: a grid of downward rays finds every walkable surface (solid, faces up, not a handhold or prop) and checks for lava there. The worst misses are listed with the reason each nearby renderer was skipped.
5. Saves screenshots to `BepInEx/TheFloorIsLava-shots/`.

`tools/run_autotest_all.ps1 [-Levels 3]` runs all region modes in sequence. Note: the scripts stop every process named `White Knuckle`, so close the game first.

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
