# Unity batch-mode check — branch `claude/magical-hypatia-ayl7d3`

- Date: 2026-12-08
- Commit: `5596c17` (branch already up to date with origin; nothing pulled)
- Editor: Unity 6000.0.85f2, Linux, `-batchmode -nographics`
- Runs (one editor process each, all exited with code 0):
  1. Import + `Fifini.EditorTools.ProjectSetup.Configure` (`-executeMethod … -quit`)
  2. `Fifini.EditorTools.SceneBuilder.Build` (`-executeMethod … -quit`)
  3. EditMode tests (`-runTests -testPlatform EditMode`)

## Summary

| Check | Result |
|---|---|
| C# compile errors (any assembly) | **0** |
| C# compile warnings (`warning CS…`) | **0** |
| `ProjectSetup.Configure` | OK. Created URP asset, linear colour space |
| `SceneBuilder.Build` | OK. 1 step, scene saved |
| EditMode tests | **2/2 passed**, 0 failed, 0 skipped |
| Runtime errors / exceptions from FiFini code | none |

All four project assemblies built: `Fifini.Core.dll`, `Fifini.Runtime.dll`, `Fifini.Editor.dll`,
`Fifini.Tests.EditMode.dll` (import log lines 989, 1941, 1957, 1973). No `error CS` or `warning CS` line
appears in any of the three logs.

## 1. Import + ProjectSetup.Configure

FiFini output:
```
9417: [FiFini] Project configured: URP asset Assets/_Project/Rendering/Settings/FifiniURP.asset, linear color space.
      Fifini.EditorTools.ProjectSetup:Configure () (at Assets/_Project/Editor/Shared/ProjectSetup.cs:61)
9444: Exiting batchmode successfully now!
```
The "Default PostProcessData not found" warning in `CreatePipelineAsset` did **not** fire, so the
PostProcessData path is valid in URP 17.0.4.

Warnings (none from FiFini code):
```
7943: URP Global Settings Asset has been created for you. If you want to modify it, go to Project Settings > Graphics > URP Global Settings Asset
      UnityEngine.Debug:LogWarning (object)
      UnityEngine.Rendering.Universal.UniversalRenderPipelineGlobalSettings:Ensure (bool) (at ./Library/PackageCache/com.unity.render-pipelines.universal@7986170d65f3/Runtime/UniversalRenderPipelineGlobalSettings.cs:244)
306:  [Package Manager] com.unity.purchasing@4.15.1 is deprecated: Unity IAP 4 is unsupported as of June 8, 2026. IAP 5 is the supported version going forward.
81:   [Licensing::Client] Error: HandshakeResponse reported an error:
84:   [Licensing::Module] Error: Failed to handshake to channel: "LicenseClient-cristian"
123:  [Licensing::Module] Error: Access token is unavailable; failed to update
```
The licensing errors happen at startup and recover on their own ("Successfully resolved entitlement details"). They are about the local
environment, not the project. The URP global settings warning is expected on the first URP import.

### ⚠ Packages/manifest.json was rewritten by Unity

The repo has no `ProjectSettings/` folder, so Unity treated the first open as a **new project** and merged its
default template packages into `Packages/manifest.json`. Pinned versions also changed:

| Package | Committed | After import |
|---|---|---|
| com.unity.inputsystem | 1.11.2 | **1.20.0** |
| com.unity.test-framework | 1.4.5 | **1.6.0** |
| com.unity.animation.rigging | 1.3.0 | **1.4.1** |
| com.unity.burst | 1.8.19 | **1.8.30** |
| com.unity.collections | 2.5.1 | **2.7.1** |
| render-pipelines.universal, cinemachine, mathematics, ugui | unchanged | unchanged |

New entries added: 2d.sprite, 2d.tilemap, ai.navigation, analytics, collab-proxy, ide.rider,
ide.visualstudio, multiplayer.center, **purchasing (deprecated, see warning above)**, timeline,
toolchain.linux-x86_64, xr.legacyinputhelpers, plus about 20 extra built-in modules. `Assets/Resources/BillingMode.json`
(from purchasing) also appeared.

