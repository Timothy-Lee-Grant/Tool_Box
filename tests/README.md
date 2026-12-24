# tests/

One xUnit test project per source project, plus a black-box E2E project.

| Project | Tests |
|---|---|
| `ToolBox.Core.Tests` | Core: desired-state store, instance lock, ports, admin token |
| `ToolBox.Host.Tests` | The host: admin API, guards, reconciler, both transports, settings validation |
| `ToolBox.Basics.Tests`, `ToolBox.Voxel.Tests`, `ToolBox.Embedded.Tests`, `ToolBox.Paint.Tests` | One per toolset |
| `ToolBox.Desktop.Tests` | GUI: view models, the connection layer, tray, headless windows, plus real-host contract tests |
| `ToolBox.Chat.Tests` | `toolbox-chat`: argument parsing, the SSE reader, a fake Kestrel host for whole-session tests, and the layer test |
| `ToolBox.E2E.Tests` | Black box: a real background host as a child process, and the real Docker image (ADR-025) |

## Running

```
dotnet test --configuration Release
TOOLBOX_E2E=1 dotnet test --configuration Release --filter "Category=E2E"
```

| Switch | Effect |
|---|---|
| `[Trait("Category","E2E")]` + `TOOLBOX_E2E=1` | E2E tests skip unless the variable is set. **A skip is not a pass**: check that the total is above zero |
| `TOOLBOX_REQUIRE_ARM_GCC=1` | Embedded build tests fail (instead of skipping) when the ARM compiler is missing |
| `TOOLBOX_SCREENSHOT_DIR=<dir>` | Headless GUI and render tests write PNGs there |

## Things to know

- `ToolBox.Desktop.Tests` uses **xunit v3** (required by Avalonia's headless runner); every other project is on v2. Its `Connection/HostProcess.cs` and `E2EFactAttribute.cs` are temporary copies until #142 migrates everything to v3.
- `ToolBox.Host.Tests/ImageSpike/` is throwaway spike code from #164; P-E (#167) replaces and deletes it.
- Tests of security-sensitive code (admin, guards, ports, E2E, Desktop `Connection/` and `Tray/`) are High tier in CODEOWNERS.
- What each test level means: [`docs/ONBOARDING.md`](../docs/ONBOARDING.md) §10.
