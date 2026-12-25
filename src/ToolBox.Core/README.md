# ToolBox.Core

Shared plumbing used by the Host, every toolset and the GUI. **It must never reference a specific toolset** (ADR-003). Anything here is generic: it knows that toolsets exist, never which ones.

| Folder / file | What it holds |
|---|---|
| `ToolsetCatalog.cs`, `ToolsetCatalogEntry.cs`, `ToolsetDescriptor.cs` | The catalog: the one list of toolsets that exist, each with an id, name, description, `Register` and an optional settings validator (ADR-015, ADR-032) |
| `Toolsets/` | Runtime contracts: the reconciler, the gate that hides switched-off toolsets, `IToolsetLifecycle`, live settings (`IToolsetSettingsSource`, ADR-033) and per-toolset data folders (`IToolsetStorage`, ADR-034) |
| `Desired/` | The desired-state file: model, JSON, versioned migrations, atomic store (ADR-017) |
| `Instance/` | Background mode: the single-instance lock, `host.json`, the health probe (ADR-024) |
| `Admin/` | The admin token file (ADR-019) |
| `Ports/` | Port probing and the port-conflict error (ADR-016) |
| `Health/` | Component status for `/health` |
| `Logging/` | stderr-only logging setup (ADR-004: stdout belongs to MCP over stdio) |
| `OutputLimiter.cs` | Caps text tool output so no tool can flood an agent |
| `ImageBounds.cs` | The image version of the limiter: picks a capped output size, and renders through a callback with a byte cap, shrink-and-retry and one overall deadline (no native image library in Core) |
| `ServerInfo*.cs` | Version and identity reported by `server_info` and `/health` |

Changes to `Admin/`, `Ports/` and `Instance/` are High tier (CODEOWNERS).
