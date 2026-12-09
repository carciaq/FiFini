# FiFini — Workstream briefs

Each brief is the starting prompt for one agent. Every agent first reads `CLAUDE.md`, `docs/PLAN.md` and
`docs/CONTRACTS.md`, works on branch `ws/<id>-<name>` from `main`, stays inside its folders
(`CONTRACTS.md` § 7), runs `dotnet build Core.Compat/Core.Compat.csproj` and
`dotnet test Core.Tests/Core.Tests.csproj`, and opens a pull request into `main`
that lists exactly what the user must check in Unity.

---

## B1 — Cloth (flag & net)  ·  branch `ws/b1-cloth`

Plan steps 9–10, 21–25. Starting point: `Core/Cloth/ClothSystem.cs` (Verlet + distance constraints,
aerodynamics, colliders, pins) — improve it, keep its public members.

1. Core: verify and tune the solver (stability at 120 Hz with 8–12 iterations, no explosions at extreme
   wind/stiffness), add friction/thickness handling, optional bending based on dihedral angle if better
   than skip-one springs. Add `ClothMeshBuilder` helpers for non-rectangular layouts (goal net: back + roof
   + two sides as one cloth or several pinned cloths).
2. Ball ↔ net coupling: use `ClothSystem.Contact` to apply an impulse back to the ball
   (`BallSimulator.ApplyImpulse`) proportional to `ImpactAbsorption`, so the net catches the ball.
3. Runtime: `ClothComponent` (registers with `SimulationHost`, owns a `ClothSystem`, reads its preset from
   `SimSettings.Flag/Net/Shirt` every step) and `ClothMeshRenderer` (dynamic `Mesh`, double-sided,
   positions + normals each frame, `MarkDynamic`).
