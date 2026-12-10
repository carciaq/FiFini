# FiFini — rules for every agent working in this repo

**Branch `scoreHero` = the game refactor.** Read `docs/GAME_PLAN.md` (what we build now, phases, agent tasks and
the folders each task owns) and `docs/CONTRACTS.md` (shared interfaces and conventions) before writing code.
`docs/PLAN.md` is the original course-demo plan (still what `main` contains); read it for background only.
On this branch, every rule below that says `main` means `scoreHero`.

## Hard rules
- **Stay in your task's folders** (listed per task in `docs/GAME_PLAN.md` § 4, plus `docs/CONTRACTS.md` § Ownership). Don't edit files owned by
  another workstream; if you need a change there, describe it in your pull request instead.
- **Contracts change only on `scoreHero`** (through the Phase 0 / Phase 4 integration tasks). Public members listed in `docs/CONTRACTS.md` keep their names and
  meaning. Adding new members is fine; renaming/removing needs an integration change first.
- **`Assets/_Project/Core` never references UnityEngine** (`noEngineReferences: true`). It must build with
  C# 9 (Unity's compiler): no file-scoped namespaces, no `record`, no `init` accessors, no global usings.
- **Before every push run** `dotnet build Core.Compat/Core.Compat.csproj` (Unity's API level) **and**
  `dotnet test Core.Tests/Core.Tests.csproj`. Add tests for every Core change.
- **Never hand-edit `Main.unity`.** Scene content comes from `ISceneBuildStep` classes (menu FiFini ▸ Build Scene).
- **Don't commit `.meta` files you created by hand** — Unity generates them; the user commits them after import.
- Units: SI (m, s, kg). Coordinates: origin = centre of the goal line, Y up, +Z into the pitch,
  +X toward the simulated corner flag. Core vectors map 1:1 to Unity vectors.
- **Don't give public `Fifini.Core` types the simple name of a Unity type** (`QualityLevel`, `DebugOverlay`,
  `Light`, `Camera`, …): files that import both namespaces stop compiling (CS0104). The EditMode test
  `NameClashTests` checks this in Unity; prefix with `Sim`/`Fifini` or pick another name.
- Simulations advance only through `SimClock` (never `Time.deltaTime` / `Time.timeScale` inside physics).
- No real clubs, brands, players or trademarks in assets or text.
- Shaders: URP-compatible HLSL; include `Rendering/Shared/FifiniNoise.hlsl` for wind, never re-implement it.

## Workflow
- Branch: `ws/<task>-<name>` from `scoreHero` (e.g. `ws/g1b-cloth-perf`). Open a pull request into `scoreHero`
  when done. Never push to or open pull requests into `main` from this refactor.
- PR description: what changed, what the user must check in Unity (exact steps), screenshots you expect.
- You cannot run Unity here: write code that compiles against Unity 6 / URP 17 APIs you are sure of, keep
  editor-only code under `Editor/`, and say clearly in the PR what is untested in the editor.
