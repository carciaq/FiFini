# Stage B review — B1 Cloth, B2 Ball, B3 Wind & grass, B4 Scene

- Date: 2026-12-09
- Base: `main` @ `0fb807a` (stage A merged)
- Reviewed heads: `ws/b1-cloth` @ `bfeb241`, `ws/b2-ball` @ `50d1b71`, `ws/b3-grass` @ `f2817f4`, `ws/b4-scene` @ `d779f24`
- Reviewer: Claude (no Unity available: C# and HLSL were read, Core was built and tested with dotnet)

## How this review was done

| Check | How |
|---|---|
| `dotnet build Core.Compat/Core.Compat.csproj` | Real build, .NET 8 SDK, netstandard2.1 / C# 9, warnings as errors |
| `dotnet test Core.Tests/Core.Tests.csproj` | NuGet (api.nuget.org) is blocked in the review environment, so xUnit could not be restored. The same test sources and Core sources were compiled against a minimal xUnit-compatible shim (`[Fact]`, `[Theory]`/`[InlineData]`, `Assert.*`, `ITestOutputHelper`) and run by reflection. **Re-run the real `dotnet test` (CI does it on push) before merging.** |
| Public contract (`CONTRACTS.md` § 3) | Public API of `Fifini.Core` dumped by reflection on `main` and on every branch, then diffed |
| Ownership (`CONTRACTS.md` § 7) | `git diff --stat main...ws/<branch>` against the ownership table |
| Integration | All four branches merged into a scratch branch in the order B4 → B1 → B2 → B3, then built and tested |
| Unity 6 / URP 17 / Cinemachine 3 APIs, physics, shaders | Code read line by line |

The GitHub reviews could not be posted from the review session (the GitHub connector has no access to this
private repository). The text of each review, with its inline comments, is in this file; paste it on the PR or
ask the reviewer session to post it once access is granted.

## Summary

| PR | Build | Tests (alone) | Ownership | Contract | Verdict |
|---|---|---|---|---|---|
| B1 Cloth | ✅ 0 errors | ✅ 57/57 | ✅ | ✅ no member removed/renamed | **Needs fixes** (cross-PR: net vs B2 ball spin) |
| B2 Ball | ✅ 0 errors | ✅ 44/44 | ✅ | ✅ | **Ready** (merge after B1 is fixed, see below) |
| B3 Wind & grass | ✅ 0 errors | ✅ 43/43 | ✅ | ✅ wind untouched | **Ready** (non-blocking lighting issues) |
| B4 Scene | ✅ 0 errors | ✅ 22/22 | ✅ | ✅ | **Ready** |
| All four merged (B4→B1→B2→B3) | ✅ | ❌ **99/100** | — | — | Fails `ClothNetTests.NetStopsA25MetrePerSecondShotWithinTheNetDepth(0, 0.15)` |

Common checks, all four PRs:
- No `.meta` files, no `Main.unity`, no change to `Packages/` or `ProjectSettings/`.
- Core stays C# 9 with no `UnityEngine` reference (`Core.Compat` builds with LangVersion 9, netstandard2.1).
- Scene-step `Order` ranges respected and disjoint: B4 100/110/120/130/140/150, B1 210/220, B2 300, B3 400.
- No textual merge conflicts in any order (the PRs touch disjoint files).
- Wind: B3 did not change `NoiseWindField` or `FifiniNoise.hlsl`. Every GPU wind sample goes through
  `FifiniWind()` (`GrassGenerate.compute`, `GrassShell.shader`, test `WindParity.compute`); CPU systems use
  `PhysicsEnvironment.WindAt` → `NoiseWindField`. `WindComputeParams` sets the same `_FifiniWind*` names as
  `WindShaderGlobals` on the compute shader (no second implementation).
- Keyboard shortcuts don't collide: B2 K/R/O, B4 1–9/C/L/WASDQE (B6 should avoid these).

## Recommended merge order

**B4 → B1 (after the fix) → B2 → B3.**

- B4 first: it replaces the placeholder ground and provides `SceneKeys.GoalFrame`, so B2's scene step does not
  build its placeholder frame, and B1/B3 sit on the real pitch.
- B1 and B2 are coupled: B1's net test fails as soon as both are on `main` (see the blocking issue). Fix B1 first,
  then merge B1 and B2 back to back. If B2 must go first, apply the same fix in B1 before merging it.
- B3 last: independent of the others; its lighting issues only show with B4's floodlit preset and pitch markings.

## Cross-PR issues

### 1. BLOCKING — a low shot rolls under the net once B1 and B2 are both merged

`ClothNetTests.NetStopsA25MetrePerSecondShotWithinTheNetDepth(x: 0, y: 0.15)` passes on `ws/b1-cloth` and fails
on the merged tree: the ball ends at z = −5.10 m (through the net, still rolling at 0.9 m/s).

Trace of the merged tree (ball 25 m/s along the grass into the pegged bottom of the back net):
- The net stops the ball (v → 0), but `ClothBallCoupling` applies its impulse at the ball's centre
  (`BallSimulator.ApplyImpulse`), so the rolling spin (≈ −41 rad/s about X) is left untouched.
- B2's new ground model (`BallSimulator.ResolveGround`, kinetic friction while the contact point slips) then turns
  that spin back into forward speed: the ball creeps forward again, squeezes under the pegged bottom edge and
  leaves the goal.
- On `main`'s old ball model the spin was reset to `n × v / r` every ground step, so stopping the ball also
  stopped the spin; that is why B1's test passed on its own branch.

Both behaviours are reasonable in isolation; the coupling must also act on spin now that the ball model uses it.
Suggested fix (B1 owns `ClothBallCoupling`; verified: B1 alone 57/57, all four merged 100/100):

```diff
--- a/Assets/_Project/Core/Cloth/ClothBallCoupling.cs
+++ b/Assets/_Project/Core/Cloth/ClothBallCoupling.cs
@@ -115,6 +115,9 @@ void OnStepped(float dt)
             if (!float.IsFinite(j.X) || !float.IsFinite(j.Y) || !float.IsFinite(j.Z)) return;
             Ball.ApplyImpulse(j);
+            // The mesh also grips the ball's surface: remove the same fraction of its spin as of its normal speed, so
+            // a rolling ball stopped by the net cannot drive itself on (spin–slip friction on the grass) under the net.
+            if (jLen > 1e-9f) Ball.State.AngularVelocity *= 1f - absorption;
             LastImpulse = j;
```

A more physical alternative (friction impulse at the contact point −n·r, changing both v and ω) was tried and
breaks 4 other net tests with the current tuning, so it needs its own work in B1.

### 2. Non-blocking — grass ignores the floodlights (B3 × B4)

B4's `LightingPresets` "Floodlit" mode (key **L**) turns on 4 spot lights (additional lights) and dims the sun.
B4's pitch shader and every URP Lit object receive them; B3's blade and shell shaders only evaluate
`GetMainLight()` and don't declare `_ADDITIONAL_LIGHTS` / `_FORWARD_PLUS`. In the floodlit preset the 3D grass
near the camera will be much darker than the ground under it. Fix in B3 (loop over additional lights in
`FifiniGrassShade`), or adopt B5's `ShadingLighting.hlsl` once it lands.

### 3. Non-blocking — pitch markings disappear under the blades near the camera (B3 × B4)

B4 paints the lines in `Fifini/PitchGround`; B3 draws 600 blades/m² (High) of 5–7 cm green blades on top of it
with no knowledge of the markings, so within the blade LOD distance the white lines are only visible through gaps.
Real line paint colours the blades. Suggested: B4 exposes its line mask as an HLSL function or a global texture
(it already has the signed-distance code in `PitchGroundInput.hlsl`), B3 tints blade albedo with it. Needs an
integration change (shared file) or a follow-up PR after both are merged.

### 4. Info — B4's shaders and B3's grass don't use B5's lighting yet

`CONTRACTS.md` § 6 asks every `Fifini/*` shader to support `FIFINI_SHADING_FLAT/GOURAUD/PHONG`. B3 does (its own
implementation); B4's `Fifini/PitchGround` and `Fifini/StadiumStand` are PBR only (`UniversalFragmentPBR` in
`FifiniSceneLit.hlsl`, with a comment that B5 will route it). Expected while B5 wasn't written; track it as a
follow-up once B5 is merged.