Recommendation (main branch / integration): either commit the `ProjectSettings/` and
`Packages/packages-lock.json` that Unity generated, or restore the committed manifest and commit
`ProjectSettings/`, so every machine resolves the same packages. Drop `com.unity.purchasing`,
`com.unity.analytics` and `com.unity.collab-proxy`, which the project doesn't need. Nothing here broke the compile.

## 2. SceneBuilder.Build

```
403: [FiFini] Scene step 000 Core (host, sun, camera, placeholder ground): ok
     Fifini.EditorTools.SceneBuilder:Build () (at Assets/_Project/Editor/Shared/SceneBuilder.cs:53)
453: [FiFini] Scene built with 1 steps → Assets/_Project/Scenes/Main.unity
     Fifini.EditorTools.SceneBuilder:Build () (at Assets/_Project/Editor/Shared/SceneBuilder.cs:65)
465: Curl error 42: Callback aborted
484: Exiting batchmode successfully now!
```
`Main.unity` (23 KB) was written and added to Build Settings. `Curl error 42` is an editor web request
cut off during shutdown. It's harmless and doesn't come from the project.

Note: `SceneBuilder.Build` only logs failed steps and doesn't throw, so a failing step would still exit
batch mode with code 0. For CI, consider calling `EditorApplication.Exit(1)` when `failed.Count > 0` in batch mode.

## 3. EditMode tests

```
622: Test run completed. Exiting with code 0 (Ok). Run completed.
<test-run testcasecount="2" result="Passed" total="2" passed="2" failed="0" inconclusive="0" skipped="0">
```

| Test | Result | Duration |
|---|---|---|
| Fifini.Tests.BridgeTests.CoreCompilesInsideUnity | Passed | 0.016 s |
| Fifini.Tests.BridgeTests.VectorsRoundTripWithoutAxisFlips | Passed | 0.006 s |

Only the Unity bridge tests run here. The Core simulation tests (`Core.Tests/`: Ball, Clock, Cloth, Wind) are
a separate dotnet project and are not part of the Unity test run.

## Files the runs generated (not committed, nothing pushed)

`Packages/manifest.json` (modified), `Packages/packages-lock.json`, `ProjectSettings/`,
`Assets/_Project/Rendering/Settings/` (FifiniURP + renderer), `Assets/_Project/Scenes/Main.unity`,
`Assets/UniversalRenderPipelineGlobalSettings.asset`, `Assets/DefaultVolumeProfile.asset`,
`Assets/Resources/BillingMode.json`, `fifini.slnx`, and the Unity-generated `.meta` files.

## Follow-up (same day): decisions applied and re-checked

1. **Packages:** restored the committed `Packages/manifest.json` (pinned versions kept). Unity re-sorted it
   alphabetically and added `com.unity.toolchain.linux-x86_64`, which it adds automatically on Linux.
   Committed `ProjectSettings/` and the regenerated `Packages/packages-lock.json`, so Unity no longer treats
   the first open as a new project. Resolution went from 70 packages to 35, and the purchasing deprecation
   warning is gone. Removed `Assets/Resources/BillingMode.json`.
2. **Main.unity is git-ignored** (with its `.meta`). Each machine regenerates it with FiFini ▸ Build Scene.
   `*.slnx` is ignored too.
3. **SceneBuilder.Build** now calls `EditorApplication.Exit(1)` when any step fails in batch mode (the scene
   is still saved first, for inspection).

Re-run with Unity 6000.0.85f2: Configure exit 0, Build exit 0 (1 step ok), EditMode tests exit 0 (2/2 passed),
0 compile errors and 0 compile warnings.
`dotnet build Core.Compat` 0 errors. `dotnet test Core.Tests` 22/22 passed (this machine only has the
.NET 10 runtime, so the run needed `DOTNET_ROLL_FORWARD=Major`, since the project targets net8.0).