4. Scene steps (Order 200–299): corner flag (pole capsule, 1.5 m, flag pinned along the pole) at
   `PitchGeometry.CornerPositiveX`; goal net pinned to the frame perimeter (the frame itself is B4's).
5. Debug overlays via `DebugLines` when `SimSettings.Overlays` has `Springs` / `PinnedParticles` / `Normals`:
   springs colored by type and strain.
6. Tests: stability sweep (stiffness 0..1, wind 0..25 m/s stays finite), net stops a 25 m/s ball within
   the net depth, flag streams downwind.
7. Materials: net alpha-tested mesh texture (procedural is fine), flag fabric; use `Fifini/Shaded` once B5
   lands, URP Lit until then.

## B2 — Ball & shot solver  ·  branch `ws/b2-ball`

Plan steps 11–12, 26–28. Starting point: `Core/Ball/*`.

1. Core: review the contact model (bounce, spin–slip, rolling), add `GoalFrame` obstacle factory
   (two posts + crossbar capsules from `PitchGeometry`), keep public members.
2. `ShootingShotSolver : IShotSolver`: iterative shooting with drag, Magnus and wind. Unknowns: launch
   direction (and elevation) for a requested speed and spin; residual = crossing point on the target plane
   minus target. Damped Newton / secant with numerical Jacobian, ≤ 20 iterations, records `TrialPaths`.
   Fallback to the ballistic guess. Tests: corner, penalty and 25 m free kick with curve all land within
   2 cm; unreachable targets return `Converged = false` with the best attempt.
3. Editor: procedural **truncated icosahedron** mesh (12 pentagons + 20 hexagons, projected to the sphere,
   seams as a groove via vertex color or a second UV), saved as an asset; Runtime `BallComponent`
   rendering the `BallState` (position + orientation, interpolated with `SimClock.Alpha`).
4. Scene step (300–399): ball at the penalty spot, goal frame obstacles, and a temporary "test kick" key
   (Input System) that solves and kicks at a random goal-mouth target.
5. Debug overlays: trajectory, velocity and force arrows (gravity, drag, Magnus) from `LastForces`,
   solver trial paths.

## B3 — Wind & grass  ·  branch `ws/b3-grass`

Plan steps 8 (GPU parity), 29–33. Starting point: `Core/Wind/*`, `Rendering/Shared/FifiniNoise.hlsl`.

1. Parity: Unity EditMode test that evaluates `FifiniWind` in a small compute shader at sample points and
   compares with `NoiseWindField.Sample` (tolerance 1e-3).
2. Grass: compute shader generating blade instances per chunk (position jitter, height, width, stiffness,
   color variation) on the modelled area, frustum culling + distance LOD, drawn with
   `Graphics.RenderPrimitivesIndirect` (or `DrawMeshInstancedIndirect`) in URP.
3. Blade shader: 3–4 segment curved blade, bend = wind (via `FifiniWind`) + trample, translucency,
   root AO, specular sheen; supports the shading keywords (`CONTRACTS.md` § 6).
4. Trample map: render texture over the pitch; the ball (and later feet) stamp a pushed-down direction
   that recovers over time (compute shader).
5. LOD: blades near the camera → shell-textured layer mid-distance → ground texture far.
6. `SimSettings.GrassDensity` and `Quality` control density. Target: < 4 ms GPU at High.
7. Scene step (400–499).

## B4 — Scene, pitch & lighting  ·  branch `ws/b4-scene`

Plan steps 15–20, 47. Starting point: `Editor/Shared/CoreSceneStep.cs` (placeholder ground, sun, camera).

1. Scene steps (100–199): replace the placeholder ground with the pitch mesh + ground shader with
   regulation markings (goal line, touchline, 6-yd and 18-yd boxes, penalty spot, arc, corner arcs) and
   mowing stripes, all from `PitchGeometry`.
2. Goal frame visuals (posts/crossbar 0.12 m, white, slightly metallic) and its registry key `GoalFrame`;
   net supports (back stanchions) as simple geometry.
3. Lighting: sun/floodlight with cascaded soft shadows, HDRI sky (placeholder procedural sky until the user
   provides an HDRI), reflection probe, URP Volume with SSAO (renderer feature), bloom, ACES tonemapping,
   color grading. Tune the URP asset created by `ProjectSetup` (keep its path).
4. Stadium surroundings: stands, ad boards (generic text), floodlight towers — low-poly, believable from
   the broadcast camera.
5. Cameras (Cinemachine 3): broadcast (elevated, follows the ball softly), pitch-side, free orbit
   (mouse); a small `CameraRig` component to switch them.

## B5 — Shading evolution  ·  branch `ws/b5-shading`

Plan steps 45–46. Contract: `CONTRACTS.md` § 6.

1. `Fifini/Shaded` URP shader with global keywords `FIFINI_SHADING_FLAT` (face normal from screen-space
   derivatives), `FIFINI_SHADING_GOURAUD` (lighting per vertex, interpolated), `FIFINI_SHADING_PHONG`
   (per-pixel Blinn-Phong), none = PBR (URP Lit functions). Main light + additional lights + shadows;
   properties: base map, color, normal map, smoothness, metallic.
2. `ShadingLighting.hlsl` with reusable functions so grass/net/cloth shaders can support the same modes.
3. `ShadingModeSwitcher` runtime component that sets the global keyword from `SimSettings.Shading`.
4. Barycentric wireframe overlay (`DebugOverlays.Wireframe`) usable on any mesh (renderer feature or
   second material pass).
5. A demo scene step (500–599) is optional; mainly provide materials other workstreams can use.

## B6 — UI, replay & HUD  ·  branch `ws/b6-ui`

Plan steps 13, 50–52.

1. Core: `ReplayRecorder` (ring buffer of frames, each = all `IReplayable` states at a step) with record,
   seek, play at a time scale, markers (kick, net contact, bounce). Tests for round trips and seeking.
2. UI Toolkit panel (`.uxml`/`.uss` in `Assets/_Project/UI`) bound to `SimSettings`: wind (speed,
   direction dial, turbulence), material & physics (cloth preset per object, stiffness, damping, gravity,
   air drag), set piece (type, power, side/top spin — placement and target picking are C2's, expose hooks),
   rendering (shading mode, overlays, camera), time (slow-mo factor, pause, step).
3. Replay timeline bar (scrub, play/pause, speed, markers) and HUD (fps/ms, particle/spring/blade counts).
4. Visual style: dark broadcast UI as in the mockup; keyboard shortcuts documented.
5. Scene step (600–699) creating the `UIDocument` and panel settings.

---

## Stage C (after stage B is merged)

- **C1 Player + shirt** (`ws/c1-player`), plan steps 34–38. Needs the Mixamo assets imported by the user.
- **C2 Set pieces** (`ws/c2-setpieces`), plan steps 39–44.
- **C3 Focus modes** (`ws/c3-focus`), plan steps 48–49.

Status: all three are merged (PRs #11, #12, #13; Unity check in #14). Their final interfaces are in `CONTRACTS.md`.

## Stage D

- **D Performance, polish & build** (`ws/d-integration`), plan steps 53–56: benchmark mode and profiler markers,
  allocation-free hot paths, Low/High quality presets, edge-case tests, build scripts, and removing the temporary
  test inputs (`BallTestKick`, `PlayerTestInput`) from builds.
