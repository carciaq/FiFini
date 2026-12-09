# Unity batch-mode check — `main` @ `847c5cd` (Stage B: B1–B6 merged)

- Date: 2026-12-09
- Editor: Unity 6000.0.85f2, Linux, `-batchmode -nographics`
- Same procedure as the Stage A check (that report is in git history at `b5e21ac`):
  1. Import + `Fifini.EditorTools.ProjectSetup.Configure` (`-executeMethod … -quit`)
  2. `Fifini.EditorTools.SceneBuilder.Build` (`-executeMethod … -quit`)
  3. EditMode tests (`-runTests -testPlatform EditMode`)
- Plus the CLAUDE.md pre-push checks: `dotnet build Core.Compat` and `dotnet test Core.Tests`.

## Summary

| Check | Result |
|---|---|
| `dotnet build Core.Compat/Core.Compat.csproj` | 0 errors, 0 warnings |
| `dotnet test Core.Tests/Core.Tests.csproj` | **122/122 passed** ¹ |
| Unity C# compile, `main` as committed | ❌ **4 errors** (`Fifini.Runtime`), 0 warnings |
| Configure / Build Scene / EditMode tests, as committed | ❌ not run. All three exited with code 1: "Scripts have compiler errors." |
| Same three runs with the 4 errors patched locally (not committed) | Configure ok, **13/13 scene steps ok**, tests **14 passed, 1 failed, 2 skipped** |

¹ This machine only has the .NET 10 runtime and `Core.Tests` targets net8.0, so the run used
`DOTNET_ROLL_FORWARD=Major`. Without it, `dotnet test` aborts with "You must install or update .NET".

## 1. Compile errors on `main` (blocking)

All 4 have the same cause: a FiFini enum in `Fifini.Core.Settings` shares its name with a Unity type, and
each file imports both namespaces. `Core.Compat` can't catch this, because it compiles Core only, without UnityEngine.

```
Assets/_Project/Runtime/Grass/GrassSystem.cs(150,89): error CS0104: 'QualityLevel' is an ambiguous reference between 'Fifini.Core.Settings.QualityLevel' and 'UnityEngine.QualityLevel'
Assets/_Project/Runtime/Shading/WireframeOverlay.cs(76,83): error CS0104: 'DebugOverlay' is an ambiguous reference between 'UnityEngine.Rendering.DebugOverlay' and 'Fifini.Core.Settings.DebugOverlay'
Assets/_Project/Runtime/Shading/WireframeOverlay.cs(137,82): error CS0104: 'DebugOverlay' is an ambiguous reference between 'UnityEngine.Rendering.DebugOverlay' and 'Fifini.Core.Settings.DebugOverlay'
Assets/_Project/Runtime/UI/FifiniUIController.cs(284,79): error CS0104: 'QualityLevel' is an ambiguous reference between 'Fifini.Core.Settings.QualityLevel' and 'UnityEngine.QualityLevel'
Scripts have compiler errors.
```
(import log lines 774–777, 829. The same 4 errors appear in the scene-build and test logs.)

| File | Introduced by | Owner | Suggested fix |
|---|---|---|---|
| `Runtime/Grass/GrassSystem.cs:150` | `f2817f4` (B3) | B3 | `using QualityLevel = Fifini.Core.Settings.QualityLevel;` |
| `Runtime/Shading/WireframeOverlay.cs:76, 137` | `2b71faf` (B5) | B5 | `using DebugOverlay = Fifini.Core.Settings.DebugOverlay;` |
| `Runtime/UI/FifiniUIController.cs:284` | `53028a4` (B6) | B6 | `using QualityLevel = Fifini.Core.Settings.QualityLevel;` |

Each branch compiled when built alone. The clash appears only once B3, B5 and B6 are combined with the
`Settings` enums and the Unity namespaces those files import. Because `Fifini.Editor` and
`Fifini.Tests.EditMode` reference `Fifini.Runtime`, these errors also stop the editor tools and every Unity test.

**Process gap:** neither pre-push check compiles `Runtime`/`Editor` against Unity. A Unity batch-mode compile
in CI, or a dotnet project that references the Unity assemblies, would catch this class of error.

## 2. Results with the 4 errors patched locally

To find problems hidden behind the compile errors, I added the three `using` aliases above locally, re-ran
all three passes, then reverted the change. Nothing was committed.

No further compile errors or warnings. No `Debug.LogWarning` / `LogError` / exceptions in any log.

### Configure
```
508: [FiFini] Project configured: URP asset Assets/_Project/Rendering/Settings/FifiniURP.asset, linear color space.
```

### Build Scene: 13/13 steps ok (exit 0)
```
357: [FiFini] Scene step 000 Core (host, sun, camera, placeholder ground): ok
368: [FiFini] Added SSAO renderer feature to Assets/_Project/Rendering/Settings/FifiniURP_Renderer.asset
394: [FiFini] Scene step 100 B4 Render settings (URP, SSAO, volume, sky): ok
417: [FiFini] Scene step 110 B4 Pitch (ground mesh, markings, stripes): ok
444: [FiFini] Scene step 120 B4 Goal frame, net supports, corner poles: ok
483: [FiFini] Scene step 130 B4 Stadium (stands, ad boards, floodlight towers): ok
494: [FiFini] Scene step 140 B4 Lighting (sun/floodlights, probe, presets): ok
505: [FiFini] Scene step 150 B4 Cameras (Cinemachine rig): ok
533: [FiFini] Scene step 210 Cloth: corner flag: ok
552: [FiFini] Scene step 220 Cloth: goal net: ok
579: [FiFini] Scene step 300 Ball (simulator, goal-frame obstacles, test kick): ok
590: [FiFini] Scene step 400 Grass (GPU blades, shells, trample map): ok
601: [FiFini] Scene step 500 B5 Shading (mode switch, wireframe overlay): ok
636: [FiFini] Scene step 600 B6 UI (panel, timeline, HUD) and replay recorder: ok
651: [FiFini] Scene built with 13 steps → Assets/_Project/Scenes/Main.unity
```

