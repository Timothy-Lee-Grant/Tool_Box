# ToolBox.Host

The one executable. It composes Core and every toolset, then serves:

- **MCP** (the data plane) over **stdio** or **streamable HTTP**, chosen at startup (ADR-007);
- the **admin API** (the control plane) on a second, loopback-only port with a bearer token (ADR-019), in HTTP and background modes.

| Area | Files |
|---|---|
| Startup and modes | `Program.cs`, `BackgroundMode.cs` (`--mode background`, ADR-024), `ToolBoxHttpApp.cs` |
| Composition | `ToolBoxServerComposition.cs`, `ToolBoxCatalog.cs` (**add a toolset here: one line**) |
| Reconciling desired → actual | `ToolsetReconcilerService.cs`, `DesiredRosterSource.cs`, `DesiredStateWatcher.cs`, `EnabledResolution.cs`, `ToolsetGateFilters.cs`, `ToolListChangedNotifier.cs` |
| Admin API | `AdminApi.cs`, `AdminWriteService.cs`, `AdminProblems.cs`, `AdminListener.cs`, `AdminGuardMiddleware.cs`, `SettingsChecks.cs` |
| Security guards | `McpGuardMiddleware.cs`, `HostOriginPolicy.cs` (ADR-021), `PlaneSeparationMiddleware.cs` |
| Ports | `Ports/` (`PortTable.cs` is the one place ports are defined) |
| Core implementations | `RosterSettingsSource.cs`, `HostToolsetStorage.cs` |
| Small helpers | `StartClockService.cs` (starts the uptime clock at host start) |

Most of this folder is High tier (CODEOWNERS): `Program.cs`, `ToolBoxHttpApp.cs`, `Ports/`, the guards and everything `Admin*`. Configuration keys, ports and exit codes are listed in [`docs/ARCHITECTURE.md`](../../docs/ARCHITECTURE.md) §4.
