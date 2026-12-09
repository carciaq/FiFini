# Unity batch-mode check — `main` @ `7462b42` (Stage C: C1–C3 merged)

- Date: 2026-12-09
- Editor: Unity 6000.0.85f2, Linux, `-batchmode -nographics`
- Same procedure as earlier checks (Stage A report at `b5e21ac`, Stage B report at `ebc0f46`):
  1. Import + `Fifini.EditorTools.ProjectSetup.Configure`
  2. `Fifini.EditorTools.SceneBuilder.Build`
  3. EditMode tests
- Plus `dotnet build Core.Compat` and `dotnet test Core.Tests`.

## Summary

| Check | Result |
|---|---|
| `dotnet build Core.Compat` | 0 errors, 0 warnings |
| `dotnet test Core.Tests` | **211/211 passed** ¹ |
| Unity C# compile | 0 errors, 0 warnings |
| ProjectSetup.Configure | ok (exit 0) |
| SceneBuilder.Build | **16/16 steps ok** (exit 0) |
| EditMode tests | **22 total: 20 passed, 0 failed, 2 skipped** (exit 0) |
| `Debug.LogWarning` / `LogError` / exceptions | none in any log |

¹ Run with `DOTNET_ROLL_FORWARD=Major`: this machine only has the .NET 10 runtime and `Core.Tests` targets net8.0.

## Scene build

```
364: [FiFini] Scene step 000 Core (host, sun, camera, placeholder ground): ok
375: [FiFini] Scene step 100 B4 Render settings (URP, SSAO, volume, sky): ok
386: [FiFini] Scene step 110 B4 Pitch (ground mesh, markings, stripes): ok
397: [FiFini] Scene step 120 B4 Goal frame, net supports, corner poles: ok
408: [FiFini] Scene step 130 B4 Stadium (stands, ad boards, floodlight towers): ok
419: [FiFini] Scene step 140 B4 Lighting (sun/floodlights, probe, presets): ok
430: [FiFini] Scene step 150 B4 Cameras (Cinemachine rig): ok
441: [FiFini] Scene step 210 Cloth: corner flag: ok
452: [FiFini] Scene step 220 Cloth: goal net: ok
463: [FiFini] Scene step 300 Ball (simulator, goal-frame obstacles, test kick): ok
474: [FiFini] Scene step 400 Grass (GPU blades, shells, trample map): ok
485: [FiFini] Scene step 500 B5 Shading (mode switch, wireframe overlay): ok
496: [FiFini] Scene step 600 B6 UI (panel, timeline, HUD) and replay recorder: ok
577: [FiFini] Player assets:
     contact: SoccerPenaltyKick: no strike found, default contact 0.478 kept
     contact: StrikeFowardJog: no strike found, default contact 0.308 kept
     contact: SoccerPass: no strike found, default contact 0.260 kept
592: [FiFini] Scene step 700 Player (kicker + goalkeeper, kit, shirt cloth): ok
603: [FiFini] C2: a kicker is already registered; no placeholder kicker created.
615: [FiFini] C2: a goalkeeper is already registered; no placeholder keeper created.
627: [FiFini] Scene step 800 C2 Set pieces (director, placeholder kicker / keeper / wall): ok
638: [FiFini] Scene step 950 C3 Focus modes (cameras, director, info card): ok
653: [FiFini] Scene built with 16 steps → Assets/_Project/Scenes/Main.unity
```

The C2 "already registered" lines are expected: C1's real kicker and goalkeeper replace C2's placeholders.

## Findings to look at (C1 Player)

1. **Kick contact detection found no strike in any of the 3 kick clips** (`PlayerAnimatorBuilder.cs:229`). For
   each clip, `FootContactDetector.Detect` returned no strike, so the hard-coded default contact times were kept.
   The ball is then launched at the default moment, which may not match when the foot actually meets the ball.
   This run was headless (`-nographics`), and it's unclear whether sampling the clips through a `PlayableGraph` on
   the scene Animator moves the bones in that mode. Check: run **FiFini ▸ Build Scene** in the editor and see
   whether the `Player assets:` report in the Console still says "no strike found".
2. **The kicker's shirt number texture reads "01", but `PlayerKitMaterials` says number 10.** In
   `Rendering/Player/Textures/ShirtKicker_Albedo.png` the digits appear in reverse order. Each digit's own
   shape is not mirrored: the defender's "4" in `ShirtDefender_Albedo.png` is drawn the right way round. So
   either the number shows as "01" on the model, or the UV mapping mirrors the back and the "4" will look
   mirrored. Check: look at the kicker's and the defender's backs in the scene.
3. Skipped (expected without a GPU): `WindGpuParityTests.GpuWindMatchesCpuReference`,
   `WindGpuParityTests.TrampleComputeMatchesCoreModel` ("No compute-capable graphics device").

## EditMode tests

```
466: Test run completed. Exiting with code 0 (Ok). Run completed.
total=22 passed=20 failed=0 skipped=2
```

## Generated files committed (branch `ws/a-unity-generated-stage-c`)

- `.meta` files for all new C1/C2/C3 sources and folders (Core/Focus, Core/Player, Core/SetPieces, Editor/Focus,
  Editor/Player, Editor/SetPieces, Runtime/Focus, Runtime/Player, Runtime/SetPieces, Tests/EditMode/C1)
- Mixamo `.fbx.meta` updates from C1's `PlayerImport`: Humanoid rig, named and looping clips, material import mode
- `Art/Player/`: `PlayerAnimator.controller`, `PlayerBodyData`, `PlayerBodyKit` (2.9 MB mesh asset),
  `PlayerKickProfiles`, `PlayerShirt`
- `Rendering/Player/`: kit materials for kicker, defender and goalkeeper, plus shirt albedo and knit normal
  textures (Git LFS). All the kits are fictional (generic star crest, no brands).

**Not committed:** `Rendering/Cloth/Generated/{CornerFlag,FlagPole,Net}.mat`. The headless scene build strips their
textures and resets `_Color`/`_AlphaToMask`/`MOTIONVECTORS`, while the editor writes them back with textures (the
version committed in PR #10). The files flip each time the scene is built in a different mode. That's a B1 cloth
issue to look at: the materials should come out the same whichever way they're built.