## B1 — Cloth (`ws/b1-cloth`)

**Verdict: needs fixes** (cross-PR issue 1; everything else is non-blocking).

What it delivers: a rewritten `ClothSystem` (sorted spring blocks, iteration-independent stiffness
`1 − (1 − k)^(1/n)`, Dijkstra tethers per pin group, swept sphere-vs-triangle collisions for nets, friction,
NaN recovery, per-triangle aerodynamics with a semi-implicit force clamp), `ClothMesh`/`ClothMeshBuilder`,
`ClothLayouts` (goal net welded from 4 panels, corner flag), `ClothBallCoupling`, runtime `ClothComponent` /
`ClothMeshRenderer` (geometry double-sided) / overlays / preset assets, scene steps 210 (flag) and 220 (net).

Checked and fine: physics conventions (SI, Y up, net at z < 0), geometry matches B4's frame (net hangs on the
post/crossbar axes at x = ±(W/2 + r), y = H + r, roof bars from z = −r, back stanchion from depth 0.8 at the bar to
2.0 on the ground, same as B4's supports), B4 skips its static flag at `CornerPositiveX`, the net finds B2's ball
through the public `BallComponent.Simulator` property, `ClothSystem` keeps every contract member.

Blocking:
- `ClothBallCoupling.cs:117` — see cross-PR issue 1.

