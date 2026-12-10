# FiFini Game — refactor plan (branch `scoreHero`)

Turn the set-piece simulator into an arcade shooting game in the style of mobile free-kick games
(our own name, art, levels and UI — nothing copied from an existing game). `main` stays the course demo;
everything here happens on `scoreHero`.

---

## 0. Decisions

| Topic | Decision |
|---|---|
| Platform | Desktop (Windows/macOS/Linux), mouse + keyboard |
| Goal | Game experience and fluidity first, realism second. Target: **stable 60 fps (p95 frame ≤ 16.6 ms) in a build** |
| Demo features | Removed completely: control panel, focus modes + info cards, shading modes (Flat/Gouraud/Phong), wireframe, debug overlays, free-fly/free-orbit cameras, test keys |
| Kept as they are | Corner-flag cloth and goal-net cloth physics, ball physics (drag, Magnus, bounces), wind |
| Cheaper | Grass (no per-blade simulation), player shirt (no cloth simulation) |
| Scoring | Score = **goals scored**. No bonuses, no high-score saving |
| Lives | **3 lives** per run. Game over at 0 → restart from level 1 |
| Structure | **Levels with targets** (see § 2) |

---

## 1. What the benchmark says (`FiFini-benchmark-High-20261209-221441.csv`)

Median per segment:

| Segment | Frame ms | CPU ms | Sim ms | Sim steps/frame | Grass blades |
|---|---|---|---|---|---|
| free kick + wall | 210 | 213 | 201 | 8 | 12 k |
| corner | 212 | 211 | 201 | 8 | 0 |
| focus net / player / grass | 208–210 | 208–211 | 200 | 8 | 190–310 k |
| slow motion 0.25× | 31 | 31 | 25 | 1 | 212 k |
| replay (no simulation) | 22 | 22 | 0 | 0 | ~0 |

Conclusions:

1. **The bottleneck is the CPU simulation, not grass or rendering.** One physics step costs ~25 ms
   (budget at 120 Hz: 8.3 ms). The clock falls behind, runs its maximum of 8 steps every frame and the frame
   becomes 200 ms (~5 fps). Frame time doesn't change with the grass blade count (0 → 300 k blades: same 210 ms).
2. Even with no simulation (replay) the frame costs 22 ms (~45 fps): rendering + per-frame scripts also
   need trimming to reach 60 fps.
