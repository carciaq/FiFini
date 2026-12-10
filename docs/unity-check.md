# Unity check — `main` @ `b9f1338` (Stage D merged) + `ws/a-fix-shader-reserved-words`

> **On `scoreHero` this report is historical:** Phase 1 deleted `GrassBlade.shader`, `GrassGenerate.compute`,
> `GrassTrample.compute`, `Shading/FifiniShaded.shader` and `Shading/FifiniWireframe.shader`.

- Date: 2026-12-09
- Editor: Unity 6000.0.85f2, Linux, batch mode **with graphics**: `-batchmode -force-glcore`
  (Mesa Intel RPL-P, "Forcing GfxDevice: OpenGL Core"). Earlier checks used `-nographics`, which never compiles
  shaders for a real API, never runs the GPU tests, and can't sample animation clips for kick contact detection.
- Previous reports: Stage A `b5e21ac`, Stage B `ebc0f46`, Stage C `98acbd1`.

## Summary

| Check | Result |
|---|---|
| `dotnet build Core.Compat` | 0 errors, 0 warnings |
| `dotnet test Core.Tests` | **277/277 passed** ¹ |
| Unity C# compile | 0 errors, 0 warnings |
| All 9 project shaders force-compiled on **OpenGL Core** | **0 errors**, 2 warnings (below) |
| ProjectSetup.Configure | ok |
| SceneBuilder.Build | **17/17 steps ok** |
| EditMode tests | **22/22 passed**, 0 skipped. The GPU parity tests ran for the first time |
| `Debug.LogWarning` / `LogError` / exceptions | none |

¹ `DOTNET_ROLL_FORWARD=Major`: only the .NET 10 runtime is installed here, while `Core.Tests` targets net8.0.

## The shader errors seen in the editor

```
Shader error in 'Fifini/PitchGround': syntax error: unexpected token 'line' at Assets/_Project/Rendering/Pitch/PitchGroundInput.hlsl(125) (on glcore)
  (same at lines 127, 129, 132, plus a follow-on 'lerp': no matching 0 parameter intrinsic function)
```
`line` is a reserved HLSL keyword (a geometry-shader primitive type) and the glcore compiler rejects it as a
variable name. That code came from B4 (`d779f24`). **It's already gone on `main`:** integration commit `4777dd0`
rewrote the pitch-line code. The editor showed the error because the checkout was still on an older branch.

**Fix on this branch:** `GrassLighting.hlsl` used `smooth` as a variable name. That's a GLSL interpolation qualifier, so it
could break the same OpenGL translation. It's renamed to `smoothFalloff`, with no behaviour change. No other shader
uses a reserved HLSL/GLSL word as a name.

## Per-shader result (OpenGL Core, forced reimport)

| Shader | Errors | Warnings |
|---|---|---|
| Environment/StadiumStand.shader | 0 | 0 |
| Grass/GrassBlade.shader | 0 | 0 |
| Grass/GrassShell.shader | 0 | 0 |
| Grass/GrassGenerate.compute | 0 | 0 |
| Grass/GrassTrample.compute | 0 | 2 ² |
| Pitch/PitchGround.shader | 0 | 0 |
| Shading/FifiniShaded.shader | 0 | 0 |
| Shading/FifiniWireframe.shader | 0 | 0 |
| Tests/EditMode/Grass/WindParity.compute | 0 | 0 ³ |

² `use of potentially uninitialized variable (FifiniTrampleStamp) at kernel Update at Assets/_Project/Rendering/Grass/GrassCommon.hlsl(74)` (glcore and vulkan).
³ During the test run it reported `use of potentially uninitialized variable (FifiniWind) at kernel Sample at Assets/_Project/Rendering/Shared/FifiniNoise.hlsl(85) (on glcore)`.
Both are harmless warnings (B3), and both GPU parity tests pass.

## Kick contact detection now works

With a graphics device, `PlayerAnimatorBuilder` detects the foot strike in all three kick clips. The Stage C
"no strike found" report was caused by `-nographics`:
```
contact: SoccerPenaltyKick: contact at 0.484 (0.73 s of 1.50 s; default 0.478)
contact: StrikeFowardJog: contact at 0.304 (0.39 s of 1.30 s; default 0.308)
contact: SoccerPass: contact at 0.258 (0.41 s of 1.60 s; default 0.260)
```
The detected times are saved in `Art/Player/PlayerKickProfiles.asset` (`detected: 1`) and in the clips' `.fbx.meta` event times.

## Generated files committed

- `.meta` files for the Stage D sources (Core/Diagnostics, Editor/Build, Editor/Diagnostics, Runtime/Diagnostics,
  `SimQualityPreset`, `ISimStepObserver`, `PitchLineGlobals`, `FifiniPitchLines.hlsl`)
- `Rendering/Settings/FifiniURP_Low.asset` and `FifiniURP_Renderer_Low.asset` (low quality preset from Stage D)
- Detected kick contact times (above), and `enableFrameTimingStats: 1` in ProjectSettings (Stage D diagnostics)
