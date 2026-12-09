# FiFini — Set-Piece Simulator

Interactive, realistic 3D football set pieces (corner, penalty, free kick) built in **Unity 6 (URP)** to
show visual computing techniques working together: mass-spring cloth (goal net, corner flag, player shirt),
reactive grass blades, a wind field that varies in space and time, ball physics with drag and Magnus effect,
and the evolution of shading (Flat → Gouraud → Phong → PBR).

- Plan: [`docs/PLAN.md`](docs/PLAN.md)
- Shared interfaces and folder ownership: [`docs/CONTRACTS.md`](docs/CONTRACTS.md)
- Rules for AI agents: [`CLAUDE.md`](CLAUDE.md) · workstream briefs: [`docs/AGENTS.md`](docs/AGENTS.md)

## Opening the project

1. Install **Unity 6 LTS** (6000.0 or newer) with Unity Hub, and **Git LFS** (`git lfs install`).
2. Clone the repo, then in Unity Hub choose **Add ▸ Add project from disk** and select the repo folder.
   Unity creates `ProjectSettings/` and `Library/` on first open (a few minutes).
3. If Unity asks to enable the new Input System backend and restart, accept.
4. The project configures URP and the linear color space automatically the first time. If it didn't, run
   **FiFini ▸ Setup ▸ Configure Project**.
5. Run **FiFini ▸ Build Scene**, open `Assets/_Project/Scenes/Main.unity` and press Play.
6. Commit the generated `ProjectSettings/`, `Packages/packages-lock.json` and all `.meta` files.

If package resolution fails (a version not available for your editor), open **Window ▸ Package Manager**,
update the package that failed to the version it offers, and commit the updated `Packages/manifest.json`.

## Running the simulation tests (no Unity needed)

```bash
dotnet build Core.Compat/Core.Compat.csproj   # checks Unity API compatibility
dotnet test Core.Tests/Core.Tests.csproj
```

## Repository layout

```
Assets/_Project/
  Core/       engine-independent simulation (cloth, ball, wind, time, settings, set-piece data)
  Runtime/    MonoBehaviours connecting Core to Unity
  Rendering/  shaders, compute shaders, render settings
  Editor/     scene builder steps and tools
  UI/         UI Toolkit layouts and styles
  Art/        models, textures, HDRIs (Git LFS)
  Tests/      Unity tests
Core.Tests/   dotnet test project for Core
docs/         plan, contracts, technique write-ups
```

## Credits

Third-party assets (models, animations, textures, HDRIs) are listed here as they are added.
