# FiFini — Contracts

The shared interfaces, conventions and folder ownership that every workstream codes against.
Changing anything listed here requires a change on the integration branch first (`scoreHero` for the game
refactor, see `CLAUDE.md` and `docs/GAME_PLAN.md`).

## 1. Conventions

| Topic | Rule |
|---|---|
| Units | SI: metres, seconds, kilograms, radians for spin (rad/s), degrees only in user-facing settings |
| Axes | Y up. Origin = centre of the goal line. +Z into the pitch. +X toward the simulated corner flag |
| Core ↔ Unity | `System.Numerics.Vector3` components map 1:1 to `UnityEngine.Vector3` (`NumericsBridge`) |
| Time | Physics steps at **120 Hz** through `SimClock`. Slow motion = `SimSettings.TimeScale`. Never `Time.deltaTime` / `Time.timeScale` inside a simulation |
| Language | C# 9 everywhere (Unity's compiler). Core has **no UnityEngine reference** |
| Randomness | Deterministic: noise is hash-based; use seeded `System.Random` if needed |
| Naming | Namespaces `Fifini.Core.*`, `Fifini.Runtime.*`, `Fifini.EditorTools.*`, shaders `Fifini/<Name>` |

Pitch dimensions are in `Core/SetPieces/PitchGeometry.cs` (IFAB values). Use them, don't hard-code numbers.

## 2. Assemblies

| Assembly | Folder | References | Notes |
|---|---|---|---|
| `Fifini.Core` | `Assets/_Project/Core` | — | Pure C#, tested by `Core.Tests` (dotnet) |
| `Fifini.Runtime` | `Assets/_Project/Runtime` | Core, URP, Cinemachine, Input System, Animation Rigging, Mathematics, Burst, Collections | MonoBehaviours |
| `Fifini.Editor` | `Assets/_Project/Editor` | Core, Runtime, URP | Editor-only tools, scene build steps |
| `Fifini.Tests.EditMode` | `Assets/_Project/Tests/EditMode` | Core, Runtime, test runner | Tests that need Unity |

Game UI scripts live under `Runtime/Game/UI` (same assembly) with `.uxml`/`.uss` files in `Assets/_Project/UI/Game`
(Phase 3). The demo control panel (`Runtime/UI`, `Editor/UI`, `FifiniPanel.uxml`) was removed by G1a.

## 3. Core API (stable members)

### Time — `Fifini.Core.Time`
- `ISimulated.Step(float dt, float time)`: called once per fixed step.
- `IReplayable { string ReplayId; int StateSize; WriteState(Span<float>); ReadState(ReadOnlySpan<float>) }`
  — state size must stay constant while recording.
- `SimClock(fixedDt, maxSteps)`: `Register/Unregister`, `Advance(realSeconds) → steps`, `StepOnce()`,
  `TimeScale`, `Paused`, `Time`, `StepCount`, `Alpha` (render interpolation), event `AfterStep(dt, time)`, `Reset()`.
  - (D) Non-finite or negative real deltas and time scales advance nothing; when `MaxStepsPerAdvance` is hit the
    rest of the backlog is dropped (counted in `DroppedSteps`) instead of piling up (spiral-of-death guard).
  - (G0) `SimClock.DefaultMaxStepsPerAdvance = 3` (was 8): real time down to 40 fps at 120 Hz, below that the
    simulation runs slightly slower than real time. `SimulationHost` exposes it as `maxStepsPerFrame`.
  - (D) `StepObserver` (`ISimStepObserver { BeforeStep(system); AfterStep(system) }`): called around every
    system's step; the runtime uses it for per-system ProfilerMarkers and timings.

### Wind — `Fifini.Core.Wind`
- `IWindField.Sample(Vector3 position, float time) → Vector3` (m/s).
- `WindSettings`: `Speed`, `DirectionDegrees` (0° = +Z, 90° = +X, direction the wind blows **toward**),
  `Turbulence` (0..1), `NoiseScale`, `GustAdvection`, `Evolution`, `DirectionJitterDegrees`.
- `NoiseWindField` = reference implementation. **GPU copy:** `Rendering/Shared/FifiniNoise.hlsl`
  (`FifiniWind(position, time)`, globals `_FifiniWind*`, `_FifiniSimTime`, uploaded by `WindShaderGlobals`).
  Any change must be made in both files in the same pull request.

### Physics — `Fifini.Core.Physics`
- `PhysicsEnvironment`: `Gravity`, `AirDensity`, `DragMultiplier`, `Wind`, `WindAt(p, t)`. One shared
  instance lives in `SimSettings.Physics`.
- `ICollisionShape.Intersect(point, radius, out normal, out depth)`, `SurfaceVelocity(point)`, `Friction`.
  Implementations: `PlaneShape`, `SphereShape` (`Center`, `Radius`, `Velocity`),
  `CapsuleShape` (`A`, `B`, `Radius`, `VelocityA/B`). Shapes are mutable: move them each frame.

