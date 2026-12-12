# ToolBox.Desktop

The Avalonia 12 desktop GUI: a control center for the background host. **It references only `ToolBox.Core`** and reaches the host over HTTP like any other client (ADR-026). An architecture test enforces that.

| Folder | What it does | Decision |
|---|---|---|
| `Connection/` | Finds the host through `host.json`, checks every URL is loopback, reads the admin token per request, calls the admin API and returns result types; starts the host (`HostLauncher`) | ADR-027, ADR-029 |
| `Home/` | The home page: one row per toolset, live on/off switches, the connection banner, polling `/status` every 2 s while visible | ADR-028 |
| `Pages/` | Per-toolset pages via a registry with a generic fallback; settings editor; the RAG "coming soon" stub | #139 |
| `Tray/` | Tray icon, close-to-tray, single instance (lock file + named pipe) | ADR-030 |
| `Assets/` | Icons | |

`Connection/` and `Tray/` are High tier (CODEOWNERS): they read the admin token, spawn a process and open a pipe.

Run it with `dotnet run --project src/ToolBox.Desktop`. Windows and macOS are supported; Linux works for development but isn't a target. Tests live in `tests/ToolBox.Desktop.Tests` (xunit v3, headless Avalonia).