Non-blocking:
- `ClothSceneSteps.cs:79` — `ctx.TryGet(SceneKeys.Ball, …)` is always false: the ball step (300) runs after the
  net step (220). Runtime auto-find covers it; remove the line or leave a comment.
- `ClothSettings.cs:43` — `TetherSlack = 0.1` is now on by default for every preset, including `CottonShirt` and
  `WetShirt`. Long-range attachments to the moving shirt pins may fight C1's max-distance constraint; flag it in
  the C1 brief.
- `ClothComponent.cs:115` — `Rebuild()` calls the virtual `OnDisable()` to unregister; subclasses that override it
  (`GoalNetCloth`) run their teardown on every rebuild. Works today (the coupling is re-searched), but a private
  `Unregister()` would be safer.
- `ClothComponent.cs:123` — `ApplyRigidTransform` assumes scale 1 (documented in Core); a scaled parent transform
  would silently break rest lengths. Consider stripping scale from `localToWorldMatrix` or warning.
- `ClothComponent.cs:65` — the preset asset is applied only if the host's `Settings` exists in `OnEnable`; if the
  host wakes later, `Start` registers the cloth but the asset is never copied into `SimSettings`.

Check in Unity (after merging B4 then B1):
1. FiFini ▸ Build Scene. Console: steps `210 Cloth: corner flag` and `220 Cloth: goal net` say `ok`.
2. Play. The corner flag at the +X corner streams downwind and wraps around the pole when the wind direction
   changes (set `SimulationHost` ▸ Settings in a debug inspector, or wait for B6's panel).
3. The net hangs from B4's white frame and steel supports with no gap and no part of it below the grass.
4. With B2 merged: press **K** several times (random shots). The net bulges and catches the ball; low shots along
   the grass stay inside the goal (this is the case fixed above).
5. Overlays: set `Overlays = Springs | PinnedParticles` → springs coloured by type (cyan/yellow/magenta) turning red
   where stretched; red crosses on the frame, pegs and rear bar.
6. Window ▸ Analysis ▸ Profiler: cloth (net + flag) under ~2 ms per frame on the demo machine.

## B2 — Ball & shot solver (`ws/b2-ball`)

**Verdict: ready** (merge right after the fixed B1, see cross-PR issue 1).

What it delivers: contact model (bounce threshold, Coulomb friction coupling spin and slide, rolling without
slipping, vertical-spin decay on grass, swept obstacle test so a 35 m/s ball cannot tunnel through a 12 cm post,
moving-surface friction), `GoalFrame` capsules from `PitchGeometry`, `ShootingShotSolver` (damped Newton,
forward-difference Jacobian, steepest-descent fallback, line search, ≤ 20 iterations, trial paths), procedural
truncated-icosahedron ball mesh, `BallComponent` (render interpolation with `SimClock.Alpha`, overlays),
temporary `BallTestKick` (K/R/O), scene step 300.

Checked and fine: Magnus direction matches the contract (ω = +Y, v = +Z → +X; positive top spin dips the ball),
solver integrates with the same `StepState` and `FixedDt` as the live sim, `GoalFrame` posts are on the same axes
as B4's visual posts, contract members kept (only additions: `PreviousState`, `Rolling`, `ComputeForces`,
`BounceThreshold`, `GroundSpinDamping`, `ShotRequest.PlaneNormal/SpinVector`, `ShotSolution.Iterations`).

Non-blocking:
- `BallSimulator.cs:175` — kinetic friction now converts residual spin into speed (correct physics). Any system
  that stops the ball with a centre impulse must also deal with spin (B1 coupling, later the goalkeeper in C2).
