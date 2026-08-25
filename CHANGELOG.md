# Changelog

All notable changes to **The Floor Is Lava** are documented here.

The format is based on [Keep a Changelog](https://keepachangelog.com/en/1.1.0/),
and this project uses [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [1.15.50] - 2026-08-25

### Changed

- Heat-bar animation: pattern **baked once** into a 512×32 scroll tile; per-frame UV scroll instead of regenerating noise every frame.
- Easter-egg 3D tablet face uses the same scrolling tile.
- Custom procedural heat shader path dropped in favor of `UI/Default` + scrolling texture.

## [1.15.49] - 2026-08-25

### Changed

- Mesh grid spans the **whole collider top** (~95% fill) so beams are continuous surfaces, not zone polka-dots.
- Denser platform sampling for more floor coverage.
- High-ceiling drips skipped (above drip ceiling or void depth &gt; ~2.2 m); hang length capped ~0.55 m.

## [1.15.48] - 2026-08-25

### Fixed

- Hard geometry-border cut (no AABB override leaking past curved/beam rims).
- Sparse short drips (max 5/platform, root pulled inward, hang ≤ ~0.85 m).

## [1.15.47] - 2026-08-25

### Changed

- Interior of walkable tops fills solidly (~94–98%); border only fades/clamps at the rim.
- Small/thin patch thresholds raised; larger zone radius and finer mesh on small footprints.

## [1.15.46] - 2026-08-25

### Added

- `ColliderTopBorder` — geometry top-border splines from floor colliders (readable mesh, raygrid fallback, box/capsule).
- Lava coverage clamped to the geometry border; sparse oriented drips sampled along the spline.

### Removed

- Coverage-contour “skirt” ribbon approach.

## [1.15.45] - 2026-08-25

### Fixed

- Non-readable MeshColliders use a one-shot floor raygrid outline instead of AABB boxes.

## [1.15.44] - 2026-08-25

### Changed

- Discrete curtains replaced by a **continuous skirt**: trace coverage border → polyline → single extruded ribbon with sparse hang probes.

## [1.15.43] - 2026-08-25

### Fixed

- Coverage cutouts from failed edge raycasts; retry snaps + thin film fallback; steep-tri cull only on solid interior.
- Restored drip spawn rates after over-strict ledge gate.

## [1.15.42] - 2026-08-25

### Fixed

- Curtains blend from puddle surface over the lip.
- False mid-puddle drips filtered; small pads use `FillSmallPatch` with damage-radius coverage.

## [1.15.41] - 2026-08-25

### Changed

- **Surface-conforming lava layer** — mesh vertices raycast onto host floor colliders (walls/sides stay bare).
- Restored coverage by reducing stacked lip insets; drip overlap reduced.

## [1.15.40] - 2026-08-23

### Fixed

- Mod failed to load — Harmony `DEN_DeathFloor.SetActive` / `DEN_Face` patches used wrong parameter names (`active` vs `b`).

## [1.15.39] - 2026-08-23

### Added

- `MassBanisher` — disables the Mass (`DEN_DeathFloor`) for the run; lore subtitle via `CL_UIManager.ShowSubtitle`: *"The mass tried to swim in lava ... and burned to a crisp"*.
- Harmony guards keep goo/face from reactivating mid-run; re-suppress on room load.

## [1.15.38] - 2026-08-23

### Changed

- Curtains overhang the lip, bend toward nearby geometry, cut on solid hit, side-clip width, soft hem fade.

## [1.15.37] - 2026-08-23

### Changed

- Lips inset ~28 cm with smooth fade; finer mesh / organic edge warp.
- Larger curtains (~3×) and denser drip placement (up to 18/platform).

## [1.15.36] - 2026-08-23

### Changed

- Parametric `CurtainShape` (width/length/tip/segments) with convex quarter-circle hem and world UVs.
- Stronger lip sit on ledges.

## [1.15.35] - 2026-08-23

### Changed

- Wide short curtain hangs; lava reaches near collider edge again (soft fringe only) instead of floating islands from hard 52 cm cut-off.

## [1.15.34] - 2026-08-23

### Changed

- Drips as spilled strands (thin lip → mild swell → soft tip) without fat tube diamond roots.
- Lip height fades to a thin film on the zone surface.

## [1.15.33] - 2026-08-23

### Changed

- Drips rebuilt as a **continuous soft tube** with shared rung vertices (no sawtooth from stacked trapezoids).
- Smooth cosine width profile and slight depth for liquid volume instead of a flat card.

## [1.15.32] - 2026-08-23

### Changed

- Drip silhouette uses a **honey profile** (soft neck → mid bulge → rounded tip) instead of a linear spike.
- More vertical segments (14) for a smoother liquid curve.
- Void direction from empty mesh neighbors (correct on circular shaft rims).

## [1.15.31] - 2026-08-23

### Changed

- Each drip rendered as a hanging **curtain sheet** with soft outward drape and a thin back fold for depth.

## [1.15.30] - 2026-08-23

### Changed

- Heat-bar CPU/GPU noise: solid yellow base with **drifting cloudy orange blobs** and thin filament ridges (not a global yellow↔orange wash).

## [1.15.29] - 2026-08-23

### Fixed

- White heat bar — UI Images sample the **sprite**, not `material.mainTexture`; CPU path now animates a noise sprite and uses `fillAmount`.
- Lip inset increased further (34→52 cm); drip lip width ~3×.

## [1.15.28] - 2026-08-23

### Fixed

- Drips facing sideways — outward is perpendicular to the nearest platform face; hangs are straight down in the cliff plane.
- Lip inset 26→34 cm with stronger zone-influence fade.

## [1.15.27] - 2026-08-23

### Added

- `HeatBarFill.shader` + `HeatBarFillEffect` — animated yellow fill with oscillating orange noise (GPU shader or CPU sprite fallback).

### Changed

- Drips as thin lava tongues (~10 cm → ~2 cm taper) sampling pool surface color/UVs.
- Removed forced minimum hang length; max 8 drips per platform.

## [1.15.26] - 2026-08-23

### Fixed

- Zero drips placed — anchors collect at the **actual mesh boundary** (collider lip-band filter was excluding all candidates).
- Improved void detection (open space beside lip + downward drop).

## [1.15.25] - 2026-08-23

### Changed

- Hard **26 cm lip inset** from collider bounds; zone placement fills only the inner platform.
- Drips from mesh-boundary vertices with progressive outward void probe; max 12 per platform.

## [1.15.24] - 2026-08-23

### Changed

- Heat-bar lightning texture: fewer bolts, thicker primaries, 2-pass blur halo for soft molten glow.

## [1.15.23] - 2026-08-23

### Fixed

- Campaign freeze on HUD build — heat texture no longer tests every pixel against every bolt segment; bounded rasterization + `SetPixels`, segment cap 420.

## [1.15.22] - 2026-08-23

### Changed

- Heat fill uses fractal lightning paths at **560×56**; silver border thickened to **3 px**.

## [1.15.21] - 2026-08-23

### Changed

- Less ledge overhang (wider edge inset, lip-pull fade, reduced mesh bleed).
- Drip system: sparse anchors on visible pool rim (max 7), hang length capped to measured void depth.

## [1.15.20] - 2026-08-23

### Fixed

- Chunky cube surfaces — solid pool alpha (no dither holes); translucency as RGB dim; finer mesh grid.
- Drips on chests — walk collider bounds perimeter instead of inset zone edges.

## [1.15.19] - 2026-08-23

### Fixed

- Curtain drips from perimeter grid vertices removed; only sparse ledge drips remain.
- Floating drips and patchy surface translucency at thin edges.

## [1.15.18] - 2026-08-23

### Changed

- Drips **baked into the lava surface mesh** (same renderer/LOD) instead of separate invisible ribbon GameObjects.
- Perimeter + zone-based cross-section quads with full alpha.

## [1.15.17] - 2026-08-23

### Fixed

- Long wall hangs invisible edge-on — use a **square cross-section tube** (~0.22 m) instead of paper-thin ribbons.

## [1.15.16] - 2026-08-23

### Fixed

- Wall hangs clipped by alpha fade; now match stub ribbon style.
- Void droops at any height (≥0.45 m drop); above drip ceiling, structure hangs shortened.

## [1.15.15] - 2026-08-23

### Fixed

- Droop visibility: z-bias, world-space parenting, longer/brighter stubs, dedicated draw materials.

## [1.15.14] - 2026-08-23

### Changed

- Droop render pass with dedicated base/glow materials and diagnostics (wall-hang vs stub counts).

## [1.15.13] - 2026-08-23

### Fixed

- Wall-below probe extended to **25 m** with angled rays (straight-down misses vertical walls).

## [1.15.12] - 2026-08-23

### Fixed

- Lip direction picks deepest drop (8-way); place drips at the lip, not zone center.
- Avoid snapping stubs into walls near center rings.

## [1.15.11] - 2026-08-23

### Fixed

- Menu/gameplay lava isolation — gameplay scans skip menu scenes; room-load only decorates on main menu.
- Stronger upper-ledge edge detection for stubs and wall hangs.

## [1.15.10] - 2026-08-23

### Fixed

- Droops generated but invisible — alpha cutoff / glow material clipped thin ribbons; regenerate from lava edge zones on rebuild.

## [1.15.9] - 2026-08-23

### Fixed

- Broken build left old DLL deployed (`LavaSurface.Rebuild` / `DroopCount` out of sync).
- Drips invisible above height ceiling; edge detection used collider bounds instead of lava zones.
- Droops regenerate on every surface rebuild from actual lava edge zones.

## [1.15.8] - 2026-08-22

### Changed

- Heat-bar texture: Voronoi cracks + ridged noise + micro-splits (128×24) instead of soft Perlin speckles.

### Fixed

- Syntax error in `MainMenuDecorator.cs` that blocked the build.

## [1.15.7] - 2026-08-22

### Removed

- Redundant `PausePlayerNaturalHeal` / `healTimer` reflection — `ENT_Player.Damage` already sets `healTimer` from `healDelay`.

## [1.15.6] - 2026-08-23

### Added

- **Main menu lava** — `MainMenuDecorator` reuses a dedicated `LavaField` instance on the procedural menu background level (same placement/mesh code as gameplay).
- `LavaField.ForceScanAt()` / `TickDecorScan()` for position-based decoration without a player.
- Minecraft-style bouncing splash text: **"now with Lava!"** (upper-right, −45° rotation).
- `OnRoomGeometryLoaded()` hook from `HandholdManager.LoadHandholds` for menu and run geometry.

### Fixed

- Lava HP damage now routes through `ENT_Player.Damage` with type `"heat"` so the game's death pipeline (`Kill` → `Die`) fires correctly at 0 HP.
- After each lava HP tick, `healTimer` is set to **2 seconds** to block vanilla passive regen (`GameRefs.PausePlayerNaturalHeal`).

## [1.15.5] - 2026-08-22

### Fixed

- Easter egg restores **run-long lava damage immunity** after the rip — `EasterEgg.BlocksLavaDamage` stays true once the prop spawns (`Done`), not only during the animation.
- Lava visuals, fanning, and grip regen still work; only heat buildup and HP ticks are suppressed.

## [1.15.4] - 2026-08-22

### Fixed

- Hearts now scale **proportionally across all 10 slots** from session peak HP (`_heartDisplayMax`), so low max-HP runs (e.g. 7) still show 10 full hearts at full health.
- Lava HP tick scaling uses the same peak value for consistent damage vs display.

## [1.15.3] - 2026-08-22

### Changed

- Hearts use **2 HP per slot** (Minecraft full/half/empty rules).
- Lava HP tick scaled by `playerMaxHealth / heatMaxHealth` so `LavaDps` tuned for the heat pool does not one-shot real HP.
- Easter-egg 3D heat bar: **75% thinner**, flat textured quad with heat-noise face instead of a thick cube.

## [1.15.2] - 2026-08-22

### Added

- `GameRefs.IsPlayerAnchored()` — heat buildup pauses while gripping a handhold or hanging (`IsHolding` / `IsHanging`).

### Changed

- Full heat bar → **1 HP tick per second** to player health, then bar relief to **95%** (`SetFill(0.95)`); heat keeps building while on hot lava unless anchored or fan-cooled.
- Mod lava damage writes the `health` field directly (avoids instant-kill from game damage helpers).

### Fixed

- Standing on a fan-cooled spot dissipates stored heat immediately (`Dissipate` at `HealthRegen × 3 × coolStrength`).

## [1.15.1] - 2026-08-22

### Changed

- Heat model reworked: bar **fills** as heat accumulates (`HeatResistance.Absorb` / `Dissipate` / `SetFill`); `IsBarFull` gates HP ticks.
- Fanning on cooled spots dissipates stored heat immediately (no regen-delay wait).
- Easter-egg prop uses shared `CreatePropHeatMaterial()` — lava-yellow emissive fill visible inside silver frame.

### Fixed

- White-only easter-egg prop (border cube fully occluded inner fill).
- HP damage when bar looked full but `Current` was not exactly 0.
- Heat texture pixels forced opaque (`alpha = 1`) for UI fill.

## [1.15.0] - 2026-08-22

### Added

- **River / pool / droop** lava generation replacing scattered Perlin spots.
- `LavaZoneKind` damage rules: **pools** damage; **streams** (narrow passages) and **droops** are visual-only.
- Honey-like **droop ribbons** from ledges into pools below.
- Meandering **river channels** on large/medium platforms; decorative center streams in narrow passages.
- Dithered **translucency** (`LavaTranslucency` config) without full transparent sorting.
- Flowing river streaks and pool-depth mesh deformation.
- Time-sliced surface **rebuild queue** (~2 ms/frame budget).
- `LavaField.Legacy.cs` — archived pre-1.15.0 generator (excluded from build).
- Auto **drip height ceiling** from starting floor (`LavaDripMaxWorldY` / `LavaDripHeightMargin`).

### Changed

- Platform classification thresholds tuned against WK level scale (e.g. large platform ≥ 18 m² and ≥ 3.5 m wide; narrow passage ≤ 3.25 m).
- Only damaging **pool** zones count for heat contact.
- Config defaults adjusted for new visuals (emission, height variance, density).

## [1.14.5] - 2026-08-22

### Added

- `EasterEgg.Animating` — separate rip-animation phase from post-spawn state.
- `HealthBar.RestoreHeatBar()` on new run.
- Per-second HP damage tick when heat resistance is depleted (`_healthDamageTickTimer`).

### Fixed

- Easter egg `_triggered` flag blocked lava, fanning, and damage for the entire run after the gesture.
- Heat bar not returning on run restart; `StartRun` guard prevented full re-init.
- Easter-egg prop spawn logging and solid-color material fallback.

## [1.14.4] - 2026-08-22

### Added

- `HudArt` procedural sprites: 9×9 Minecraft-style hearts (full / half / empty) and lava-noise heat texture.
- `HideHeatBar()` — easter egg permanently removes only the heat bar; hearts stay on screen.
- `ShowHeatBar()` gating so the ripped bar stays hidden after the gesture completes.

### Changed

- Heat bar height doubled to **28px** with a thin silver border and dark inner track.
- Hearts are **layered on top** of the heat bar (separate UI root) instead of sitting above it.
- Heat fill **accumulates** as heat damage accumulates (`1 - remaining/max`); starts empty in lava.
- Heat fill uses procedural lava-yellow / orange noise instead of a flat red bar.
- Easter-egg 3D prop: silver border frame + shared heat-noise material; collider matches taller bar.
- Easter-egg rip animation targets only the heat container; hearts are unaffected.

### Fixed

- Full-heart slots no longer show the empty outline underneath.
- Heart sprite masks corrected to true 9×9 dimensions.

## [1.14.3] - 2026-08-22

### Fixed

- **`GameRefs` type initializer crash** — the Nest-era game added `GameEntity.Damage(Single)` alongside `GameEntity.Damage(DamageInfo)`, making `AccessTools.Method(typeof(GameEntity), "Damage")` throw an ambiguous-match exception and preventing the mod from starting.
- Reflection lookups moved into a safe static constructor with per-field try/catch.
- Method resolution now uses explicit signatures (`DamageInfo`, `CreateDamageInfo`, `UT_DamagePlayer.DamagePlayer`).
- Lava overflow damage prefers `UT_DamagePlayer.DamagePlayer` to match the game's own pipeline.

## [1.14.2] - 2026-08-22

### Added

- `GameRefs.IsLoading()` and `GameRefs.RunEndedCheck()` — defer mod work while the loading flow is active.
- `GameRefs.LogReflectionStatus()` — one-time startup log of resolved reflection targets.
- `ModdedRunGuard` — disables official leaderboard scoring on gamemode init / set / restart.
- Try/catch wrappers on all Harmony patches, `Update`, and `TryStartRun`.

### Changed

- Mod run start is **deferred** until `CL_GameManager.IsLoading()` is false.
- `PlayerStartPatch` and `RoomLoadedPatch` bail out during loading instead of touching run state.
- `DisableOfficialScoring` is null-safe (no crash when `gamemode` is still null).
- `GameRefs` fields resolved with safe helpers instead of throwing static initializers.

### Fixed

- Campaign load screen could hang forever when `ENT_Player.Start` or gamemode hooks threw during plugin init.
- Null `AccessTools` lookups could crash before any mod logic ran.

## [1.14.1] - 2026-08-22

### Changed

- Lava world scans are **time-sliced** (~2.5 ms/frame) instead of blocking the main thread.
- Run start only **schedules** a scan via `ForceScan`; it no longer waits for completion.
- Removed inactive-collider full-tree walk that spiked frame time on large levels.

### Fixed

- Starting a campaign run could freeze Unity on the loading screen (audio/console still worked).
- Run was aborted when player HP read as 0 during load.

## [1.14.0] - 2026-08-22

### Added

- Dual HUD: Minecraft-style **hearts** for vanilla player health plus a **heat resistance** bar for lava.
- `HeatResistance` pool that absorbs lava damage before overflow hits real HP.
- Multi-scene collider collection for additive / Nest-era regions (pipeworks, abyss, etc.).
- Far-zone pruning during scans.
- `Directory.Build.props` / `.user` game-path setup and a root `.gitignore`.
- Player and developer guides under `docs/`.
- `CHANGELOG.md`.

### Changed

- Version bump from **1.12.1** → **1.14.0**.
- Lava overflow depletes vanilla health via `GameRefs.DamagePlayerHealth()` instead of a custom kill at 0 mod HP.
- Grip on lava uses `infiniteStamina` isolation plus regen.
- Easter egg prop spawning caches the `CL_Prop` template and trims debug noise.
- Config descriptions now describe heat resistance (code defaults unchanged; shipped cfg may carry author tuning).
- Debug `LogStatus` default is **false**.
- Canonical source lives only under `TheFloorIsLava/` (duplicate `source/` tree removed).
- README and Thunderstore package docs rewritten around the heat / hearts model.
- ApiDump tool updated for current `Assembly-CSharp` probing (Nest-era, July 2026).
- Dev game path moved to a copied Steam install with BepInEx 5.4.23.5.

### Fixed

- Lava missing in later campaign regions that load geometry in additive scenes.
- HUD still updates while the player is dead so hearts stay accurate.

### Removed

- `HealthPool` (replaced by `HeatResistance`).
- Mod-driven kill / force-end-run when the extra pool emptied.
- `ModState.LavaHeatMultiplier` (heat multiplier applied only in the damage tick).
- Nested `TheFloorIsLava/README.md`, `API_NOTES.md`, and archived conversation / development-history dumps.

## [1.12.1] - 2026-05-26

First public Thunderstore-oriented package under the **The Floor Is Lava** name.

### Added

- Upward-floor lava zones with merged surface meshes, emission, drips, and render-distance LOD.
- Separate mod health bar (bottom center) damaged by lava.
- Grip drain blocked on lava; grip regen while standing on heat.
- Fanning: grab cycles cool fixed world-space spots; dual-hand sync; gust VFX; spots reheat over time.
- Optional easter egg: look down + crouch + both grabs rips the bar into a grabbable prop and disables further lava damage for the run.
- BepInEx config for balance, lava placement/visuals, fanning, easter egg, performance, and debug logging.
- `release/` Thunderstore layout (manifest, icon, README, config template, zip).

### Changed

- Renamed from Spike Balance Mod; cone spikes replaced by lava patches.
- Continuous world rescan around the player and on room load.

## [1.11.x] - 2026-05

### Added

- Fanning / cooling system and gust feedback.
- Balance passes on stamina cost, vertical hitbox, and cooled-spot regen.

## [1.1.x] - 2026-05

### Added

- Lava visuals (glowing patches, surface merge, performance culling).
- World scan of level geometry for upward floors.

## [1.0.x] - 2026-05

### Added

- Initial Spike Balance Mod: hazard placement, separate HP bar, grip isolation experiments.

[1.15.50]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.50
[1.15.49]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.49
[1.15.48]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.48
[1.15.47]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.47
[1.15.46]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.46
[1.15.45]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.45
[1.15.44]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.44
[1.15.43]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.43
[1.15.42]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.42
[1.15.41]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.41
[1.15.40]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.40
[1.15.39]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.39
[1.15.38]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.38
[1.15.37]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.37
[1.15.36]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.36
[1.15.35]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.35
[1.15.34]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.34
[1.15.33]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.33
[1.15.32]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.32
[1.15.31]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.31
[1.15.30]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.30
[1.15.29]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.29
[1.15.28]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.28
[1.15.27]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.27
[1.15.26]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.26
[1.15.25]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.25
[1.15.24]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.24
[1.15.23]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.23
[1.15.22]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.22
[1.15.21]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.21
[1.15.20]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.20
[1.15.19]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.19
[1.15.18]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.18
[1.15.17]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.17
[1.15.16]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.16
[1.15.15]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.15
[1.15.14]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.14
[1.15.13]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.13
[1.15.12]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.12
[1.15.11]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.11
[1.15.10]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.10
[1.15.9]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.9
[1.15.8]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.8
[1.15.7]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.7
[1.15.6]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.6
[1.15.5]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.5
[1.15.4]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.4
[1.15.3]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.3
[1.15.2]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.2
[1.15.1]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.1
[1.15.0]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.15.0
[1.14.5]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.14.5
[1.14.4]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.14.4
[1.14.3]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.14.3
[1.14.2]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.14.2
[1.14.1]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.14.1
[1.14.0]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.14.0
[1.12.1]: https://github.com/knightofdemons/White-Knuckle-TheFloorIsLava/releases/tag/v1.12.1