### EditMode tests: 17 total, 14 passed, 1 failed, 2 skipped (exit 2)

```
547: Test run completed. Exiting with code 2 (Failed). One or more tests failed.
```

**Failed: `Fifini.Tests.Shading.ShadingTests.ShadedCopyOfALitMaterialKeepsItsValues`** (B5)
```
Expected: RGBA(0.200, 0.400, 0.600, 1.000)
  But was:  RGBA(0.200, 0.400, 0.600, 1.000)
at Fifini.Tests.Shading.ShadingTests.ShadedCopyOfALitMaterialKeepsItsValues () in Assets/_Project/Tests/EditMode/Shading/ShadingTests.cs:63
```
Line 63 compares `Color` structs exactly with `Assert.AreEqual(new Color(0.2f, 0.4f, 0.6f, 1f), copy.GetColor("_BaseColor"))`.
The values match to 3 decimals, so the difference is below 0.0005 per channel. That points to float rounding
when the property is copied, not a wrong colour. Fix: compare r/g/b/a separately with a tolerance (e.g. `1e-4f`), like
the float asserts on the next lines. The output can't fully rule out a small color-space conversion in
`FifiniShadedMaterials.CreateShadedCopy`, so check the size of the difference when fixing it.

**Skipped (expected in this environment): `Fifini.Tests.Grass.WindGpuParityTests`** (B3)
```
GpuWindMatchesCpuReference      — No compute-capable graphics device (run the editor with a GPU, not -nographics).
TrampleComputeMatchesCoreModel  — No compute-capable graphics device (run the editor with a GPU, not -nographics).
```
Re-run these from the Test Runner in the editor, or in batch mode without `-nographics`.

| Test | Result |
|---|---|
| B4.StadiumLayoutTests.BoardsAndStandsStayOutsideThePitch | Passed |
| B4.StadiumLayoutTests.CornerPositionsIncludeTheSimulatedCorner | Passed |
| B4.StadiumLayoutTests.GroundCoversWholePitchWithRunOff | Passed |
| BridgeTests.CoreCompilesInsideUnity | Passed |
| BridgeTests.VectorsRoundTripWithoutAxisFlips | Passed |
| Cloth.ClothComponentTests.CornerFlagIsPinnedAlongThePoleAtTheTransform | Passed |
| Cloth.ClothComponentTests.GoalNetBuildsADoubleSidedMeshInEditMode | Passed |
| Grass.WindGpuParityTests.GpuWindMatchesCpuReference | Skipped (no GPU) |
| Grass.WindGpuParityTests.TrampleComputeMatchesCoreModel | Skipped (no GPU) |
| Shading.ShadingTests.ApplyEnablesExactlyOneGlobalKeyword (Flat, Gouraud, Phong) | Passed ×3 |
| Shading.ShadingTests.BarycentricMeshGivesEveryTriangleItsOwnCorners | Passed |
| Shading.ShadingTests.PbrDisablesEveryKeyword | Passed |
| Shading.ShadingTests.ShadedCopyOfALitMaterialKeepsItsValues | **Failed** |
| Shading.ShadingTests.ShadersCompileAndAreSupported | Passed |
| Shading.ShadingTests.SwitcherFollowsItsEditModePreview | Passed |

B2 (Ball) has no Unity EditMode tests. Its coverage is in `Core.Tests`.

## Files the runs left in the working tree (not committed)

Unity-generated `.meta` files for all new B1–B6 files, the materials and textures created by the scene steps
(`Rendering/{Ball,Cloth,Environment,Pitch}/…`, `Rendering/Settings/FifiniVolumeProfile.asset`,
`UI/FifiniPanelSettings.asset`), changes to `FifiniURP.asset` / `FifiniURP_Renderer.asset` (SSAO feature
added by the B4 render-settings step), and the git-ignored `Main.unity`. These came from the run with the
compile errors patched.

## Follow-up: fixes on `ws/a-stage-b-unity-fixes`

- The 4 CS0104 errors are fixed with `using` aliases in `GrassSystem.cs`, `WireframeOverlay.cs` and `FifiniUIController.cs`.
- `ShadedCopyOfALitMaterialKeepsItsValues` now compares `_BaseColor` per channel with a `1e-4` tolerance.
  `CreateShadedCopy` copies properties with `CopyPropertiesFromMaterial`. In a linear-colour-space project Unity
  stores colours converted to linear and converts them back on `GetColor`, so the exact `Color` comparison failed on rounding.

Re-run on the branch (Unity 6000.0.85f2, `-batchmode -nographics`): Configure exit 0, Build exit 0 (13/13 steps),
EditMode tests exit 0: **15 passed, 0 failed, 2 skipped** (GPU parity tests, no graphics device). 0 compile errors and
0 compile warnings. `dotnet build Core.Compat` 0 errors, 0 warnings. `dotnet test Core.Tests` 122/122.