- `Core.Tests/ShotSolverTests.cs`, `Core.Tests/ShotSolverSweepTests.cs` — `CONTRACTS.md` § 7 asks for
  `<Workstream>*Tests.cs` names (`BallShotSolverTests.cs`, `BallShotSolverSweepTests.cs`).

Check in Unity (after B4 and B1):
1. FiFini ▸ Ball ▸ Generate Ball Mesh, then FiFini ▸ Build Scene. Step `300 Ball …` says `ok` and **no**
   "Goal frame (B2 placeholder)" object exists (B4's frame is there).
2. Play. The ball sits on the penalty spot; its panels are 12 teal pentagons and 20 white hexagons with dark seams.
3. Press **K**: the Console logs `converged True`, miss under 2 cm; the ball curves according to the logged side
   spin and hits the logged target. Press **O** to cycle overlays: yellow trail, cyan prediction, force arrows
   (blue gravity, red drag, magenta Magnus), grey solver trials with the final one green.
4. Press **R**: the ball returns to the spot at rest. Shots at the post bounce off it (no tunnelling).

## B3 — Wind & grass (`ws/b3-grass`)

**Verdict: ready** (cross-PR issues 2 and 3 are visual and can be fixed in a follow-up).

What it delivers: Core grass math (`GrassLod`, `GrassBending`, `TrampleModel`, `GrassLayout`, `GrassQuality`)
with HLSL copies whose constants are checked by `WindGrassHlslSyncTests`, a compute pass generating visible blades
per chunk (deterministic hash, distance thinning, per-blade frustum test, `FifiniWind` bend with lagged sway,
trample) drawn with `Graphics.RenderPrimitivesIndirect`, shell grass at mid distance, a trample render texture
with recovery, shading keywords, scene step 400, and an EditMode GPU parity test (`FifiniWind` vs
`NoiseWindField`, tolerance 1e-3).

Checked and fine: group-shared append in `GrassGenerate.compute` (one `InterlockedAdd` per group, clamp kernel),
indirect args layout (4 uints, instance count at byte 4), buffers released in `OnDisable`, time from
`SimClock` (slow motion and pause apply, rewind clears the trample map), density and LOD read every frame from
`SimSettings`.

Non-blocking:
- `GrassLighting.hlsl:58`, `GrassBlade.shader:81`, `GrassShell.shader:145` — main light only; see cross-PR
  issue 2. Also no `_SCREEN_SPACE_OCCLUSION` (B4 enables SSAO): grass gets no AO from it.
- `GrassLighting.hlsl:21` — blade albedo has no pitch-marking input; see cross-PR issue 3.
- `GrassSystem.cs:167` — CPU chunk culling uses the main camera in `LateUpdate`; with B4's CinemachineBrain also
  updating in `LateUpdate`, culling may use last frame's camera pose. Blades at chunk edges can pop during fast
  camera moves; give `GrassSystem` a later execution order or cull in `RenderPipelineManager.beginCameraRendering`.

Check in Unity (after B4):
1. FiFini ▸ Build Scene: step `400 Grass …` says `ok`.
2. Play. Dense blades near the camera, shells in the middle, B4's ground far away; no visible seam between bands
   when orbiting with camera 3 (free orbit).
3. Wind: blades lean in the wind direction (0° = toward +Z) and gusts travel across the pitch; the corner flag
   (B1) reacts to the same gusts at the same time.
4. Press **K** (B2): where the ball rolls, a flattened path appears and recovers over a few seconds.
5. Press **L** (B4 floodlit): check how dark the grass is next to the lines (cross-PR issue 2); look at a
   penalty-area line from the pitch-side camera (issue 3).
6. Window ▸ General ▸ Test Runner ▸ EditMode: `WindGpuParityTests` pass (needs a GPU, not `-nographics`).
7. Profiler / Frame Debugger: grass under 4 ms GPU at High.

## B4 — Scene, pitch & lighting (`ws/b4-scene`)

**Verdict: ready.**

What it delivers: render settings (URP asset tuning through `SerializedObject`, SSAO renderer feature, global
volume with ACES/bloom/grading, procedural sky), pitch mesh and `Fifini/PitchGround` (procedural grass, mowing
stripes, all markings from `PitchGeometry`), goal frame + net supports + far goal + 3 static corner flags,
low-poly stadium (stands, ad boards with generic text, floodlight towers), lighting (sun, reflection probe,
Day/Floodlit presets), Cinemachine 3 rig (broadcast with `CinemachineFollowZoom`, pitch-side, free orbit, behind
goal; `CameraRig` switches by priority), EditMode layout test.

Checked and fine: Cinemachine 3 API (`Unity.Cinemachine`, `CinemachineCamera`, `CinemachineBrain.DefaultBlend`,
`CinemachineRotationComposer.Damping`, `CinemachineFollowZoom.Width/Damping/FovRange`, `Priority` as int), URP 17
shader keywords (`_FORWARD_PLUS`, soft-shadow quality variants, reflection-probe blending/box projection,
`_SCREEN_SPACE_OCCLUSION`), DepthOnly + DepthNormals passes for SSAO, the core `Sun` and `MainCamera` reused
instead of duplicated, placeholder ground removed with its registry key re-registered, Input System / legacy
fallback in `SceneInput`.

Non-blocking:
- `PitchGround.shader:70`, `StadiumStand.shader:43`, `FifiniSceneLit.hlsl:84` — no `FIFINI_SHADING_*` support yet
  (cross-PR issue 4). `FifiniShadeScene()` is the single place to route through B5's functions.
- `StadiumBuildStep.cs:18` — `FloodlightsKey = "B4.Floodlights"` is a private registry key; fine inside B4, but
  if C3 (focus modes) needs it, move it to `SceneKeys` on `main`.
- `RenderPipelineTuning.cs:39` — Build Scene rewrites the committed `FifiniURP.asset` / `FifiniURP_Renderer.asset`
  and creates `FifiniVolumeProfile.asset` and the materials under `Rendering/Environment`. Commit those (and their
  `.meta`) after the first build so every machine gets the same settings.
- `Tests/EditMode/B4/` (namespace `Fifini.Tests.B4`) — other workstreams name the folder after the system
  (`Cloth`, `Grass`); `Scene` would match. Cosmetic.

Check in Unity (merge this first):
1. FiFini ▸ Build Scene. Steps 100–150 say `ok`; no "Ground (placeholder)" left in the hierarchy.
2. Play. Lit pitch with stripes and every marking (goal line, 6-yd and 18-yd boxes, spot, arc, corner arcs); white
   goal with steel supports; stands, ad boards and 4 floodlight towers around.
3. Keys **1–4** switch Broadcast / Pitch-side / Free orbit / Behind goal with a 1.2 s blend; **C** cycles. In free
   orbit: right mouse to orbit, WASD/QE to move.
4. Key **L** toggles Day / Floodlit: towers' lamp panels glow, spot lights light the pitch, shadows soften.
5. Frame Debugger: SSAO pass present; Volume shows ACES, bloom, colour adjustments, vignette.
6. Commit the generated URP/volume/material assets and their `.meta` files (see above).

---

## Review texts for the pull requests

Each block below is meant to be posted as one GitHub review with event `COMMENT` (never approve, never request
changes, never merge), with the listed lines as inline comments.

### PR from `ws/b1-cloth`

Body:

> Review of B1 (cloth). Core builds (C# 9, netstandard2.1) and B1's 57 Core tests pass on this branch.
> Ownership, contract members, scene-step orders (210/220) and the net geometry against B4's frame are all fine.
>
> **Blocking (cross-PR):** once B1 and B2 are both on `main`, `NetStopsA25MetrePerSecondShotWithinTheNetDepth(0, 0.15)`
> fails: the net stops the ball but leaves its rolling spin, and B2's new ground friction turns that spin back
> into speed, so the ball rolls out under the pegged bottom edge (ends at z = −5.1 m). Adding
> `if (jLen > 1e-9f) Ball.State.AngularVelocity *= 1f - absorption;` after `Ball.ApplyImpulse(j)` makes all 100
> tests pass with all four stage-B branches merged, and keeps B1's 57/57. Details in `docs/reviews/stage-b.md`.
>
> Non-blocking notes inline.
>
> ---
> Generated by [Claude Code](https://claude.ai/code)

Inline comments:
- `Assets/_Project/Core/Cloth/ClothBallCoupling.cs:117` — Centre impulse only: the ball keeps its spin after the
  net stops it. With B2's ground model that spin drives the ball under the net. Damp the spin with the same
  absorption (see review body).
- `Assets/_Project/Editor/Cloth/ClothSceneSteps.cs:79` — Always false: the ball step (Order 300) runs after this
  one (220). The runtime auto-find already covers it.
- `Assets/_Project/Core/Cloth/ClothSettings.cs:43` — Tethers are now on by default for the shirt presets too;
  worth a note for C1 (moving pins + max-distance constraint).
- `Assets/_Project/Runtime/Cloth/ClothComponent.cs:115` — Calling the virtual `OnDisable()` from `Rebuild()` runs
  subclass teardown on every rebuild; a private `Unregister()` would be safer.
- `Assets/_Project/Runtime/Cloth/ClothComponent.cs:123` — Assumes scale 1; a scaled parent breaks rest lengths
  silently. Strip scale or warn.
- `Assets/_Project/Runtime/Cloth/ClothComponent.cs:65` — If the host isn't awake yet, the preset asset is never
  applied (Start registers, but doesn't copy the asset).

### PR from `ws/b2-ball`

Body:

> Review of B2 (ball & shot solver). Core builds and B2's 44 Core tests pass. Contract kept (additions only),
> Magnus direction matches `CONTRACTS.md`, the solver integrates exactly like the live sim, `GoalFrame` matches
> B4's visual posts, keys K/R/O don't collide with B4.
>
> Heads-up: the new spin–slip ground friction is correct, but it exposes a gap in B1's net coupling (the net
> removes the ball's speed, not its spin, so a low shot rolls out under the net once both are merged). The fix
> belongs in B1; merge B2 right after the fixed B1. Details in `docs/reviews/stage-b.md`.
>
> ---
> Generated by [Claude Code](https://claude.ai/code)

Inline comments:
- `Assets/_Project/Core/Ball/BallSimulator.cs:175` — Correct physics: residual spin becomes speed while the contact
  slips. Any system stopping the ball with `ApplyImpulse` (net, later the keeper) must also handle spin.
- `Core.Tests/ShotSolverTests.cs:12` — `CONTRACTS.md` § 7 naming: `BallShotSolverTests.cs` (same for
  `ShotSolverSweepTests.cs`).

### PR from `ws/b3-grass`

Body:

> Review of B3 (wind & grass). Core builds and B3's 43 Core tests pass (including the HLSL constant sync tests).
> Wind is untouched and every GPU sample goes through `FifiniWind`; the compute append and indirect args are
> correct; time comes from `SimClock`.
>
> Two visual issues show up with B4: the grass only uses the main light, so it stays dark under B4's floodlit
> preset (spot lights are additional lights), and the blades hide B4's pitch markings near the camera. Both are
> non-blocking and can be follow-ups. Details in `docs/reviews/stage-b.md`.
>
> ---
> Generated by [Claude Code](https://claude.ai/code)

Inline comments:
- `Assets/_Project/Rendering/Grass/GrassLighting.hlsl:58` — Main light only. B4's floodlit preset uses additional
  spot lights; the grass will be much darker than the ground under it.
- `Assets/_Project/Rendering/Grass/GrassBlade.shader:81` — No `_ADDITIONAL_LIGHTS` / `_FORWARD_PLUS` /
  `_SCREEN_SPACE_OCCLUSION` variants (same in `GrassShell.shader:145`).
- `Assets/_Project/Rendering/Grass/GrassLighting.hlsl:21` — Albedo ignores the pitch markings, so B4's lines
  disappear under the blades near the camera. Needs a shared line-mask function with B4.
- `Assets/_Project/Runtime/Grass/GrassSystem.cs:167` — Culling in `LateUpdate` can run before the
  CinemachineBrain moves the camera (last frame's pose → popping at chunk edges).

### PR from `ws/b4-scene`

Body:

> Review of B4 (scene, pitch & lighting). Core builds and the 22 Core tests pass. Cinemachine 3 and URP 17 usage
> looks right (`Unity.Cinemachine`, `CinemachineCamera`, brain blend, rotation composer, follow zoom; Forward+,
> soft-shadow quality, SSAO with DepthNormals passes). Recommended to merge first: B1, B2 and B3 build on its
> ground, frame and camera.
>
> Non-blocking notes inline; remember to commit the URP/volume/material assets that Build Scene generates.
>
> ---
> Generated by [Claude Code](https://claude.ai/code)

Inline comments:
- `Assets/_Project/Rendering/Environment/FifiniSceneLit.hlsl:84` — PBR only for now; once B5 lands, route
  `FifiniShadeScene()` through its shading functions (`CONTRACTS.md` § 6).
- `Assets/_Project/Editor/Scene/StadiumBuildStep.cs:18` — Private registry key; move it to `SceneKeys` on `main`
  if C3 needs the floodlights.
- `Assets/_Project/Editor/Scene/RenderPipelineTuning.cs:39` — Rewrites committed URP assets on every build; commit
  the result once so every machine matches.
