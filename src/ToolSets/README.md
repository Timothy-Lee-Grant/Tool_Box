# src/ToolSets/

One class library per toolset. A **toolset** is a group of MCP tools that can be switched on and off as a unit.

| Project | Id | Default | In short |
|---|---|---|---|
| `ToolBox.Basics` | `basics` | on | `ping`, `server_info`, `current_time`: proves the plumbing |
| `ToolBox.Voxel` | `voxel` | on | Builds in a 3D voxel world, broadcast live to `viewer/` |
| `ToolBox.Embedded` | `embedded` | off | Builds STM32 firmware with `arm-none-eabi-gcc` (`firmware/`) |
| `ToolBox.Paint` | `paint` | off | Paints on a 2D canvas, saved to disk; rendering with SkiaSharp arrives in P-E (epic #162) |

Every tool is listed in [`docs/TOOL_CATALOG.md`](../../docs/TOOL_CATALOG.md).

## The shape of a toolset

```
ToolBox.<Name>/
  <Name>ToolsetExtensions.cs   CatalogEntry (id, name, description, Register, optional ValidateSettings)
                               + Add<Name>Toolset(): the one public doorway (ADR-005)
  <Name>Tools.cs               [McpServerTool] methods (Embedded's is BuildTools.cs), each with a [Description]
  <Name>Lifecycle.cs           optional: start/stop work when switched on/off (IToolsetLifecycle)
```

Rules every toolset follows:
- Reference **Core only**. Never another toolset, never Host.
- Registration has **no side effects**. Real work starts in the lifecycle's `StartAsync` (ADR-018).
- Every tool and parameter has a `[Description]` (a test checks it), and text output is bounded.
- Settings come per call from `IToolsetSettingsSource`; data files go in `IToolsetStorage.DirectoryFor("<id>")`.

## Adding one

1. New project `src/ToolSets/ToolBox.<Name>` plus `tests/ToolBox.<Name>.Tests`, both added to `ToolBox.slnx`.
2. One line in `src/ToolBox.Host/ToolBoxCatalog.cs`.
3. A section in `docs/TOOL_CATALOG.md`.

The GUI picks it up automatically, with a row, a switch and a generic settings page. New `*.csproj` files are High tier, so the PR needs Timothy's review.
