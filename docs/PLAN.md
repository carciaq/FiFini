# FiFini — Implementation Plan

> **On branch `scoreHero` this is background only.** The game refactor follows `docs/GAME_PLAN.md`; this file
> describes the original course demo that `main` contains.

Interactive, realistic 3D football **set-piece simulator** (corner, penalty, free kick)
that shows visual computing techniques working together: mass-spring cloth (net, corner flag,
player shirt), reactive grass blades, a wind field that varies in space and time, ball physics
with drag and Magnus effect, and the evolution of shading (Flat → Gouraud → Phong → PBR).

---

## 0. Decisions taken (change them here if needed)

| Topic | Decision | Why |
|---|---|---|
| Engine | **Unity 6 LTS** (6000.x), **URP** | Good balance of realism, easy Mixamo/humanoid animation, C# + compute shaders |
| Target | **Desktop build** (Windows/macOS/Linux) | Compute shaders are needed for cloth/grass; Unity's WebGL build doesn't support them well |
| Language | C# for logic, HLSL for shaders and compute | Unity standard |
| Simulation core | **Engine-independent C# library** (`Fifini.Core`, `System.Numerics`) | Can be unit-tested without Unity (also in CI / this repo's container) |
| Character assets | Mixamo (free Adobe account) + Blender for kit edits | Rigged, realistic humanoid and football animations |
| Kit / branding | Fictional kit, no real clubs, brands or players | Avoid trademark issues |
| Version control | Git + **Git LFS** for binaries (fbx, png, exr, wav) | Big assets |

**Rule of the project:** *the engine handles everything that isn't the course topic; we write
the techniques ourselves.* Built-in Unity Cloth / Rigidbody are only used as a "comparison"
toggle, never as the main implementation of what we present.

| We implement | Unity provides |
|---|---|
| Mass-spring cloth (flag, net, shirt) + colliders | Asset import, animation playback (Animator, Humanoid) |
| GPU grass blades, wind bending, ball trampling | URP pipeline, shadows, post-processing |
| Wind field `f(x, t)` (same noise on CPU and GPU) | UI Toolkit, Input System |
| Ball integrator: gravity, drag, Magnus, bounce, rolling | Cinemachine cameras |
| Inverse shot solver (hit a chosen spot in the goal) | Scene / prefabs / build |
| Flat / Gouraud / Phong shaders | |
| Debug views: springs, forces, colliders, trajectories | |
| Fixed-timestep clock, slow motion, replay recorder | |

---

## 1. How we work together

- **I (Claude)** write the code, shaders, editor tools, tests and docs in this repo and push
  them to the working branch.
- **You** pull the branch, open it in Unity, run it, and send back what you see (screenshots,
  Console errors, feelings about how it looks). You also handle things that need an account
  or a GUI: downloading Mixamo assets, importing them, tweaking materials by eye.