3. 25 ms/step is suspicious. Headless (.NET 8, this repo's Core): goal net (843 particles) = 0.51 ms/step,
   corner flag (320 particles) = 0.19 ms/step. The other ~1170 cloth particles are the shirt, colliding with
   body capsules. Likely causes: the benchmark ran **in the Editor** (Mono, debug code optimisation — often
   5–10× slower than a build), the shirt cloth, and whatever else runs per step (players, wall, keeper).
   The GPU column is empty, so GPU time wasn't measured.

So the performance phase starts by measuring in a **Release build**, then removes the shirt cloth, lets the
net sleep when the ball is far, and makes sure a slow frame can never trigger the 8-step spiral again.

---

## 2. Game design (v1)

**Run:** level 1 → level N, 3 lives, score = total goals in the run.

**Level:** one set-piece situation + a target, for example:
- "Score 2 of 3 penalties" (keeper difficulty grows with level)
- "Score this free kick" (wall of 3–6, 18–30 m out)
- "Score from a direct corner" (strong wind)
- "Score in the highlighted zone" (top corner, upper band or one side of the goal glows; a goal elsewhere doesn't count for the target)

Every goal adds 1 to the score, whether or not the level target is met.
**Every shot of a level is played** (extra goals keep scoring); the target is checked after the last shot.
Failing a level target costs **1 life** and the level restarts. 0 lives = game over screen → new run.
Levels are data (`LevelDefinition`): set-piece type, ball position, shots allowed, goals needed,
optional target zone, wall size, keeper skill, wind.

**Shot input (swipe):** press on the ball, drag, release.
- Drag direction → aim; drag length/speed → power; bend of the drag path → curve (side spin);
  vertical part → height/top spin. Shown as a trail while dragging.
- Short run-up animation → foot contact → ball launched with the velocity + spin from the swipe.

**Flow per shot:** `Ready → Aim (swipe) → RunUp → Flight → Result (GOAL / SAVED / POST / MISS, ~1.5 s)
→ next shot`. Reset to the next shot in under 1 s. Optional short goal replay (Phase 3).

**Cameras:** behind-the-ball aim camera → smooth follow during the flight → goal-side camera on a goal.

---

## 3. Workflow on `scoreHero`

- **`scoreHero` is the integration branch** of this refactor (it plays the role `main` has in `CLAUDE.md`):
  agent branches are `ws/g<phase><letter>-<name>` from `scoreHero`, pull requests go into `scoreHero`.
  Contracts change only on `scoreHero`, through the Phase 0 task or a Phase 4 integration task.
- All other `CLAUDE.md` rules still apply: Core without UnityEngine, C# 9, `dotnet build Core.Compat` +
  `dotnet test Core.Tests` before every push, tests for every Core change, scenes only from `ISceneBuildStep`,
  no hand-made `.meta` files, no real clubs/brands/players.
- New folders for the game (ownership in § 5):
  `Core/Game`, `Runtime/Game`, `Editor/Game`, `Assets/_Project/UI/Game`, `Tests/EditMode/Game`.
- Agents in the same phase never edit the same files. Each task below lists what it owns. When a task needs
  a change elsewhere, it writes it in its PR and the Phase-end integration applies it.
- After each phase you merge the PRs, run **FiFini ▸ Build Scene**, play, and run the benchmark in a build.

---

## 4. Phases and agent tasks

### Phase 0 — Contracts and setup (1 agent, everything else waits)

**G0 — Game contracts** (owns `CLAUDE.md`, `docs/`, `Core/Settings`, `Core/Time`, `Runtime/Shared`, `Editor/Shared`)
- Update `CLAUDE.md` and `docs/CONTRACTS.md` for `scoreHero` (§ 3), mark `docs/PLAN.md` as the original
  demo plan, add the new ownership table (§ 5).
- Declare the new Core contracts as stubs with doc comments (implemented in Phase 2):
  - `Core/Game`: `ShotSwipe` (sampled screen/pitch points + timestamps), `ShotIntent` (direction, power 0..1,
    curve −1..1, lift 0..1), `IShotMapper.Map(ShotSwipe) → ShotIntent`, `ShotIntent → (velocity, spin)` mapping
    signature, `LevelDefinition`, `LevelTarget`, `IGameSession` (lives, goals, level index, shot index, events
    `ShotResolved`, `LevelCompleted`, `LevelFailed`, `GameOver`), `GamePhase` enum.
  - `Runtime/Game`: `IGameDirector` (`Session`, `Paused`, `StartRun()`, `ReturnToMenu()`) and
    `GameDirectorLocator.Current`. The HUD reads `IGameSession` directly (no separate `IGameHud`).
- Mark the demo-only `SimSettings` members (`Shading`, `Focus`, `Overlays`) and the enums `ShadingMode`,
  `FocusTarget`, `DebugOverlays` as deprecated in `CONTRACTS.md`; G1a deletes them with their users.
  *(Done: documented, not `[Obsolete]`, since `Core.Compat` treats warnings as errors.)*
- `SimClock`/`SimulationHost`: lower the default `MaxStepsPerAdvance` to 3, so an overloaded frame slows the
  simulation down slightly instead of spiralling to 5 fps. Tests in `ClockTests.cs`.
- `BenchmarkRunner` CSV: add `is_editor` and `build_type` columns (G0 may touch `Runtime/Diagnostics` for this).

✅ Checkpoint: Core builds and tests pass; project still opens and plays as before.

---

### Phase 1 — Strip the demo + performance (4 agents in parallel)

**G1a — Remove the demo layer** (owns `Runtime/UI`, `Editor/UI`, `Assets/_Project/UI` (except `UI/Game`),
`Runtime/Focus`, `Editor/Focus`, `Core/Focus`, `Runtime/Shading`, `Editor/Shading`, `Rendering/Shading`,
`Runtime/Replay`, `Runtime/Scene/FreeFlyCamera.cs`, `Runtime/Scene/FreeOrbitCamera.cs`, `Runtime/Scene/SceneInput.cs`,
`Runtime/Cloth/ClothDebugOverlay.cs`, `Runtime/Grass/WindDebugOverlay.cs`, `Editor/Cloth/ClothPresetMenu.cs`,
`Runtime/Ball/BallTestKick.cs`, `Runtime/Player/PlayerTestInput.cs`)
- Delete the control panel (`FifiniPanel.uxml`, `FifiniUIController`, `DirectionDial`, `UIInput`, `SceneHooks`),
  focus modes and info cards, shading-mode switcher and keywords, wireframe overlay, debug overlays,
  free cameras, test keys, and their scene build steps.
- Materials that use `Fifini/Shaded` switch to URP Lit / Simple Lit. The `FIFINI_SHADING_*` keyword variants in
  other folders' shaders are removed by their owners in this phase: pitch, stands, grass → G1d; net, flag → G1b
  (fewer shader variants, faster build and load).
- Delete the obsolete `SimSettings` members and enums marked by G0, and their tests.
- Keep `HudStats`/perf HUD (F9) as a dev tool, moved into `Runtime/Diagnostics`.
- The replay controller and its UI go. `Core/Time/Replay*` stays (Phase 3 may reuse it for goal replays).
- ✅ Project compiles, scene builds, set pieces still play via the existing director (keyboard), no panel.

**G1b — Cloth performance, flag + net unchanged in look and feel** (owns `Core/Cloth`, `Runtime/Cloth`, `Editor/Cloth`)
- First measure in a **Release build** per system (`SystemTimings`): flag, net, shirt, ball, others.
- Net **sleeping**: the net stops stepping when the ball is farther than ~3 m from the goal and its kinetic
  energy is below a threshold; wakes as soon as the ball comes near. Same for the flag when the wind is
  calm (rare; mostly it keeps waving).
- Remove the `FIFINI_SHADING_*` variants from the cloth shaders (see G1a).
- Cheaper per step without changing the motion: reuse wind samples longer (`WindRefreshSteps`), normals only
  once per rendered frame instead of every step, skip friction/contact work when no collider is near.
- If the net or flag still costs > 1 ms/frame in a build: port the spring solver to a Burst job in `Runtime/Cloth`
  (Core keeps the reference implementation and the tests compare both).
- Tests: sleeping net wakes and reacts exactly like an awake net to the same shot (positions within 1 mm).
- ✅ Net + flag ≤ 1.5 ms per frame in a build during a shot; no visible difference.

**G1c — Shirt without cloth simulation** (owns `Core/Player`, `Runtime/Player`, `Editor/Player`, `Rendering/Player`)
- Remove `PlayerShirtCloth` / `ShirtCloth` from the runtime: the shirt becomes a normal skinned mesh.
- Cheap motion: a small vertex-shader ripple driven by wind (`FifiniNoise.hlsl`) and the player's speed,
  stronger at the hem and sleeves (mask in vertex colour or UV).
- Body capsules stay only where the ball needs them (keeper hands/body, wall players).
- Check the per-step cost of `PlayerCharacter`, `KickSequence`, foot IK, wall and keeper; move anything that
  doesn't need 120 Hz to `Update`.
- ✅ No shirt particles in the HUD counts; shirt still moves a little with run and wind.

**G1d — Grass and rendering budget** (owns `Runtime/Grass`, `Editor/Grass`, `Rendering/Grass`, `Core/Wind/Grass`,
`Runtime/Scene` (except files owned by G1a), `Editor/Scene`, `Rendering/Pitch`, `Rendering/Environment`,
`Editor/Diagnostics`, `Core/Settings/SimQualityPreset.cs`)
- Remove the `FIFINI_SHADING_*` variants from the pitch, stand and grass shaders (see G1a).
- Grass: replace the per-blade compute grass with **shell grass** (few layers, wind sway from the shared noise,
  no trample compute) near the goal + textured ground elsewhere. Keep the mowing stripes and pitch lines.
- One "Game" quality preset instead of Low/High: 2048 shadow map, 2 cascades, ~60 m shadow distance,
  no SSAO, MSAA 2× (or FXAA), bloom on, additional lights only where visible.
- Stadium: merge static meshes / enable static batching / GPU instancing for stands and ad boards; check
  draw calls with the Frame Debugger.
- ✅ Frame ≤ 10 ms with the simulation paused, in a build.

**Phase 1 checkpoint (you):** build the scene, make a Release build, run `-fifiniBenchmark`:
p95 frame ≤ 16.6 ms during shots. Send the CSV.

---

### Phase 2 — Core gameplay (4 agents in parallel)

**G2a — Swipe shot input** (owns `Core/Game/Shot*`, `Runtime/Game/Input/`, `Core.Tests/GameShot*Tests.cs`)
- `SwipeShotMapper : IShotMapper`: swipe → `ShotIntent` (direction from the start/end in pitch space,
  power from length and speed, curve from the signed deviation of the path from its chord, lift from vertical motion).
- `ShotIntent → (velocity, spin)` using `BallParams`: power → 18–32 m/s, curve → side spin, lift → launch angle
  + top/back spin. Clamp to shots that are physically sensible.
- Runtime: mouse capture on the ball (Input System), trail line while dragging, cancel with right click / Esc.
- Tests: straight swipe → no side spin; mirrored swipe → mirrored spin; longer/faster → more power;
  a reference swipe hits the goal mouth with `BallSimulator.Predict`.

**G2b — Game rules and levels** (owns `Core/Game/Game*`, `Core/Game/Level*`, `Core.Tests/GameRules*Tests.cs`)
- `GameSession : IGameSession`: run state machine (`Menu → LevelIntro → Playing → LevelComplete / LevelFailed → GameOver`),
  3 lives, total goals, shots left, target check (`LevelTarget`: goals needed of shots allowed, optional zone).
- `LevelCatalog`: 12–15 levels with a difficulty curve (penalty → free kicks with growing walls and keeper
  skill → corners and wind → zone targets).
- Pure Core, deterministic; uses `ShotOutcome` from `ShotOutcomeTracker` as input.
- Tests: life lost on failed target, game over at 0, goals always counted, zone goals, level progression.

**G2c — Shot flow (director)** (owns `Runtime/SetPieces`, `Core/SetPieces` logic files, `Runtime/Game/GameDirector.cs`, `Editor/Game`)
- `GameDirector : IGameDirector` (registers in `GameDirectorLocator`): drives the `IGameSession`; for each shot places ball, kicker, keeper and wall from the
  `LevelDefinition`, waits for the swipe, triggers the run-up (`ISetPieceKicker`), launches the ball at foot
  contact with the mapped velocity/spin, reports the outcome, resets in < 1 s.
- Simplify `SetPieceDirector` to what the game needs (no placement mode, no target clicking, no UI hooks).
- Keeper skill per level (`GoalkeeperBrain` reaction delay / reach); wall size per level.
- Scene build step for the game objects (`Editor/Game`, order range 1100–1199).

**G2d — Game cameras** (owns `Runtime/Scene/CameraRig.cs`, `Runtime/Scene/CameraFocusPoint.cs`, `Editor/Scene/CameraRigBuildStep.cs`, `Runtime/Game/Cameras/`)
- Three Cinemachine cameras: aim (behind the ball, framing ball + goal), flight (follows the ball with damping),
  goal (side/behind the net, catches the net bulge). Short blends (0.3–0.6 s), no hard cuts during aim.
- Driven by `GamePhase` events (no polling of the old focus/UI state).

**Phase 2 checkpoint (you):** play level 1–3 with the mouse: swipe, kick, goal/save, lives and goal count
change correctly (shown in the Console/perf HUD until Phase 3).

---

### Phase 3 — HUD, menus and game feel (3 agents in parallel)

**G3a — HUD and menus** (owns `Assets/_Project/UI/Game`, `Runtime/Game/UI/`, `Editor/Game/UI*`)
- UI Toolkit: main menu (Play, Quit), level intro card (level number + target text), HUD (goals, 3 hearts,
  shots left, target progress), result banners (GOAL / SAVED / POST / MISS), level complete, level failed
  (−1 life), game over (total goals, Play again), pause (Esc).
- Reads only `GameDirectorLocator.Current.Session` (`IGameSession`) and its events.

**G3b — Game feel** (owns `Runtime/Game/Feel/`, `Rendering/Game/`, `Art/Audio` (with the assets you provide))
- Ball trail during flight, small camera shake on post hits, brief slow-motion (`SimSettings.TimeScale`) when the
  ball crosses the line, goal flash; optional 3 s goal replay reusing `ReplayRecorder`.
- Audio: kick, net, post, crowd loop + cheer, whistle (you download free-licensed sounds; agent wires them).

**G3c — Level content and zones** (owns `Core/Game/LevelCatalog*` data after G2b merges, `Runtime/Game/Zones/`)
- Target-zone visuals in the goal mouth (glowing panel), wind indicator for windy levels.
- Tune the 12–15 levels by playing notes you send (difficulty, keeper skill, wall sizes, positions).

**Phase 3 checkpoint (you):** full run from the menu to game over with mouse only; screenshots of HUD and banners.

---

### Phase 4 — Integration, cleanup, build (1 agent)

**G4 — Integration** (may touch any folder, minimal changes, listed in the PR)
- Remove dead code left by the refactor (unused set-piece placement code, old benchmark segments → new
  "game run" segments), update `README.md`, `CONTRACTS.md`, this plan.
- Final perf check with the benchmark in a build (60 fps target), fix regressions.
- Windows build (+ macOS/Linux if possible) with `Editor/Build`.

✅ Final: standalone build, full run at 60 fps, all Core tests green.

---

## 5. Ownership on `scoreHero` (additions to `CONTRACTS.md` § 7)

| Area | Folders |
|---|---|
| G-Core game rules | `Core/Game` (G0 stubs → G2a shot files, G2b game/level files, G3c level data) |
| G-Runtime game | `Runtime/Game` (`Input/` G2a, `GameDirector.cs` G2c, `Cameras/` G2d, `UI/` G3a, `Feel/` G3b, `Zones/` G3c) |
| G-Editor game | `Editor/Game` (scene steps order 1100–1199) |
| G-UI | `Assets/_Project/UI/Game` |
| Tests | `Core.Tests/Game*Tests.cs`, `Tests/EditMode/Game/` |

## 6. Parallelism at a glance

| Phase | Agents in parallel | Depends on |
|---|---|---|
| 0 | G0 | — |
| 1 | G1a, G1b, G1c, G1d | G0 |
| 2 | G2a, G2b, G2c, G2d | G0 (contracts); G2c also needs G1a merged (old director hooks removed) |
| 3 | G3a, G3b, G3c | Phase 2 merged |
| 4 | G4 | Phase 3 merged |

G2a and G2b are pure Core and can start as soon as G0 merges, in parallel with Phase 1.

## 7. Risks

| Risk | Mitigation |
|---|---|
| Build is still slow after Phase 1 | Measure per system first (G1b); Burst port of the cloth solver is the fallback |
| Swipe feels imprecise | Tune the mapping with tests + your play notes; show the predicted curve for the first levels only |
| Removing the shading keywords breaks shaders | G1a removes them in one PR and lists every shader touched; you check each material in Unity |
| Many deletions in Phase 1 collide with G2c | G2c starts after G1a is merged |