### Cloth — `Fifini.Core.Cloth`
- `ClothSystem : ISimulated, IReplayable`
  - Create: `new ClothSystem(id, resX, resY, restPositions, settings, env)` or `ClothSystem.CreateGrid(...)`.
  - Read: `Positions`, `Normals`, `Triangles`, `Springs` (`A`, `B`, `RestLength`, `Type`), `InverseMass`,
    `ResolutionX/Y`, `Index(i, j)`, `Strain(spring)`, `TotalKineticEnergy(dt)`.
  - Control: `Pin(index)`, `IsPinned`, `SetPinTarget(index, pos)` (moving anchors),
    `Colliders` (list of `ICollisionShape`), `Settings`, `Environment`, `Enabled`, `ResetToRest()`.
  - (D) `IterationScale` (default 1): multiplies `Settings.Iterations` (quality preset), result clamped 1–64.
  - Event `Contact(particleIndex, shape, normal, normalSpeed)` → used to transfer the ball's momentum to the net.
  - (G1b) Sleeping (opt-in): `AllowSleep`, `IsSleeping`, `SleepSpeedThreshold`, `SleepDelay`, `WakeDistance`,
    `WakeLookahead`, `WakeWindChange`, `SleepMaxWindSpeed`, `KeepAwakeConditions`, `SleptSteps`, `Wake()`, `Sleep()`,
    event `SleepChanged(bool)`. A sleeping cloth skips its step; it wakes when a moving collider comes near, a pin
    moves, the wind changes, a keep-awake condition holds, or on reset / replay read / new `Settings` or `Environment`.
  - (G1b) `BoundsMin`/`BoundsMax` (colliders that can't reach them are skipped), `NormalsDirty` + `EnsureNormals()`
    (normals once per rendered frame), `StateVersion` + `NotifyPositionsChanged()` (call it after writing
    `Positions` from outside, so renderers re-upload and the cloth wakes).
  - Runtime: `ClothComponent.AllowSleep` (net and flag sleep by default), protected virtual `ConfigureSleep`.
- `ClothSettings` (`Density`, `StructuralStiffness`, `ShearStiffness`, `BendStiffness`, `Damping`, `Iterations`,
  `DragCoefficient`, `LiftCoefficient`, `ParticleRadius`, `ImpactAbsorption`) and `ClothPresets`
  (`NylonFlag`, `GoalNet`, `CottonShirt`, `WetShirt` — the shirt presets are no longer used by the scene).

### Ball — `Fifini.Core.Ball`
- `BallParams` (mass, radius, `DragCoefficient`, `MagnusScale`, `SpinDecay`, restitutions, frictions, rolling).
- `BallState { Position, Velocity, AngularVelocity, Orientation }`, `BallForces { Gravity, Drag, Magnus, Total }`.
- `BallSimulator : ISimulated, IReplayable`: `State`, `Params`, `Environment`, `Obstacles` (goal frame, pole),
  `Shape` (sphere synced every step — add it to the net/flag `Colliders`), `Place(pos)`,
  `Kick(velocity, angularVelocity)`, `ApplyImpulse(impulse)`, `LastForces`, `OnGround`, `GroundHeight`,
  (D) `RecoveryCount` (a non-finite state is reset to rest at the last finite position),
  events `Bounced(point, normal, speed)` and `Kicked(state)`.
  Static helpers: `StepState(ref state, dt, time, params, env, out forces)` (free flight),
  `Predict(start, params, env, startTime, duration)`.
- `IShotSolver.Solve(ShotRequest, BallParams, PhysicsEnvironment) → ShotSolution`
  (`Velocity`, `AngularVelocity`, `FlightTime`, `MissDistance`, `Converged`, `TrialPaths`).
  `ShotRequest { Start, Target, Speed, SideSpin, TopSpin, StartTime }`. Magnus force = ω × v
  (ω along +Y and ball moving toward +Z → curves toward +X).
  Baseline: `BallisticShotSolver` (vacuum). B2 delivers the real solver behind the same interface.

### Set pieces — `Fifini.Core.SetPieces`
- `PitchGeometry` constants and helpers (`GoalMouthPoint(u, v)`, `InsidePenaltyArea`, `PenaltySpot`, corners).
- `SetPieceType`, `CornerSide`, `SequencePhase` (`Setup → Aim → RunUp → Contact → Flight → Result → Replay`),
  `ShotOutcome`, `ShotStyle`, `SetPieceConfig`.
- C2 logic (stable since stage C): `SetPieceRules` (legal zones, snapping), `FreeKickWall` (9.15 m wall),
  `SetPieceSequence : ISimulated` (the phase machine), `GoalkeeperBrain` / `KeeperAction { Stay, DiveLeft,
  DiveRight, Jump }`, `ShotOutcomeTracker`, `ShotPlanner`.
  - `GoalkeeperBrain.SaveChance(skill, difficulty)` = skill^k: easy balls (near him or slow) are saved by almost any keeper,
    skill decides the ones at the edge of his reach. 0 = never saves, 1 = saves everything reachable. When he is beaten by
    a ball in reach, `KeeperDecision.Intercept` stays short of it (`BeatenShortfall`). `StartDelay` is at least the reaction
    but later for slow or far balls, so the hands arrive with the ball; spare time is used for side steps (`StepSpeed`).
    `ReactToDeflection(ref decision, ball, …)` plans again when the ball comes off the wall, unless he is already diving.
  - (G2c) `ShotOutcomeTracker.CrossedGoalLine` / `GoalLinePoint` (ball centre where it last crossed z = 0 toward the
    goal, interpolated between steps) and static `TryCrossPlaneZ(prev, cur, planeZ, out point)`. The game turns a goal's
    `GoalLinePoint` into `ShotResult.GoalMouthUv` with `GoalZone.ToGoalMouthUv`.

### Player — `Fifini.Core.Player` (C1)
- Pure math behind the player: `KickClipProfile`, `KickApproachPlanner` / `ApproachPath` / `KickPlan`,
  `FootContactDetector`, `TwoBoneIkSolver`, `ShirtMeshBuilder`, `ShirtMotion`, `ReplayAnimState`.
- (G1c) **No shirt cloth simulation.** `ShirtClothTopology` and `ShirtMaxDistance` are deleted (with the runtime
  `PlayerShirtCloth`, `PlayerShirtRenderer`, `UnityClothShirt`). The shirt is a plain skinned mesh drawn with
  `Fifini/Shirt` (`Rendering/Player/FifiniShirt.shader`): a vertex ripple from `FifiniWind` and the player's speed,
  weighted by `ShirtMeshData.Stiffness` (= mesh UV2.x, 0 collar … 1 hem/cuffs). Runtime `PlayerShirt` measures the
  speed per frame on simulated time (`ShirtMotion`) and sets `_ShirtSpeed` / `_ShirtRippleScale` through a
  MaterialPropertyBlock. Kit/body materials use URP Lit.
- (G1c) `PlayerCharacter` animates **once per rendered frame** up to `SimClock.Time`; it animates every fixed step only
  while `FixedStepAnimation` is on (`KickSequence` sets it from the run-up until foot contact, so the contact lands on
  an exact step). `BodyCapsules` is no longer added to the players (nothing collides with it); the ball collides with
  the set-piece director's own keeper/wall shapes.

### Settings — `Fifini.Core.Settings`
- `SimSettings`: the single source of truth for every tweakable value (`Physics`, `Wind`, `Ball`, cloth
  presets `Flag`/`Net`, `TimeScale`, `Paused`, `SetPiece`, `Quality`). (Phase 1 removed `Shirt` and `GrassDensity`.) The game writes it;
  systems read it every step (no caching of values).
- Enums: `SimQuality`.
  - **(G1a) Removed on `scoreHero`:** `SimSettings.Shading`, `Focus`, `Overlays`, `Has(...)` and the enums
    `ShadingMode`, `FocusTarget`, `DebugOverlays` (demo-only: shading modes, focus modes, debug overlays).
- (D) `SimQualityPreset.For(level)` / `Shared(level)`: what Low/High mean — `Grass` (`GrassQualityProfile`),
  cloth `ClothIterationScale`, `FlagResolutionScale`, `NetCellSizeScale`, and URP
  `ShadowDistance`, `ShadowCascades`, `ShadowResolution`, `SoftShadows`, `SoftShadowQuality`, `Ssao`, `Msaa`,
  `RenderScale`, `AdditionalLightsPerObject`, `Bloom`, `PostExtras`, (G1d) `Cascade2Split`, `DepthTexture`.
  (G1d) High = the game preset (2048 shadow map, 2 cascades, 60 m, soft shadows low, no SSAO, MSAA 2×); Low is cheaper.
  `GrassQualityProfile`: `ShellCount`, `StrandsPerMetre`, `ShellFadeDistance`, `CellSize` (shell grass).

### Game (G) — `Fifini.Core.Game` (declared by G0; implementations per `docs/GAME_PLAN.md`)
- `GamePhase { Menu, LevelIntro, Aim, RunUp, Flight, Result, LevelComplete, LevelFailed, GameOver }` (pause is a
  flag, not a phase). `GameRules.StartingLives = 3`.
- `IGameSession` (G2b implements `GameSession`): `Levels`, `Phase`, `Lives`, `Goals` (the score: every goal counts),
  `LevelIndex`, `CurrentLevel`, `ShotIndex`, `ShotsLeft`, `TargetGoals`; `StartRun()`, `BeginShots()`,
  `SetShotPhase(RunUp|Flight)`, `ReportShot(ShotResult)`, `Continue()`, `ReturnToMenu()`; events `PhaseChanged(old, new)`,
  `ShotResolved(result)`, `LevelCompleted(level)`, `LevelFailed(level, livesLeft)`, `GameOver(totalGoals)`.
  Every shot of a level is played; the attempt is decided after its last shot (`IsTargetReached` / `IsTargetLost`
  tell early how it will end). Failing a level target costs one life and restarts the level; 0 lives = game over.
  `LevelDefinition.MaxWallPlayers` = `FreeKickWall.MaxPlayers` (6).
- `ShotResult { Outcome (ShotOutcome), GoalMouthUv, IsGoal }`, `ShotResult.Goal(uv)`, `ShotResult.Miss(outcome)`.
- `LevelDefinition` (`Id`, `Title`, `Type`, `Corner`, `BallPosition`, `ShotsAllowed`, `Target`, `WallPlayers`,
  `Goalkeeper`, `KeeperSkill`, `KeeperReaction`, `WindSpeed`, `WindDirectionDegrees`, `Validate()`),
  `LevelTarget { GoalsNeeded, Zone }`, `GoalZone { UMin, UMax, VMin, VMax; Contains(uv); IsValid; ToGoalMouthUv(point) }`
  — u, v as in `PitchGeometry.GoalMouthPoint`.
- Shot input: `SwipeSample { Screen (÷ screen height, origin bottom-left), Time }`, `ShotSwipe` (`Add`, `Duration`,
  `Chord`, `PathLength`), `ShotIntent { Direction, Power 0..1, Curve −1..1 (+ = kicker's right), Lift 0..1; Clamped() }`,
  `ShotContext { BallPosition, AimForward, ScreenRight; BehindBall(pos) }`, `ShotLaunch { Velocity, AngularVelocity }`,
  `IShotMapper.Map(swipe, context) → ShotIntent`, `IShotLaunchModel.ToLaunch(intent, context, ball) → ShotLaunch` (G2a).
- (G2c) `LevelShotTuning`: `For(level) → ShotTuning` (mapper/launch tunables: `MaxAimAngleDegrees`, `AimSensitivity`,
  speeds, launch angles, `MaxSideSpin`, `MaxTopSpin`, `MaxSpinRatio`; `ShotTuning.Defaults` = G2a's, `ApplyTo(mapper, launch)`),
  `Configure(mapper, launch, level)`, `ApplySetPiece(SetPieceConfig, level)`, `ApplyWind(WindSettings, level)`,
  `BallCentre(level, r)`, `TryGoalLineCrossing(launch, start, ball, env, out point)`, `InsideGoalMouth(uv)` and
  `Sweep(level, tuning, …) → ShotSweepResult { Total, Goals, ZoneGoals, GoalShare, ZoneShare }` (headless playability
  check). Aim range = 40° × 11 m / distance (min 12°, sensitivity scaled with it); corners also get more side spin
  (90 rad/s, spin ratio 0.6) and a 20° top launch angle. Penalties keep the G2a defaults.
  (G3c) Corners: `CornerMaxAimAngleDegrees` = 10° (sensitivity scaled with it), `CornerMaxSideSpin` = 100 rad/s.
- `DrawnShotSolver.Solve(swipe, GameCameraPose, aspect, ball, mapper, model, ballParams, wind) → DrawnShot { Launch, Intent,
  Target, Reached, DrawnBulge, FlightBulge }`: what the game uses for a swipe. The end of the line is projected through the
  aim camera onto the goal plane (`TargetPoint`; corners: the plane facing the ball, with a small `CornerAssist`), the ball
  is aimed there with `ShootingShotSolver`, and the side spin is chosen so its path on screen bends as much as the line.
  Power still comes from `SwipeShotMapper`. Half of the mean wind is compensated (`WindCompensation`).
  `SwipeShotInput.TryGetAimView(out pose, out aspect)` gives the camera; without one the game falls back to
  `SwipeShotMapper` + `ShotLaunchModel`.
- (G3c) `LevelPlayability.Estimate(level[, tuning], ball, grid…) → LevelPlayabilityResult { Total, OpenGoals, OpenZoneGoals,
  PastWallGoals, ExpectedGoals, ExpectedZoneGoals; OpenGoalShare, OpenZoneShare, PastWallShare, GoalShare, ZoneShare }`,
  `EstimateAll(levels)`, `WallJumpDelay`: the `Sweep` grid (same open-goal counts) plus the level's `FreeKickWall`
  (runtime layout, jumping with `FreeKickWall.JumpProfile` from 0.05 s after contact; a touch = blocked) and
  `GoalkeeperBrain.Decide` (reaction, dive reach/time, skill), each goal past the wall weighted by 1 − `SaveProbability`
  (expected value, no seed). `ZoneShare` = what the level target needs. The goal frame is not modelled. The catalog's
  bands are asserted in `Core.Tests/GameLevelPlayabilityTests.cs` (target share ≥ 4% × 0.09^(i/(n−1)), at most 1.3× easier
  than the level before, last 4 harder than first 4, penalties ≤ 45%, corners ≥ 1.8%, zones ≥ 0.5%).
- (G3c) `LevelCatalog` zone helpers: `TopCornerPositiveX`, `TopCornerNegativeX`, `NearPostHalfPositiveX`, `UpperBand`
  (v ≥ 0.45), `HighSideNegativeX` (u ≤ 0.5, v ≥ 0.3).
- Game cameras (G2d), pure math: `GameCameraFraming` (`AimAxis(ball)`, `WideFactor(ball)`, `AimPose(ball, settings, bounds)`,
  `FlightPose(ball, axis, …)`, `GoalPose(goalMouthUv, …)`, `OverviewPose(time, …)`, `ViewportPoint`, `IsInView`, `HorizontalFov`,
  `GoalCentre`), `GameCameraPose { Position, Forward, LookPoint, VerticalFov; LookingAt(...) }`,
  `GameCameraBounds { MinX..MaxZ; ForStadium(sideClearance, endClearance, …), Default, Contains, Clamp }`,
  `GameCameraSettings` (tunables, defaults = shipped values). The aim camera sits on the goal-centre → ball line behind the
  ball, so its flattened forward equals `ShotContext.BehindBall(ball).AimForward`. Free kicks use
  `FreeKickAimPose(ball, panDegrees)`: high enough to see the whole goal over the wall, swung up to 35° around the ball
  (`LevelAimPose(level, ball, pan)` picks the right one). `GameCameraDirector` moves it with A / D, the arrow keys or a drag
  beside the ball, never while a line is drawn; the side is kept between the shots of a level.

### Diagnostics (D) — `Fifini.Core.Diagnostics`
- `SimSystem` enum, `SystemTimings` (per-system ms per frame), `BenchmarkSchedule` / `BenchmarkSegment`,
  `BenchmarkRecording` (`Add`, `Summarize` avg/p95/p99/worst, `ToCsv`, `SummaryText`; (G0) `IsEditor`, `BuildType`
  written as the CSV columns `is_editor`, `build_type`).

## 4. Runtime API (stable members)

- `SimulationHost` (one per scene, execution order −1000): `Instance` / `Find()`, `Settings`, `Clock`,
  `Register(ISimulated, IReplayable = null)`, `Unregister(...)`, `Replayables`, event `Advanced(steps)`.
  Components register in `OnEnable`, unregister in `OnDisable`.
- `NumericsBridge`: `ToUnity()`, `ToNumerics()`, `CopyToUnity(src, dst)`.
- `WindShaderGlobals.Push(settings, simTime)`: called by the host every frame.
- `DebugLines`: `Line`, `Arrow`, `Polyline`, `Circle` — immediate-mode overlay lines for any camera.
- `PitchLineGlobals` (Runtime/Shared): copies the pitch-marking geometry from the `Fifini/PitchGround` material to
  the globals `_FifiniPitchLine*` every frame; shaders read them through `Rendering/Shared/FifiniPitchLines.hlsl`
  (`FifiniPitchLineMaskGlobal`). The pitch ground and the grass share that file's distance field.

### Set-piece actors (C2 ↔ C1) — `Fifini.Runtime.SetPieces`
- `ISetPieceKicker { Priority; IsBusy; ResetTo(SetPiecePose); BeginRunUp(SetPieceKick, Action onContact); Cancel() }`.
  The kicker only animates and calls `onContact` once at foot contact; `SetPieceDirector` launches the ball.
- `ISetPieceKeeper { Priority; Idle(SetPiecePose); Dive(KeeperDiveCommand) }`,
  `ISetPieceWallVisual { Priority; Show(feet, lookAt); SetJumpHeight(h) }` (visual only; the director owns the
  wall's collision capsules).
- `SetPieceActorFinder.FindBest<T>` picks the highest `Priority`; C2's mannequins (`IPlaceholderActor`, priority 0)
  hide when a real actor exists. C1's `KickSequence`, `GoalkeeperController` and `PlayerWall` use priority 10.
- (G2c) `SetPieceDirector` is the game's shot engine (no input, no cameras, no overlays; `SetPieceInput` was deleted):
  reads the set piece from `SimSettings.SetPiece`; `PrepareShot()` (instant reset: ball at rest on the kick spot, wall
  laid out, actors posed), `PlayShot(ShotLaunch)` (run-up, ball kicked with that velocity/spin at foot contact, keeper,
  wall jump, outcome), events `RunUpStarted(t)`, `BallLaunched(t)`, `ShotDecided(outcome)`, `Tracker`, `ShotInProgress`,
  `AutoReset` (false under the game). Kept for the benchmark: `Instance`, `Kick()` (solver shot at `GoalTarget`),
  `ResetToSetup()` (= `PrepareShot()`), `ResolveActors()`, `KickerTransform`, `KeeperTransform`.
  Camera control belongs to G2d's `GameCameraDirector` (Overview / Aim / Flight / Goal per `GamePhase`).

### Game (G) — `Fifini.Runtime.Game`
- `IGameDirector { Session; Paused; StartRun(); ReturnToMenu() }` (G2c implements `GameDirector`).
  - (G2c) `GameDirector` (`Runtime/Game/GameDirector.cs`): owns a `GameSession` (`Rules` gives the concrete type),
    applies each level (`LevelShotTuning`), places the ball on entering `LevelIntro` and every `Aim`, takes
    `SwipeShotInput.SwipeCompleted` in `Aim`, reports `SetShotPhase(RunUp)` at the swipe and `SetShotPhase(Flight)` at
    foot contact, reports goals with `GoalMouthUv`. Pause = `SimSettings.Paused` + no swipe input (Esc when not dragging).
    Static `Func<bool> AimReadyGate` (null = ready): extra condition for accepting a swipe in `Aim` (camera blend).
    Holds its flow while `BenchmarkRunner` runs. Debug text readout (top right) until the Phase 3 HUD.
  - (G3a) `GameDirector` UI hooks (defaults keep the old behaviour): `ClickToConfirm` (left click confirms like Space),
    `ShowDebugReadout`, `PhaseTime`, `IntroSeconds`, `TogglePause()`, `Confirm()` (Menu → StartRun, skip LevelIntro,
    continue LevelComplete / LevelFailed / GameOver), `Quit()` (leaves play mode in the editor).
- (G3a) Game UI: `GameHudController` (Runtime/Game/UI, needs a `UIDocument`) builds menu, level intro, HUD, result banner,
  level end, game over and pause screens in code, styled by `UI/Game/FifiniGame.uss`; texts from `Core/Game/GameHudText`
  (`TargetText`, `ZonePhrase`, `WindScreenAngleDegrees`, `OutcomeBanner`, `MarkFor` → `HudShotMark`). Scene step
  Game · 1110 `UIGameSceneStep` adds it (panel settings `UI/Game/FifiniGamePanelSettings.asset`, 1920×1080 matched on
  height) and sets the director's `AutoStart`, `ShowDebugReadout`, `ClickToConfirm` to false.
- `GameDirectorLocator.Current` / `Set(director)` / `Clear(director)` / event `Changed`: the director registers in
  `OnEnable` and clears in `OnDisable`; HUD, cameras and feel find it here and listen to `Session` events.
- (G2d) Cameras: `CameraRig` (`Fifini.Runtime.Stadium`, Runtime/Scene) holds the four CinemachineCameras — names
  `CameraRig.Overview`, `Aim`, `Flight`, `Goal` — and the `CinemachineBrain` on the main camera (which stays `Camera.main`);
  `Get(name)`, `Activate(name)`, `Activate(name, CinemachineBlendDefinition)` (sets the brain's default blend, then switches),
  `ActiveName`, `ActiveCameraChanged`, `Brain`. `GameCameraDirector` (Runtime/Game/Cameras, `Fifini.Runtime.Game`) is the only
  thing that switches and places them, from `IGameSession.PhaseChanged` / `ShotResolved`: Menu, LevelIntro, LevelComplete,
  LevelFailed, GameOver → Overview; Aim, RunUp → Aim (static, re-framed for the level's ball position each time Aim starts);
  Flight → Flight; Result → Goal on a goal, otherwise Flight. Blends: Overview → Aim 0.6 s, Aim → Flight 0.45 s, → Goal
  0.5 s, → Overview 1.0 s (ease in/out); next shot → Aim is a cut. `GameCameraDirector.Instance.AimSettled` is true once the
  aim camera is live and still (the director may gate swipe input on it). Set-piece code no longer switches cameras.
- (G3b) Feel/Audio (`Runtime/Game/Feel`, `Fifini.Runtime.Game.Feel`; scene step Game · 1120 `Editor/Game/FeelSceneStep`):
  `GameFeelHub` (`Instance`) re-raises existing events only — `Kicked`, `FrameHit` (post/crossbar, `GameFeelMath.IsGoalFrameContact`),
  `Bounced`, `NetHit`, `Launched`, `ShotDecided`, `GoalScored`, `BallReset`, `PhaseChanged`, `ShotResolved`; `ShotInFlight`, `Paused`.
  `BallTrail` (TrailRenderer, `Fifini/BallTrail`), `GoalMoment` (goal slow motion through `SimSettings.TimeScale`, always restored,
  skipped during the benchmark; flash = runtime global Volume weight pulse), `GameCameraShake` (CM impulse sources; listeners on the
  rig's CM cameras), `GameAudio` (`Instance`, `Play(GameFeelSound)`, `PlayAt`, `PlayUiClick()`; clips from `Art/Audio/<name>.wav|ogg`,
  names in `GameFeelSynth.FileName`, synthesised placeholders when missing).
- (G3c) Target zone: `GoalZoneVisual` (Runtime/Game/Zones, `Fifini.Runtime.Game`) draws a glowing panel over
  `Session.CurrentLevel.Target.Zone` with the `Fifini/GoalZone` shader (`Rendering/Game/Zones/FifiniGoalZone.shader`,
  URP unlit, transparent additive, both faces; material `FifiniGoalZone.mat`). Binds through `GameDirectorLocator`, refreshes
  on `PhaseChanged` (visible while the level has a zone, hidden in Menu / GameOver, 0.25 s fade), pulses, flashes on a
  `ShotResolved` goal that `GameSession.CountsForTarget`. Rectangle: `ZoneRect(zone, ballRadius)` — inner edges at
  `PitchGeometry.GoalMouthPoint`, boundary edges extended to post / bar / ground; 0.08 m behind the goal line, no collider,
  no shadows. Members: `Material`, `DepthBehindLine`, `Showing`, `Zone`, `Refresh()`.
  World wind cue: the corner-flag cloth (no extra wind particles); G3a shows the wind in the HUD.

### Diagnostics (D) — `Fifini.Runtime.Diagnostics`
- `DebugToggles.TestInputs` (gate for developer-only keys: on in the editor, off in builds unless `-fifiniDebug`;
  the demo's test keys `BallTestKick` / `PlayerTestInput` were removed by G1a), `DebugToggles.PerfHud` (F9).
- Perf HUD (G1a): `PerfHudSource` draws an IMGUI box (fps, sim time/state, cloth particles/springs, grass blades,
  CPU/GPU ms, sim steps/ms, per-system ms) while `PerfHud` is on. `HudStats`, `IHudStatsSource.CollectHudStats(HudStats)`
  and `HudStatsCollector` moved from `Fifini.Runtime.UI` to `Fifini.Runtime.Diagnostics`.
- `FifiniProfiling.Measure(SimSystem)` — `using` scope with a ProfilerMarker `FiFini.<System>` and a stopwatch;
  use it for work done outside the clock. Steps taken by the clock are measured automatically.
- `QualityPresetApplier` swaps `QualitySettings.renderPipeline` between FifiniURP (game preset) and FifiniURP_Low.
- `SimSystem`: `ClothFlag, ClothNet, Ball, Grass, SetPieces, Player, Other` (`ClothShirt` removed with the shirt cloth).
- `BenchmarkRunner.Begin(quality, seconds)`; command line `-fifiniBenchmark [-fifiniQuality Low|High]
  [-fifiniBenchmarkSeconds N]`.

## 5. Scene generation

- `ISceneBuildStep { int Order; string Name; void Build(SceneBuildContext) }`, discovered automatically.
- Each workstream adds its own steps in its own folder, inside its reserved `Order` range:
  0–99 core · 100–199 B4 · 200–299 B1 · 300–399 B2 · 400–499 B3 · 500–599 B5 · 600–699 B6 ·
  700–799 C1 · 800–899 C2 · 900–999 C3 · 1000–1099 D · 1100–1199 Game.
- (G2c) Game · 1100 (`Editor/Game/GameSceneStep`): a "Game" object under Simulation with `SwipeShotInput` (ball, main
  camera) and `GameDirector` (ball, set-piece director, swipe input); the C2 · 800 set-piece director gets `AutoReset` off.
- (G3c) Game · 1130 (`Editor/Game/ZonesSceneStep`): "Goal Zone" under the Goal root with `GoalZoneVisual` (+ MeshFilter,
  MeshRenderer, shadows off, disabled until a zone level) and the material `Rendering/Game/Zones/FifiniGoalZone.mat`
  (created once, reused on rebuilds). Range 1130–1139 is G3c's.
- (G1a) Removed steps: B5 · 500 Shading (mode switch, wireframe overlay), B6 · 600 UI (control panel, timeline, HUD, replay
  controller), C3 · 950 Focus (focus director, info cards, focus cameras). The B2 ball step no longer adds
  `BallTestKick`, the C1 player step no longer adds `PlayerTestInput`, and the free-orbit / free-fly cameras and the
  1–9 / C keys are gone. The ranges 500–599, 600–699 and 900–999 are free.
- (G2d) B4 · 150 `CameraRigBuildStep` builds the game camera rig: CinemachineBrain on the main camera (default blend
  ease in/out 0.45 s), `Camera Rig` with `CameraRig` + `GameCameraDirector` and four component-less CinemachineCameras
  `CM Overview`, `CM Aim`, `CM Flight`, `CM Goal` (the director sets their transforms and FOV). The Broadcast /
  Pitch-side / Behind-goal cameras and `CameraFocusPoint` were removed.
- `SceneBuildContext`: root transforms (`Simulation`, `Environment`, `Lighting`, `Pitch`, `Goal`, `Props`,
  `Characters`, `Cameras`, `UI`) and a registry (`Register/Get` with keys from `SceneKeys`).

## 6. Shading

- (G1a) Everything uses URP Lit / Simple Lit or its own `Fifini/*` shader; there are no global shading keywords
  (`FIFINI_SHADING_*`, `Fifini/Shaded` and the wireframe overlay were removed).
- (G1d) Grass is shell grass drawn by one MeshRenderer near the goal end; it gets URP's own additional-light loop
  (Forward renderer — under Forward+ it would get none). `GrassAdditionalLights` / `_FifiniGrassLight*` were removed.

## 7. Ownership

On `scoreHero`, each task in `docs/GAME_PLAN.md` § 4 lists the folders it owns for its phase; that list wins over
this table while the phase runs. New game folders:

| Area | Folders |
|---|---|
| Game Core | `Core/Game` — `Shot*` files: G2a · `Game*`, `Level*` files: G2b (G3c: level data) · contracts: G0 |
| Game Runtime | `Runtime/Game` — `Input/` G2a · `GameDirector.cs` G2c · `Cameras/` G2d (+ `Runtime/Scene/CameraRig.cs`, `Editor/Scene/CameraRigBuildStep.cs`, `Core/Game/GameCamera*.cs`) · `UI/` G3a · `Feel/` G3b · `Zones/` G3c · `IGameDirector.cs`: G0 |
| Game Editor | `Editor/Game` (scene steps, order range **1100–1199**) |
| Game UI | `Assets/_Project/UI/Game` |
| Game tests | `Core.Tests/Game*Tests.cs`, `Tests/EditMode/Game/` |

Original workstream table (still valid for folders not listed in the game plan):

| Workstream | Folders it owns (create inside them freely) |
|---|---|
| (G1a) removed | `Runtime/UI`, `Editor/UI`, `Core/Focus`, `Runtime/Focus`, `Editor/Focus`, `Runtime/Shading`, `Editor/Shading`, `Rendering/Shading`, `Runtime/Replay`, `Tests/EditMode/Shading` |
| A (foundation, integration) | `Core/Math`, `Core/Time` (except replay), `Core/Physics`, `Core/Settings`, `Runtime/Shared`, `Editor/Shared`, `Rendering/Shared` (incl. `FifiniPitchLines.hlsl`), `Core.Tests/` (shared files), docs, CI |
| D (performance, polish, builds) | `Core/Diagnostics`, `Runtime/Diagnostics`, `Editor/Diagnostics`, `Editor/Build`; integration workstream: may touch any folder with minimal changes, listed in its PR |
| B1 Cloth | `Core/Cloth`, `Runtime/Cloth`, `Editor/Cloth`, `Rendering/Cloth` |
| B2 Ball | `Core/Ball`, `Runtime/Ball`, `Editor/Ball`, `Rendering/Ball` |
| B3 Wind + Grass | `Core/Wind`, `Rendering/Shared/FifiniNoise.hlsl` (with Core/Wind), `Runtime/Grass`, `Editor/Grass`, `Rendering/Grass` |
| B4 Scene | `Runtime/Scene`, `Editor/Scene`, `Rendering/Pitch`, `Rendering/Environment`, `Rendering/Settings` |
| B6 Replay (core only) | `Core/Time/Replay*` (kept for a possible goal replay in Phase 3) |
| C1 Player | `Core/Player`, `Runtime/Player`, `Editor/Player`, `Rendering/Player`, `Art/Player`, `Tests/EditMode/C1` (the imported Mixamo files in `Art/Characters/Player` are the user's) |
| C2 Set pieces | `Core/SetPieces` (logic files; geometry/types are A's), `Runtime/SetPieces`, `Editor/SetPieces` |

Tests: each workstream adds its own test files in `Core.Tests/` named `<Workstream>*Tests.cs`
(e.g. `ClothSolverTests.cs`) and Unity tests in `Tests/EditMode/<Workstream>/`. The existing
`ClothTests.cs` belongs to B1, `BallTests.cs` to B2, `WindTests.cs` to B3, `ClockTests.cs` to A.