- **Scenes are generated from code.** Instead of hand-editing `.unity` files (which merge badly
  and that I can't open), an editor menu `FiFini ▸ Build Scene` builds the stadium, pitch,
  goal, flag, lights and cameras from scripts. Re-running it rebuilds the scene.
- **Headless tests** for the simulation core run with `dotnet test` (no Unity needed), so
  physics regressions are caught before you open the editor.
- **`.meta` files:** Unity creates them when it imports a new file. Commit them after your
  first import of each change, so the asset references stay stable.

Each step below ends with a **checkpoint**: something you can run in Unity and confirm.

---

## 2. Repository layout

```
FiFini/
├─ Assets/
│  └─ _Project/
│     ├─ Core/               # Fifini.Core.asmdef — pure C#, no UnityEngine (noEngineReferences)
│     │   ├─ Math/           # noise, integrators, helpers
│     │   ├─ Cloth/          # particles, springs, constraints, colliders, presets
│     │   ├─ Ball/           # ball state, forces, contacts, shot solver
│     │   ├─ Wind/           # wind field
│     │   ├─ SetPieces/      # rules, positions, sequence state machine (logic only)
│     │   └─ Time/           # fixed-step clock, time scale, replay buffer
│     ├─ Runtime/            # Fifini.Runtime.asmdef — MonoBehaviours bridging Core ↔ Unity
│     ├─ Rendering/          # shaders (.shader/.hlsl), compute (.compute), materials
│     ├─ UI/                 # UI Toolkit (.uxml/.uss) + controllers
│     ├─ Editor/             # Fifini.Editor.asmdef — SceneBuilder, mesh generators, tools
│     ├─ Art/                # Mixamo models, textures, HDRI (Git LFS)
│     └─ Tests/              # Unity PlayMode/EditMode tests
├─ Core.Tests/               # dotnet test project that compiles Assets/_Project/Core/**
├─ Packages/  ProjectSettings/
└─ docs/  (PLAN.md, ARCHITECTURE.md, TECHNIQUES.md, report)
```

---

## 3. Step-by-step plan

### Phase 0 — Project setup

1. Create the Unity 6 LTS URP project at the repo root (**you**, in Unity Hub: template
   "Universal 3D"), commit `Assets/`, `Packages/`, `ProjectSettings/`.
2. Add `.gitignore` (Unity), `.gitattributes` with LFS rules, and `README.md` (**me**).
3. Install packages: Input System, Cinemachine 3, Animation Rigging, Mathematics, Burst,
   Collections, Test Framework (**me** via `Packages/manifest.json`).
4. Create the folder layout and assembly definitions above (**me**).
5. Set up `Core.Tests` (xUnit, .NET 8) that compiles the Core sources, and a GitHub Actions
   workflow that runs it on every push (**me**).
6. Unit conventions: **SI units** (meters, seconds, kg), Y up, pitch origin at the
   **centre of the goal line**, +Z into the pitch, +X toward the corner flag being shown.

✅ *Checkpoint:* project opens without errors; `dotnet test` passes an empty test; CI is green.

### Phase 1 — Simulation core, headless

7. **Fixed-step clock:** physics at 120 Hz, accumulator, `timeScale` for slow motion
   (sims scale their own dt; they don't rely on `Time.timeScale`).
8. **Wind field** `f(x, t) = dir(θ) · speed · (1 + turbulence · fbm(x·s + t·v, t))`
   plus gust fronts that travel downwind. Noise written once and **ported 1:1 to HLSL** so grass
   (GPU) and cloth/ball (CPU) feel the same gust at the same place.
9. **Mass-spring cloth:** particle grid, structural + shear + bending springs, damping,
   pinned particles, Verlet integration with constraint iterations, aerodynamic force per
   triangle (wind relative to cloth velocity, using the triangle normal).
10. **Cloth colliders:** plane (ground), sphere (ball), capsule (posts, player limbs),
    with friction; self-collision skipped (documented limitation).
11. **Ball physics:** gravity, quadratic drag `½ρC_dA|v|v`, Magnus `½ρC_LA r (ω×v)`,
    spin decay, bounce with restitution and tangential friction (spin ↔ slide), rolling
    resistance on grass.
12. **Shot solver:** given kick position, target point in the goal mouth and desired curve,
    find initial velocity + spin with iterative shooting (Newton / damped secant on the miss
    vector). Return the trial paths too (for the debug view).
13. **Replay buffer:** ring buffer of snapshots (ball, cloth particle positions, animation
    time) for scrubbing and slow-mo playback.
14. Tests: energy decreases with damping; pinned particles don't move; a dropped ball
    bounces to `e²·h`; solver hits targets within 2 cm for corner/penalty/free-kick cases;
    determinism (same input → same output).

✅ *Checkpoint:* all Core tests green; a small console report prints the solved shots.

### Phase 2 — Scene foundation

15. **SceneBuilder** editor menu: creates the scene from code.
16. Pitch: regulation markings around the penalty area (goal line, touchline, 6-yd and
    18-yd boxes, penalty spot, arc, corner arc) rendered with a line mask in the
    grass ground shader; mowing stripes.
17. Goal: 7.32 m × 2.44 m frame, posts as capsule colliders; corner flag pole (1.5 m).
18. Lighting: directional "sun"/floodlight with cascaded shadows, HDRI sky, reflection
    probe; URP asset with SSAO, bloom, tonemapping (ACES), color grading.
19. Camera rig: broadcast camera, pitch-side and free-orbit cameras (Cinemachine).
20. Bridge components: `SimulationHost` (runs the Core clock in `Update`) and
    `ClothRenderer` (writes particle positions + normals into a dynamic `Mesh`).

✅ *Checkpoint:* `FiFini ▸ Build Scene` → press Play → lit, empty pitch corner with goal, flag pole
and working cameras.

### Phase 3 — Cloth objects: flag & net

21. Corner flag: cloth pinned on the pole edge, nylon preset, double-sided material.
22. Goal net: cloth pinned to the frame perimeter (back, roof, sides), net material with
    alpha-tested mesh texture, ball ↔ net collision with energy absorption.
23. Material presets as ScriptableObjects: nylon flag, net, cotton shirt, wet shirt.
24. Debug overlays: structural / shear / bending springs colored by strain, pinned points,
    normals.
25. Performance path: move cloth to Burst Jobs (or compute) if CPU cost > ~2 ms/frame.

✅ *Checkpoint:* flag waves with the wind; throwing a test ball into the net makes it bulge and
swing back.

### Phase 4 — Ball

26. Procedural **truncated icosahedron** mesh generator (12 pentagons + 20 hexagons,
    projected to a sphere, beveled seams) plus a PBR material (leather, seams).
27. Ball ↔ ground, posts/crossbar, net (cloth), flag and player-foot contacts.
28. Debug view: trajectory, velocity, and force arrows (gravity, drag, Magnus).

✅ *Checkpoint:* "test kick" key fires the ball at a chosen target; it curves, hits the net and
bounces realistically.

### Phase 5 — Grass

29. Compute shader generates blade instances over the pitch (position, height, width,
    bend stiffness, color variation) in chunks; frustum culling + distance LOD.
30. Blade vertex shader: 3–4 segment curved blade bent by wind (same noise as Core), with
    spring-like recovery.
31. Trample map: a render texture where the ball (and players' feet) stamp a "pushed down"
    direction that slowly recovers → blades part and flatten where the ball rolls.
32. LOD levels: individual blades near the camera → shell-textured grass at mid distance
    → textured ground far away (matches the presentation's history of grass).
33. Grass shading: translucency, ambient occlusion toward the root, specular sheen.

✅ *Checkpoint:* dense moving grass at 60 fps; a rolling ball leaves a path that recovers.

### Phase 6 — Player ⚠ hardest phase

34. **You:** download from Mixamo a footballer-like character and animations: idle, jog,
    run-up, instep kick, penalty kick, side-foot pass, goalkeeper idle, dives L/R,
    wall jump. Export as FBX for Unity.
35. Import as Humanoid; kit edit in Blender if needed (shirt as **separate mesh**; shorts,
    socks, boots stay on the body mesh). PBR kit textures (fictional design + number).
36. Animator controller + `KickSequence`: approach path computed from ball and target,
    run-up with root motion, **animation event at foot contact** → the Core gives the ball
    the solved velocity + spin.
37. Foot IK (Animation Rigging) so the kicking foot meets the ball exactly; planted-foot IK
    next to the ball.
38. **Simulated shirt:** shirt particles follow the skinned shirt mesh with a max-distance
    constraint (stiff near shoulders/collar, free at the hem and sleeves), and collide with
    capsules attached to the chest, spine and arm bones. Wind + motion produce ripples and
    folds. Toggle: our cloth vs Unity Cloth (comparison).

✅ *Checkpoint:* the player runs up and kicks the ball into the chosen spot; the shirt moves
with the run and the wind.

### Phase 7 — Set-piece system

39. Preset definitions (ScriptableObjects): **Corner** (left/right arc), **Penalty** (fixed
    spot, 11 m), **Free kick** (any position outside the box, or inside for indirect).
40. Placement mode: click on the pitch (ray → ground plane) with legal zones highlighted.
41. Target mode: click in the goal mouth (3×3 grid or exact point); options: power,
    curve, height (driven vs chipped).
42. Sequence state machine: `Setup → Aim → RunUp → Contact → Flight → Result → Replay`.
43. **Wall** for free kicks: copies of the player in idle/jump animations, distance
    9.15 m, capsule colliders.
44. **Goalkeeper:** predicts the crossing point, chooses dive animation and timing (with a
    reaction delay setting); saving the ball is optional (difficulty slider).

✅ *Checkpoint:* all three presets can be configured and played from start to replay.

### Phase 8 — Rendering & shading evolution

45. Custom shaders with a global mode switch: **Flat** (normal per triangle), **Gouraud**
    (per-vertex lighting), **Phong** (per-pixel Blinn-Phong), **PBR** (URP Lit). Applied to
    ball, cloth, player and ground.
46. Wireframe overlay (geometry shader alternative: barycentric wireframe shader).
47. Stadium environment: stands, ad boards, floodlights with bloom, light fog / haze.
48. Realism pass: texture detail, line wear, ball scuffs, color grading, motion blur in
    slow motion (optional).

✅ *Checkpoint:* toggling the four shading modes visibly shows the evolution on every object.

### Phase 9 — Focus modes, UI & replay

49. **Focus modes**: Full view, Flag, Net, Player, Ball, Grass. Each one has a Cinemachine
    camera, its debug overlays, and an **info card** explaining the technique (equations,
    parameters, link to the presentation section).
50. UI Toolkit panel: wind (speed, direction dial, turbulence), material & physics
    (stiffness, damping, gravity, drag, presets), set piece (type, placement, target, power,
    curve), rendering (shading mode, overlays, camera), time (slow-mo factor).
51. Replay timeline: scrub, play at 0.1×–1×, markers for kick / net contact / bounce,
    switch focus during replay.
52. HUD: fps/ms, particle/spring/blade counts.

✅ *Checkpoint:* a full demo loop can be done with mouse only, without touching the Inspector.

### Phase 10 — Performance, polish & build

53. Profile (Unity Profiler, Frame Debugger); targets: ≤ 16.6 ms on a mid-range GPU.
54. Quality presets (Low / High): blade density, cloth resolution, shadow distance, SSAO.
55. Bug fixing, edge cases (ball stuck in net, extreme wind, very low stiffness).
56. Builds for Windows (+ macOS/Linux if possible).

✅ *Checkpoint:* stable 60 fps on the High preset on the demo machine; build runs standalone.

### Phase 11 — Documentation & presentation (alongside the other phases)

57. `docs/TECHNIQUES.md`: each technique → equations, implementation, parameters, limits.
58. Mapping table: technique ↔ section of the presentation.
59. Demo script and recorded video (corner → net close-up in slow motion; free kick with
    curve + ball focus showing forces; penalty with player focus showing shirt cloth).
60. Final report and slides.

---

## 4. Scope levels (what to cut if needed)

| Level | Contents |
|---|---|
| **Must-have** | Phases 0–5, Phase 6 steps 34–37 (player kicks, no simulated shirt), Phase 7 steps 39–42, shading modes, slow motion |
| **Target** | + simulated shirt (38), wall (43), goalkeeper (44), focus modes + info cards, replay timeline, stadium realism |
| **Stretch** | Grass LOD with shells (32), comparison with Unity Cloth, weather (rain → wet shirt preset), quality presets, motion blur |

## 5. Main risks and mitigations

| Risk | Mitigation |
|---|---|
| Shirt cloth on an animated body explodes or clips | Max-distance constraint to the skinned mesh, more substeps, capsule colliders; fallback = skinned shirt + wind ripple in the vertex shader |
| I can't run Unity from this environment | Engine-independent core with headless tests; scene generated by code; you send screenshots + Console logs at each checkpoint |
| Kick animation doesn't match ball position | Foot IK + adjusting the approach path; contact triggered by an animation event, not by physics |
| Grass too expensive | Chunk culling, distance LOD, density slider |
| CPU and GPU wind disagree | Single noise definition, ported 1:1, plus a test comparing both on sample points |
| Asset licensing | Mixamo assets are free for projects; fictional kit; credit all assets in the README |

## 6. Open questions (defaults used until answered)

- Team size → plan assumes 1–3 people, plus several AI agents working in parallel (section 7).
- Must it run in a browser? → assumed **no** (desktop build).
- Team experience with Unity → assumed **little**: Phase 0 includes setup instructions.

## 7. Parallel work with several agents

Phases are numbered for reading order, but many can be built at the same time. The work is
split into **stages**; inside a stage, each **workstream** owns its own folders, so agents
working at the same time don't edit the same files.

### Stage A — Foundation (one agent, everything else waits for it)
- Phase 0 (scaffold, packages, asmdefs, test project, CI).
- `docs/CONTRACTS.md` + the Core interfaces every workstream codes against:
  `SimClock`, `IWindField` (with a first working implementation), `ClothSystem` API,
  `BallState`/`BallSimulator` API, `ISimSnapshot` (replay), `SimSettings` (all tweakable
  parameters), collider types.

### Stage B — Independent systems (up to 6 agents in parallel)

| Workstream | Phases / steps | Owns |
|---|---|---|
| **B1 Cloth** | 9–10, 21–25 | `Core/Cloth`, `Runtime/Cloth`, cloth debug overlays |
| **B2 Ball** | 11–12, 26–28 | `Core/Ball`, `Editor/BallMesh`, `Runtime/Ball` |
| **B3 Wind + Grass** | 8 (HLSL port), 29–33 | `Core/Wind`, `Rendering/Grass` |
| **B4 Scene** | 15–20, 47 | `Editor/SceneBuilder`, `Rendering/Pitch`, lighting, cameras |
| **B5 Shading** | 45–46 | `Rendering/Shading` (Flat / Gouraud / Phong / wireframe) |
| **B6 UI + Replay** | 13, 50–52 | `UI/`, `Core/Time` replay buffer, HUD |

### Stage C — Features that combine systems (up to 3 agents in parallel)

| Workstream | Phases / steps | Needs |
|---|---|---|
| **C1 Player + shirt** | 34–38 | B1, B4, Mixamo assets imported by you |
| **C2 Set pieces** | 39–44 | B2, B4 (wall/keeper also need C1's character setup) |
| **C3 Focus modes** | 49, 48 | B1–B6 |

### Stage D — Integration (one agent)
- Phase 10 (performance, quality presets, builds) and final pass on Phase 11 docs.

### Rules for every agent
1. Read `docs/PLAN.md` and `docs/CONTRACTS.md` first; change a contract only through the
   integration branch, never inside a workstream branch.
2. Work on its own branch (`ws/<id>-<name>`, e.g. `ws/b1-cloth`), only in the folders it owns.
3. `dotnet test` must pass before pushing; add tests for every Core change.
4. Open a pull request into the integration branch, describing what to check in Unity.
5. You run the checkpoint in Unity after merging; failures go back to that workstream.
