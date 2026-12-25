# ToolBox.Desktop

The Avalonia 12 desktop GUI: a control center for the background host. **It references only `ToolBox.Core`** and reaches the host over HTTP like any other client (ADR-026). An architecture test enforces that.

| Folder | What it does | Decision |
|---|---|---|
| `Connection/` | Finds the host through `host.json`, checks every URL is loopback, reads the admin token per request, calls the admin API and returns result types; starts the host (`HostLauncher`) | ADR-027, ADR-029 |
| `Home/` | The home page: one row per toolset, live on/off switches, the connection banner, polling `/status` every 2 s while visible | ADR-028 |
| `Pages/` | Per-toolset pages via a registry with a generic fallback; settings editor; the RAG "coming soon" stub | #139 |
| `Friends/` | The AI Friends page (status, characters, models, Start chat, Copy), the character editor (form, trust, import), the model profile JSON editor, and its Friends-only client with Desktop's own DTOs | #191 |
| `Friends/Launch/` | Finds `toolbox-chat` and opens Terminal.app on a validated command (macOS); shows the command elsewhere | ADR-039 |
| `Tray/` | Tray icon, close-to-tray, single instance (lock file + named pipe) | ADR-030 |
| `Assets/` | Icons | |

`Connection/`, `Friends/Launch/` and `Tray/` are High tier (CODEOWNERS): they read the admin token, spawn a process and open a pipe. To add a page: one `PageRegistry.Register(id, factory)` call and one `DataTemplate` in `MainWindow.axaml` (the Friends page is the worked example).

Run it with `dotnet run --project src/ToolBox.Desktop`. Windows and macOS are supported; Linux works for development but isn't a target. Tests live in `tests/ToolBox.Desktop.Tests` (xunit v3, headless Avalonia).
