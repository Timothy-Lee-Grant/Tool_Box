# Tool_Box architecture — the current system, in diagrams

**Living document.** It describes what is true on `next` *right now*, and it is updated in the same PR as any change to structure: projects, runtime components, ports, config keys, or the startup flow (CLAUDE.md rule 9). The *why* behind each piece lives in `docs/DECISIONS.md`. This file is the *what* and *how it connects*.

**State as of v2.0.0-alpha (S2 complete):** a single host process that serves MCP over stdio or HTTP, with toolsets that can be changed **while running** through a loopback admin API, plus a separate **ToolBox.Desktop** GUI (home page, toolset pages and settings, start/stop host, tray, single instance) that drives that API. See the Desktop paragraph in section 2 and the roadmap in section 6.

---

## 1. The big picture

```mermaid
flowchart LR
  subgraph Agents["Agents (MCP clients)"]
    CC["Claude Code / Desktop<br/>(stdio)"]
    LM["LLM_Monitor, others<br/>(HTTP)"]
  end

  subgraph Process["ToolBox.Host — one process"]
    T{"Transport<br/>stdio | http"}
    MCP["MCP server<br/>(ModelContextProtocol SDK)"]
    COMP["AddToolBoxServer()<br/>composition root"]
    CAT["ToolBoxCatalog<br/>(the only list of toolsets)"]
    CORE["ToolBox.Core<br/>catalog types · descriptors · server info · logging"]
    REC["ToolsetReconcilerService → ToolsetReconciler<br/>starts toolsets, opens the ToolsetGate"]
    GATE["ToolsetGate + MCP filters<br/>hide closed tools, 'toolset is off'"]
    NOTIF["IToolListChangedNotifier<br/>stdio: sends list_changed · HTTP: no-op"]
    subgraph Enabled["Toolsets (all registered; started and visible only if enabled)"]
      B["Basics<br/>ping · server_info · current_time"]
      V["Voxel<br/>12 shape tools + VoxelWorld"]
      E["Embedded<br/>build tools (off by default)"]
      P["Paint<br/>canvas, 8 tools incl. view_canvas, PaintRenderer (off by default)"]
      F["AI Friends<br/>settings, stores, chat engine, admin routes (incl. SSE chat), no MCP tools (off by default)"]
    end
    VW["VoxelViewerBroadcastService<br/>(WebSocket :8090, loopback by default)"]
    PW["PaintLiveViewer<br/>(page + WebSocket :8096, loopback by default, started by PaintLifecycle)"]
    P -.-> PW
  end

  Browser["Browser viewer<br/>viewer/index.html"]

  CC -- "stdin/stdout JSON-RPC" --> T
  LM -- "HTTP POST /mcp :8080" --> T
  T --> MCP
  COMP --> CAT --> Enabled
  COMP --> CORE
  COMP --> REC --> GATE
  REC -- "gate snapshot changed" --> NOTIF -- "list_changed (stdio only)" --> T
  MCP --> GATE --> B & V & E & P
  REC -- "Start / Stop" --> VW
  V --> VW -- "world updates" --> Browser
```

Reading the picture:
- **Agents** connect over one of two **transports** (ADR-007). The transport is picked at startup by `--transport`, then the `TOOLBOX_TRANSPORT` env var, then `appsettings.json`; the default is stdio.
- **`AddToolBoxServer()`** is the composition root: the single place that decides what the server *is*. Both transports call it.
- **`ToolBoxCatalog`** is the only place toolsets are named. Every toolset is registered, but only **enabled** ones are started and visible: the reconciler starts them and opens the gate, and the gate hides a disabled toolset's tools and its background services never run (ADR-018, partly superseding ADR-015).
- **Tool-list change notification.** After each reconcile pass, `ToolsetReconcilerService` compares `ToolsetGate.Snapshot()` before and after and, only if the open set differs, calls `IToolListChangedNotifier` once (never at startup or shutdown). `RunStdioAsync` replaces the default no-op with `StdioToolListChangedNotifier`, which sends `notifications/tools/list_changed` on the single long-lived session. Stateless HTTP has no channel that outlives a request, so it keeps the no-op and does not advertise `tools.listChanged`; HTTP clients poll `tools/list`. Push over HTTP waits for the SDK 2.0 evaluation (#77). See ADR-022.
- **Voxel** brings its own background work (ADR-010), now a start/stop lifecycle rather than a container-started service, which streams world changes to a browser viewer. The agent never talks to that channel.

- **AI Friends** (#186, epic #184) is opt-in with **no MCP tools** (the chat lives in the admin plane, ADR-035; F1 is complete, see "AI Friends F1 as shipped" below). `FriendsSettings` (`ollamaUrl`, `allowRemoteOllama`, `defaultModelId`, `requestTimeoutSeconds`; a non-loopback host needs `allowRemoteOllama`, while `localhost`, `127.0.0.0/8`, `::1` and `host.docker.internal` are always allowed, judged by name without DNS). `OllamaProbe` does `GET /api/tags` with a 2 s timeout and sets `friends.llm` in `ComponentStatusRegistry` to `ok`, `unavailable: cannot connect`, `unavailable: timed out after 2 s` or `unavailable: HTTP <code>` (never the URL, because `/health` shows it). `FriendsLifecycle` probes once on start, then seeds the data folder on first start (a disk error fails the start with a reason), and removes the key on stop; no timer. **Storage (#187):** under `IToolsetStorage.DirectoryFor("friends")`, created lazily by the first write (a toolset that was never started leaves nothing): `characters/<id>.json` (Character Card V3), `models.json`, `user.json`, `templates/default-system.txt`, `conversations/<id>.jsonl` (header line, then one message per line; append + flush, rewrite via temp + move on edit or delete) and a `.seeded` marker. Seeding writes two sample characters, three model profiles and the template, create-new only with the marker written last, so a deleted sample stays deleted. Reads never write: a file that won't parse is skipped and reported, and any write that replaces it first copies it to `<name>.bad-<UTC>`. Import through the API is the untrusted path (provenance forced to `imported`, allow-list on `extensions.toolbox`); a card file copied by hand into `friends/characters/` is read as the user's own (its provenance and trustedBy are honored), because writing into the user's data folder already implies full local access. With AI Friends on and Ollama not running, the host reports degraded; that's expected. F-E adds a recheck route over the public `ProbeAsync`.

**Chat engine (#188).** `ChatEngine.SendAsync` / `RegenerateAsync` turn a conversation into a stream of `ChatEvent`s (`state`, `token`, `done`, `error`; the rest of the §2.6 vocabulary is defined but not emitted). `PromptBuilder` orders system template, example turns, history oldest-first, the post-history instruction, then the newest user message last (#208: the user turn must be final, or llama3.x's chat template makes the model emit a stray `assistant` line; this supersedes ADR-036's "post-history last", and the post-history cost is still a fixed part of the budget), inside a budget of `NumCtx − min(1024, NumCtx/4)` with the estimate scaled by a per-model-profile correction factor learned from Ollama's real `prompt_eval_count` (it only rises, capped at 3). One generation per conversation (a second send throws `ConversationBusyException`). A user cancel saves the partial reply with `interrupted: true` (nothing if no token arrived); a model error saves no reply and keeps the user's message, and `RegenerateAsync` answers it without a duplicate. `IChatClient` (Microsoft.Extensions.AI) is the seam; `OllamaChatOptions.cs` is the only file that names the vendor library (an architecture test enforces it). `Done.finishReason` is `stop`, `length` or `other`. The engine keeps `friends.llm` current through `IFriendsLlmStatus`.
- **Paint** (#165, ADR-033) is opt-in: a catalog entry with a settings validator, `PaintSettings` (defaults, minimums and code ceilings), `PaintLimits` (re-reads its settings on every call) and the `PaintCanvas` singleton (#166): an ordered stroke list behind one lock with a `Revision`, which survives off/on, plus eight tools (`PaintTools`). Strokes are the source of truth; a stroke has a kind (path, rect, ellipse, gradient). The painting is saved to `<desired-state dir>/paint/canvas.json` (`PaintPersistence`: `{version, canvas, strokes}`, atomic temp-and-move write, debounced about 2 s after the last write, flushed by `PaintLifecycle.StopAsync`; loaded once on the process's first start; a corrupt file is renamed `.bad`, a newer version is never overwritten). `view_canvas` (#167, ADR-040) renders the snapshot with `PaintRenderer` (SkiaSharp, at output size, deadline checked between strokes) behind `PaintViewer` (clamp, one render at a time, one cached result per revision and size) and returns text then PNG, bounded by Core's `ImageBounds`; P-F adds the viewer.

## 2. Projects and dependencies

```mermaid
flowchart TD
  Host["ToolBox.Host<br/>(exe)"] --> Core["ToolBox.Core"]
  Host --> Basics["ToolBox.Basics"] --> Core
  Host --> Voxel["ToolBox.Voxel"] --> Core
  Host --> Embedded["ToolBox.Embedded"] --> Core
  Host --> Paint["ToolBox.Paint<br/>(SkiaSharp)"] --> Core
  Host --> Friends["ToolBox.Friends<br/>(model client library only in OllamaChatOptions.cs)"] --> Core
```

`ToolBox.Chat` (#190, ADR-038) is a console client for AI Friends (command `toolbox-chat`). Like Desktop it references `ToolBox.Core` only and no packages (a layer test enforces it), finds the host through Core's `HostFinder` (honouring `TOOLBOX_Instance__Dir` and `TOOLBOX_Admin__TokenPath`), reads the admin token, and streams replies over the Friends SSE routes with its own wire types; it is not in the Docker image. Pinned exit codes: 0 ok, 1 unexpected, 2 host unreachable, 3 AI Friends off, 4 invalid arguments.

`ToolBox.Desktop` (Avalonia 12.2.0 GUI shell, ADR-026) is a separate executable. It references `ToolBox.Core` only, never Host or a toolset; the Layer 0 test in `tests/ToolBox.Desktop.Tests` enforces that. It holds the host connection layer (#135, ADR-027) in `Connection/`, with no Avalonia types: `HostLocator` (a thin wrapper over Core's shared `HostFinder`, which also serves the terminal client, #190) reads `host.json`, accepts only loopback URLs (`LoopbackUrl`, in Core) and verifies with `HostProbe`; `AdminClient` (behind `IAdminClient`) calls the admin API with a per-request Bearer token and returns result values (`AdminAccepted`, `AdminConflict`, `AdminProblem`, `AdminUnreachable`, ...) instead of throwing. The window shows the **home page** (#136, ADR-028): `HomeViewModel` polls `GET /status` every 2 s only while the window is visible, through `IHostConnection` (locates the host each tick, reuses one `AdminClient`), and renders a connection banner plus one `ToolsetRowViewModel` per toolset. Toggles send an intent and show `starting`/`stopping` until a poll confirms; polls never overlap. The GUI can also **start and stop the host** (#137, ADR-029): `HostLauncher` spawns `ToolBox.Host --mode background` as a detached child (no shell, no redirected pipes, no job object), waits up to 30 s for `host.json` plus a passing probe, and reads failures from the exit code alone (2 bad mode, 3 port taken, 4 already running = connect). `File → Quit, leave host running` quits the GUI only; `Quit and stop host` calls `POST /shutdown` and never kills by PID. The GUI lives in the **tray** (#138, ADR-030): the window's X hides it (polling stops) and only Quit, app/OS shutdown or Cmd-Q exit; the tray menu is Open, Stop host (shows the window, confirms, stops, GUI stays), Quit (host keeps running). The GUI is **single-instance per user**: `Tray/SingleInstance` takes an exclusive lock file and listens on a current-user-only named pipe that accepts exactly one fixed `activate` message; a second launch sends it and exits. With no tray, X quits as before. **Pages and navigation** (#139): `MainWindowViewModel.CurrentPage` is null for home, otherwise a `PageViewModel` made by `Pages/PageRegistry` (a dictionary from toolset id to factory). An id with no entry gets `GenericToolsetPageViewModel` (state, reason, pinned lock and a JSON settings editor), so every toolset has a page from day one. Home stays alive underneath, so its poll keeps feeding open pages. Clicking a row calls `Open(row)`; the fixed "RAG (coming soon)" entry calls `OpenRag()`, which opens a static stub that is not a toolset (it is absent from `GET /toolsets` and has no toggle). The editor sends `PUT /toolsets/{id}/settings` through `IAdminClient.SetSettingsRawAsync`: a syntax error is caught locally, any other JSON (even a non-object) goes to the server, which decides; a 202 means "Saved, applying…" and the confirmed settings change only with the next poll (ADR-020). Polls update the editor only while it is clean; typed text is never overwritten (a notice plus Reload instead). `ProblemInfo` now carries the problem+json `detail`. **AI Friends launcher (#191, ADR-039):** `Friends/Launch/` (CODEOWNED) holds what starts `toolbox-chat`: `ChatToolResolver` (env var, next to the GUI, dev checkout, else show the command), `DotnetHostFinder`, `ChatCommand` (argument list, validated ids, per-shell quoting), `LaunchFolder` (a 0700 per-user folder, re-checked on use) and `MacTerminalLauncher` (a self-deleting 0700 `.command` script opened with `open -a Terminal`, no shell parses user data). `IAdminClient.SendJsonAsync` is the one narrow door for Friends calls and sends only `friends/…` paths. **The page (#191 step 2):** `Friends/FriendsPageViewModel` + `FriendsPageView`, registered with `PageRegistry.Register("friends", …)` and one DataTemplate, replaces the generic page for that toolset only. It calls the host through `Friends/FriendsClient` (built only on `SendJsonAsync`, with Desktop's own DTOs; a contract test against the real Host guards the shapes and compares the id rule), loads once on open and on Refresh (never polls; `GET /friends/models` calls Ollama), shows a toolset-off state, and Start chat re-validates both ids, then launches on macOS or shows the command with a Copy button (`IClipboardService`) on Linux, Windows or after a failed launch. The remote-Ollama notice names the host only. **Editing (#191 step 3):** `CharacterEditorViewModel` (a form over the Character Card fields; it sends the loaded JSON back with the form laid over it so avatar and voice survive, and never sends `provenance`, `trustedBy` or `unknown`; a new character's id comes from the name and is checked free with `GET` before the `PUT`, adding `-2`, `-3`, so it never overwrites; trust is its own confirmed control calling `PUT …/trust`), `ModelEditorViewModel` (one JSON text box per profile, validated locally, the host is the authority, delete asks first), and import (`IFilePicker`; the file size is checked against the host's 1 MiB cap before the file is read, then `POST …/characters/import` and the dropped fields are listed). All of it goes through `FriendsClient` and the same `friends/` door; no new project, port or setting. **To add a page (S3 voxel, S5 RAG):** one `PageRegistry.Register(id, factory)` call, one `DataTemplate` in `MainWindow.axaml`; registering `rag` replaces the stub. Later S2 issues add more pages.

```mermaid
flowchart LR
  L[Launch] --> C{Lock file free?}
  C -- no --> S[Send activate on pipe, exit]
  C -- yes --> W[MainWindow + tray + pipe listener]
  S -.-> W
  W -- X click --> H[Hide: polling stops]
  H -- tray Open / activate --> W
  W -- tray Quit / Cmd-Q / OS shutdown --> E[Dispose, exit; host keeps running]
  W -- tray Stop host --> D[Show, confirm, POST /shutdown, GUI stays]
```

```mermaid
flowchart LR
  G[ToolBox.Desktop] -- "Start: spawn, no pipes" --> L[HostLauncher]
  L -- "ToolBox.Host --mode background" --> H[Host, detached]
  H -- writes --> F[(host.json)]
  G -- "poll LocateAsync, 30 s" --> F
  G -- "Quit and stop host: POST /shutdown" --> H
  G -- "Quit, leave running: close window" --> X[host keeps running]
```

```mermaid
flowchart LR
  W[MainWindow<br/>visible / minimised] -->|SetVisible| H[HomeViewModel]
  H -->|tick 2 s| C[IHostConnection]
  C --> L[HostLocator<br/>host.json] 
  C --> A[AdminClient]
  A -->|GET /status, PUT enabled| API[(Admin API)]
  H --> R[ToolsetRowViewModel x N]
  R --> V[HomeView]
```

```mermaid
flowchart LR
  L["HostLocator"] -->|TryRead, loopback check, probe| HJ[(host.json)]
  AC["AdminClient"] -->|Read per request| TK[(admin-token)]
  AC -->|"Bearer, no Origin"| AP["Host admin API"]
  L -->|HostRunning.AdminUrl| AC
``` Its test project is the one xunit.v3 project (Avalonia.Headless.XUnit needs v3), using the headless platform with no renderer.

```mermaid
flowchart LR
  subgraph Before
    H1[ToolBox.Host] --> C1[ToolBox.Core]
    T1[Toolsets] --> C1
  end
  subgraph After
    H2[ToolBox.Host] --> C2[ToolBox.Core]
    T2[Toolsets] --> C2
    D[ToolBox.Desktop - new] --> C2
    DT[ToolBox.Desktop.Tests - new] --> D
    DT -. Layer 0 test forbids .-> H2
    DT -. Layer 0 test forbids .-> T2
  end
```

`ToolBox.Core/Toolsets/IToolsetStorage` (ADR-034) hands a toolset its own directory, `<directory of the desired-state file>/<toolsetId>/`; the Host implements it (`HostToolsetStorage`) from the resolved `Desired:Path`, so overriding that path moves all toolset data. The directory is created lazily by the caller. Paint (#166) is the first user; Voxel (S3) and RAG (S5) will reuse it.

`ToolBox.Core/Instance` holds the single-instance lock (`InstanceLock`), the discovery file (`HostInfoFile`, `host.json`) and `HostProbe`; the Host's `BackgroundMode` ties them to startup (ADR-024).

`tests/ToolBox.E2E.Tests` is a black-box test project (#113): it builds the Host but does not reference its assembly, then launches `ToolBox.Host.dll --mode background` as a child process (temp instance dir, all ports `0`, a scrubbed `TOOLBOX_*` environment) and drives it only through `host.json`, the token file, HTTP, a real MCP client and the exit code. Its tests carry `[Trait("Category", "E2E")]` and run only with `TOOLBOX_E2E=1`, so a plain `dotnet test` lists them as skipped. Run them with `TOOLBOX_E2E=1 dotnet test tests/ToolBox.E2E.Tests --configuration Release`.

It also holds the Docker smoke test (ADR-025): `ComposeStack` runs `docker compose -p toolbox-e2e` with the repo's `docker-compose.yml` plus `tests/ToolBox.E2E.Tests/docker-compose.e2e.yml` (container name reset, random published ports read with `docker compose port`), waits for the image's healthcheck, then checks `/health` (version equals `<Version>` in `Directory.Build.props`), a forged Host (421), a foreign Origin (403) and a real MCP `tools/list`, and always runs `down -v`. It needs Docker and `TOOLBOX_E2E=1`.

Rule (ADR-003): **Core knows no toolset.** Only the Host references toolset projects. Each toolset exposes one `CatalogEntry` and one `Add<Name>Toolset()` method (ADR-005, refined by ADR-015).

## 3. Startup flow: how the toolset roster is decided

```mermaid
sequenceDiagram
  participant P as Program.cs
  participant C as Configuration
  participant S as AddToolBoxServer()
  participant K as ToolBoxCatalog / ToolsetCatalog
  participant DI as Service collection
  participant H as Host (running)

  P->>C: build config (appsettings.json, TOOLBOX_* env vars, args)
  P->>S: AddToolBoxServer(services, config)
  S->>S: DesiredStateStore(Desired:Path).Load() — read only, never throws, never writes
  Note over S: corrupt/unsupported → defaults + components.desiredState (degraded)
  S->>K: EnabledResolution.Resolve(config, desired) → desired + effective + pinnedBy
  S->>K: ValidateIds(effective) — unknown id → throw, listing the valid ids (fail fast)
  S->>K: ComposeAll(services)
  K->>DI: entry.Register(services) — EVERY entry, cheap and side-effect-free (ADR-018)
  Note over K: a raw IHostedService in a toolset → throw
  S->>DI: add gate (closed), status board, ToolsetReconciler, ToolsetReconcilerService, AddMcpServer() + gate filters
  P->>H: Build() + Run()
  Note over P,H: HTTP mode: PortTable defaults + validation first;<br/>then probe the MCP port before Kestrel binds (taken → exit 3)
  H-->>H: ToolsetReconcilerService reconciles to the effective roster
  H-->>H: per toolset: Start() succeeds, then the gate opens (voxel: viewer binds its port, or components.viewer = unavailable)
  H-->>H: stderr log "Enabled toolsets: basics"
  Note over DI,H: the container is frozen after Build(), so every toolset is registered<br/>and the gate decides what is started and visible
```

### Where "enabled" comes from (five layers, later wins)

```mermaid
flowchart LR
  D["1. Code default<br/>basics, voxel"] --> A["2. appsettings.json<br/>Toolsets:Enabled"]
  A --> F["3. Desired-state file<br/>(user intent, GUI/admin-API written)<br/>enabled + opaque settings"]
  F --> DES["DESIRED set"]
  DES --> E["4. TOOLBOX_TOOLSETS<br/>operator pin"]
  E --> T["5. In-memory test overrides"]
  T --> EFF["EFFECTIVE set + pinnedBy"]
  F -. "settings always honoured" .-> EFF
  F -. "load status" .-> H["/health components.desiredState"]
```

- **Desired** is layers 1–3: what the user asked for. **Effective** is all layers: what is composed. The gap is reported as `pinnedBy`, so the GUI can show pinned toggles as locked.
- The file overrides layers 1–2 per toolset id, only where `enabled` is set (absent = no opinion).
- When `TOOLBOX_TOOLSETS` is set it is authoritative for `enabled` on **every known id** (named on, unnamed off) and all are marked pinned. Settings still come from the file. The `appsettings` list works the same way, and the file overrides it per id.
- An empty `TOOLBOX_TOOLSETS` enables nothing (the startup log says `(none)`).
- No file means layers 1, 2, 4 and 5 give exactly the pre-#31 result; there is no mode switch.
- Unknown ids in the **file** are preserved on save, ignored with a stderr warning, and never fail startup. Unknown ids in the env var or appsettings still throw.

### The desired-state file

| OS | `LocalApplicationData` | File |
|---|---|---|
| Windows | `%LOCALAPPDATA%` | `%LOCALAPPDATA%\ToolBox\desired-state.json` |
| macOS (.NET 8+) | `~/Library/Application Support` | `~/Library/Application Support/ToolBox/desired-state.json` |
| Linux | `$XDG_DATA_HOME`, else `~/.local/share` | `~/.local/share/ToolBox/desired-state.json` |
| Docker | skipped by default | opt in with a volume plus `TOOLBOX_Desired__Path` |

- Model, versioning and store live in `ToolBox.Core/Desired/` (toolset-agnostic, ADR-003); the merge lives in `ToolBox.Host/EnabledResolution.cs`.
- Schema: integer `schemaVersion` plus sequential migrations. A newer version is `Unsupported` and never overwritten.
- `Load()` never throws and never creates the file. `Save()` (called by the admin API, #35, the only writer) writes a temp file in the same directory, flushes, then renames. A corrupt file is copied to `desired-state.json.bad-<UTC>` only when the next save happens.
- Hand-editing is allowed but unsupported. The host never writes the file.
- **Live changes (#32 step 7):** `ToolsetReconcilerService` also reconciles on a file change and on a manual `IToolsetReconciler.RequestReconcile()`. `DesiredStateWatcher` watches the file's directory (so atomic temp-file renames are seen); events are debounced (300 ms, on `TimeProvider`) into one run. `DesiredRosterSource` calls `Load()` then `EnabledResolution.Resolve` on each trigger, so env pins stay authoritative, and a corrupt or unsupported file keeps the last good roster and reports `components.desiredState`. If the directory is missing or the watcher fails, only manual requests apply. `Load` opens the file with `FileShare.ReadWrite | Delete` so a read never blocks a writer or a rename on Windows, and `Save` retries the final rename briefly (8 x 25 ms, `IOException` only) for readers it doesn't control (#126).

## 4. Ports and endpoints

### Port table

Defined in one place, `src/ToolBox.Host/Ports/PortTable.cs`. Every port and bind address is configuration; there is no automatic reassignment (ADR-016).

| Service | Default port | Default bind | Config keys | Env vars | If the port is taken |
|---|---|---|---|---|---|
| MCP + `/health` (`/mcp`) | 8080 | `127.0.0.1` | `Ports:Mcp:Port`, `Ports:Mcp:Address` | `TOOLBOX_Ports__Mcp__Port`, `TOOLBOX_Ports__Mcp__Address` | **Fail fast:** one stderr line naming the service, port and key, exit code 3 |
| Paint live viewer (#168, ADR-041; page `/` and WebSocket `/ws` on one port) | 8096 | `127.0.0.1` | `Ports:PaintViewer:Port`, `Ports:PaintViewer:Address`; the Paint setting `viewerPort` overrides the port (applies on the next Paint off/on; a PUT equal to the MCP, admin or Voxel viewer port is refused) | `TOOLBOX_Ports__PaintViewer__Port`, `TOOLBOX_Ports__PaintViewer__Address` | **Degrade visibly:** MCP keeps running, `components.paintViewer` shows `unavailable: port 8096 in use`; answers only `localhost`, loopback IPs and the bound address as Host, and only its own Origin; on a wildcard bind `0.0.0.0` / `::` is never an own Host; Docker publishes `127.0.0.1:8096:8096` (same port both sides, else set `viewerPort` to match); the page has browser-side replay (play/pause, scrub, step, 1-200 strokes/s) |
| Admin API (`/api/v1`, #35/#36) | 8095 | `127.0.0.1` (non-loopback is refused at startup) | `Ports:Admin:Port`, `Ports:Admin:Address` | `TOOLBOX_Ports__Admin__Port`, `TOOLBOX_Ports__Admin__Address` | **Fail fast:** same as MCP, naming `Ports:Admin:Port`, exit code 3. HTTP mode only; stdio never opens it |
| Voxel viewer feed (`/voxel/`) | 8090 | `127.0.0.1` (answers `127.0.0.1` and `localhost`) | `Ports:Viewer:Port`, `Ports:Viewer:Address` | `TOOLBOX_Ports__Viewer__Port`, `TOOLBOX_Ports__Viewer__Address` | **Degrade visibly:** MCP keeps running, `/health` shows `components.viewer = "unavailable: port 8090 in use"` |
| MCP over stdio | none | none | none | none | stdout is reserved for protocol messages; logs go to stderr (ADR-004) |

- Port `0` means "let the OS pick" and skips the probe. Tests use it.
- `0.0.0.0` means all interfaces. Containers set it explicitly in the `Dockerfile` and `docker-compose.yml`, because a loopback socket inside a container is unreachable from published ports (ADR-016, revisiting ADR-012).
- The viewer only exists when Voxel is enabled (ADR-012, ADR-015). Never publish the MCP port beyond a trusted network (ADR-008/011).
- Voxel viewer: `viewer/index.html` connects to `ws://127.0.0.1:8090/voxel/`.

### Admin API: control plane vs data plane (ADR-019)

*Friends routes (#189, ADR-037):* the toolset owns its admin routes and the Host calls one mapping method inside the admin group, so they sit behind the same guards.

```mermaid
flowchart LR
  C[Client + token] --> G[Plane separation + admin guard]
  G --> A["AdminApi.MapAdminApi: health, status, toolsets, ..."]
  A -->|"FriendsAdminEndpoints.Map(group)"| F["/api/v1/friends group<br/>filter: toolset on? else 409 toolset-off"]
  F --> S[Stores, ChatEngine, OllamaProbe]
```

*Direction (ADR-035, #185):* the admin port's purpose widens to the control plane **plus private user-facing APIs (loopback, token-guarded)**, so the AI Friends chat (SSE over `POST /api/v1/friends/...`, no MCP tools) sits behind the same guards. The spike proved SSE passes through both middlewares per event.

The HTTP host opens a **second loopback endpoint** on the same `WebApplication`. Agents use MCP (data plane); the GUI and curl use `/api/v1` (control plane). Agents have no route to the control plane, which enforces epic #23 decision 7.

```mermaid
flowchart LR
  A[Agent] -->|MCP| M["Kestrel 127.0.0.1:8080<br/>1 PlaneSeparation<br/>2 McpGuard: Host 421 / Origin 403<br/>/mcp, /health<br/>/api/v1/* gives 404"]
  G[GUI / curl] --> AD["Kestrel 127.0.0.1:8095<br/>1 PlaneSeparation: LocalPort<br/>2 Host 421 / Origin 403<br/>3 Bearer 401<br/>/api/v1/health, /token/rotate"]
  TS[("admin-token 0600")] -.AdminTokenStore, re-read on mtime change.-> AD
  TS -.same-user read.-> G
```

Startup flow in HTTP mode: `AdminTokenStore.EnsureExists()` creates the token file (before any listener opens) → preflight probes both the MCP and admin URLs (exit 3 if either is taken) → Kestrel binds both URLs (admin appended last) → `AdminListener` records the real admin port at `ApplicationStarted`.

Background mode (`--mode background`, #38, ADR-024) adds to that flow: `Program.cs` acquires `instance.lock` before building the app (held by another process: print pid and URLs from `host.json`, exit 4) → normal HTTP startup → at `ApplicationStarted` write `host.json` with the real URLs → on stop, the reconciler stops every toolset, `ApplicationStopped` deletes `host.json`, and the lock is released last. `POST /api/v1/shutdown` triggers that same stop.

```mermaid
flowchart LR
  P[Program.cs --mode background] -->|acquire| L[(instance.lock)]
  L -->|held| E4[print pid + URLs, exit 4]
  P --> A[ToolBoxHttpApp: MCP + Admin + reconciler]
  A -->|ApplicationStarted| HJ[(host.json)]
  C[GUI / CLI] -->|read, verify /health| HJ
  C -->|POST /api/v1/shutdown| A
  A -->|StopApplication| R[reconciler stops toolsets] --> D[delete host.json, release lock]
```

Per request, in order:

1. `PlaneSeparationMiddleware` decides by the socket's `LocalPort`, never the `Host` header: `/api/v1` is 404 on the MCP port; everything except `/api/v1` is 404 on the admin port.
2. `AdminGuardMiddleware` (admin socket only, before routing): `Host` must be `127.0.0.1`, `localhost` or `[::1]` with the admin port, else 421; a present `Origin` must be a loopback origin on the admin port, else 403 (no `Origin` passes). No CORS headers are ever sent. Then `Authorization: Bearer <token>` is required, else 401 with `WWW-Authenticate: Bearer` and an empty body. A token in the query string is not accepted. A `PUT`/`POST` with a body needs `Content-Type: application/json`, else 415.
3. `McpGuardMiddleware` (MCP socket only, ADR-021): `Host` must be a loopback name or listed in `Security:Mcp:AllowedHosts`, compared by hostname only (a published Docker port differs from the listener's), else 421; a present `Origin` must be a loopback origin on any port or listed in `Security:Mcp:AllowedOrigins`, else 403; no `Origin` passes. It covers `/mcp` and `/health`, sends an empty body and no CORS headers. Both guards share `HostOriginPolicy`. If `Security:Mcp:AllowedHosts` is unset, the legacy `AllowedHosts` key is used (ASP.NET's own host filtering then answers 400 first for forged hosts). `McpGuardOptions.LogStartup` warns when MCP binds a non-loopback address with only the defaults.
4. Routing: `MapAdminApi()` returns only the `/api/v1` group.

| Route | Purpose |
|---|---|
| `POST /api/v1/shutdown` | 202, then a graceful stop of the whole host (toolsets stopped through their persist hooks) |
| `GET /api/v1/health` | `{version, uptime}` |
| `GET /api/v1/status` | `status`, `version`, `uptime`, `components`, `desiredState {status, path, reason}`, and a `toolsets` map |
| `GET /api/v1/toolsets`, `GET /api/v1/toolsets/{id}` | Per toolset: `desired`, `effective`, `actual` (`off`, `starting`, `on`, `stopping`, `failed`), `reason`, `pinnedBy`, `settings` (the last three omitted when null), then `id`, `name`, `description` (always present; #134). The metadata comes from `ToolsetCatalog`, the registry of what exists, which holds Id + Name + Description together; `/health` does not carry it. The PUT responses' `toolset` object has the same shape |
| `PUT /api/v1/toolsets/{id}/enabled` | Body `{"enabled": bool}`; 202; 409 `pinned-by-env` when `TOOLBOX_TOOLSETS` pins it |
| `PUT /api/v1/toolsets/{id}/settings` | Body is a JSON object that replaces the toolset's settings; 202; allowed on a pinned toolset. 400 `invalid-settings` (with `errors: [{key, message}]` and a readable `detail`) when the toolset's own validator objects; 500 `settings-validator-failed` if that validator throws (ADR-032) |
| `POST /api/v1/reconcile` | Requests a reconcile; no write; 202 |
| `POST /api/v1/token/rotate` | Replaces the token file; 204, no body; the old token stops working at once |
| `GET /api/v1/friends/status`, `POST /api/v1/friends/recheck` | AI Friends (#189, ADR-037). Owned by the toolset (`ToolBox.Friends/Admin/`), mapped by one `FriendsAdminEndpoints.Map(group)` call. A group filter answers `409 toolset-off` unless the toolset is on. `status` returns `{llm}` (the last probe label or null); `recheck` probes now and returns `{llm}` (200 even when Ollama is down). Step 3 adds `GET /characters`, `GET/PUT/DELETE /characters/{id}`, `POST /characters/import`, `PUT /characters/{id}/trust`, `GET /models`, `PUT/DELETE /models/{id}`, `GET/PUT /user`. Minimal APIs bind handler parameters before endpoint filters run, so no route declares a bound body: each handler reads it with `BodyLimit.ReadJsonAsync` (after the gate; 64 KiB, import 1 MiB; 413 / 400 invalid-body). Step 4 adds `GET/POST /conversations`, `GET/PATCH/DELETE /conversations/{id}`, `POST /conversations/{id}/cancel` (calls `ChatEngine.Cancel`), and the SSE routes `POST /conversations/{id}/messages` and `/retry` (event contract in README and ADR-037; `SseWriter`, `FriendsConversationEndpoints`). The handler takes the engine's enumerator right after accepting the send and disposes it in a `finally`, so a client that disconnects at any point cannot leave the conversation busy. Keep-alive interval: config `Friends:SseKeepAliveMs` (default 15000). The model adapter drops the HTTP connection on cancel, because OllamaSharp does not interrupt a read that is already waiting |

The admin API is the single writer of the desired-state file (ADR-017). Every write is one critical section under `AdminWriteService`'s lock: validate (404 unknown id, 409 pin, 400 body, 400 settings via the catalog entry's optional `ValidateSettings`, ADR-032) → `Load` → change one toolset → `Save` → `RequestReconcile()` → 202. The 202 body describes the state just saved, because `DesiredRosterSource`'s cached view is stale until the reconciler loop refreshes. Errors are `application/problem+json` with a stable `code` (ADR-020). The routes are not MCP tools (decision 7), and `/health` on the MCP port still shows neither `settings` nor `pinnedBy`.

```mermaid
flowchart LR
  G[GUI / curl] -->|token| A["Admin :8095 guarded group"]
  A -->|"1 write lock<br/>2 Load, modify, Save"| F[("desired-state.json")]
  A -->|"3 RequestReconcile<br/>4 202 + resolved view"| R[Reconciler]
  R --> B[ToolsetStatusBoard]
  B -->|read| A
```

**Settings validation (ADR-032), Before → After.** A toolset's catalog entry may carry a `ValidateSettings` delegate. The PUT runs it before anything is written, and the roster runs it on load, where invalid or unknown keys are dropped one by one with a single warning instead of failing.

```mermaid
flowchart LR
  subgraph Before
    P1[PUT settings] --> O1{is object?} --> W1[Save]
    L1[Load file] --> R1[Roster]
  end
  subgraph After
    P2[PUT settings] --> O2{is object?} --> V2{"entry.ValidateSettings"}
    V2 -->|errors| E2["400 invalid-settings"]
    V2 -->|throws| X2["500 settings-validator-failed"]
    V2 -->|ok or no validator| W2[Save]
    L2[Load file] --> S2["drop bad keys, warn once"] --> R2[Roster]
  end
```

**Paint skeleton and live settings (ADR-033), Before → After.** Core gets `IToolsetSettingsSource` (`Get(toolsetId)`), implemented in the Host as `RosterSettingsSource` over `DesiredRosterSource.Current`. The reconciler refreshes that roster on every reconcile, so a toolset that asks per call sees a PUT or a hand edit within about a second, with no restart. The Docker image now publishes for one runtime identifier (`linux-x64` or `linux-arm64`, from `TARGETARCH`), so only one platform's native `libSkiaSharp` ships.

```mermaid
flowchart LR
  subgraph Before
    H1[Host] --> T1["Basics, Voxel, Embedded"]
    D1["Docker publish: portable, no RID"]
  end
  subgraph After
    H2[Host] --> T2["Basics, Voxel, Embedded, Paint"]
    T2 --> PS["PaintSettings.Validate (catalog entry)"]
    T2 --> PL["PaintLimits (per call)"] --> SRC["IToolsetSettingsSource (Core)"]
    SRC --> RS["RosterSettingsSource (Host)"] --> RO["DesiredRosterSource.Current"]
    T2 --> SK["SkiaSharp, one native binary per image"]
    D2["Docker publish: -r from TARGETARCH"]
  end
```

**AI Friends skeleton (#186), Before → After.**

```mermaid
flowchart LR
  subgraph Before
    H1[Host] --> C1["Catalog: basics, voxel, embedded, paint"]
  end
  subgraph After
    H2[Host] --> C2["Catalog: + friends (off by default)"]
    C2 --> FS["FriendsSettings.Validate / From"]
    C2 --> FL["FriendsLifecycle"] --> P["OllamaProbe (GET /api/tags, 2 s)"]
    P --> R["ComponentStatusRegistry: friends.llm"]
    P --> SRC["IToolsetSettingsSource (per call)"]
  end
```

With AI Friends on and Ollama not running, the host reports degraded; that's expected.

**AI Friends F1 as shipped (epic #184), Before → After.** Before: only the skeleton above (catalog entry, settings, probe). After: the whole chat path, all behind the admin guards, with no new port and no MCP tool.

```mermaid
flowchart LR
  subgraph Before
    B1[Host] --> B2["friends: settings + probe only"]
  end
  subgraph After
    D["Desktop: AI Friends page<br/>(status, characters, models, Start chat)"] -->|"admin API, Bearer token"| A
    C["ToolBox.Chat (toolbox-chat)<br/>terminal client"] -->|"admin API + SSE"| A
    A["Host admin port 8095, loopback<br/>/api/v1/friends routes"] --> F["ToolBox.Friends<br/>stores, ChatEngine, PromptBuilder"]
    F --> O["Ollama (local, or remote if allowed)"]
    F --> S[("friends/ files:<br/>characters, conversations")]
    M["MCP agents (8081): no friends tools"]
  end
```

The black-box test in `tests/ToolBox.E2E.Tests` (opt-in, `TOOLBOX_E2E=1`) runs the real Host and the real `toolbox-chat` against a fake Ollama and restarts the host to prove the toggle and the history persist.

linux-arm64 loading is not proven in P-C: Paint is opt-in and Skia loads lazily, and no arm64 job exists. It is a release blocker in P-G (#169).

The token is 32 random bytes (base64url) in `<LocalApplicationData>/ToolBox/admin-token` (mode 0600, directory 0700 on Unix; override `Admin:TokenPath` / `TOOLBOX_Admin__TokenPath`). Comparison hashes both sides with SHA-256 then `FixedTimeEquals`. Replacing the file by hand also rotates the token with no restart. The container sets the path under `/tmp/toolbox` because its user cannot write `/app`.

- Desired-state file path: `Desired:Path` (env `TOOLBOX_Desired__Path`), default `LocalApplicationData/ToolBox/desired-state.json`. Not a port, but the other deployment key the Host reads at startup (ADR-017). The container sets it to `/data/desired-state.json` (a `/data` directory owned by the non-root user, mounted from the compose named volume `toolbox-data`), so toolset storage (ADR-034: Paint's `canvas.json`, Friends files) is writable and survives restarts; `docker compose down -v` resets it.

### Config precedence (highest wins)

```mermaid
flowchart TB
  P1["1. Test overrideUrl, e.g. http://127.0.0.1:0 (MCP only)"]
  P2["2. --urls / ASPNETCORE_URLS (MCP only, kept for compatibility)"]
  P3["3. Test in-memory settings"]
  P4["4. Command line: --Ports:Mcp:Port=9000"]
  P5["5. TOOLBOX_ env: TOOLBOX_Ports__Mcp__Port"]
  P6["6. appsettings.json"]
  P7["7. PortTable code defaults<br/>Mcp 8080 · Admin 8095 · Viewer 8090 · PaintViewer 8096 · bind 127.0.0.1"]
  P1 --> P2 --> P3 --> P4 --> P5 --> P6 --> P7
```

Rows 3–7 are ordinary layered .NET configuration and apply to all three services. Rows 1–2 are MCP-only escape hatches; if `ASPNETCORE_URLS` and `Ports:Mcp:*` are both set, the URLs win and a warning is logged.

### Health check and exit codes

`GET /health` returns `{"status","components","version","toolsets","toolsetDetails","uptime"}`. `toolsets` lists only toolsets that are on. `toolsetDetails` is `{id: {desired, effective, actual, reason?}}` built from the reconciler's `ToolsetStatusBoard`; it is kept apart from `components` because there any non-"ok" string means degraded, whereas an `off` toolset is normal and only `failed` degrades (#32 step 8). `status` is `"ok"` when every enabled component is healthy and no toolset failed, and `"degraded"` when an optional component (today: the viewer) is down or a toolset failed. Both are HTTP 200, so the container healthcheck keeps passing. `components` is `{}` when no component reports (for example Voxel disabled). `components.desiredState` appears only when the desired-state file is unusable: `"corrupt: <reason>"` or `"unsupported: schemaVersion N (this build understands 1)"`. A missing or valid file reports nothing; the host falls back to defaults and keeps running (HTTP 200, `degraded`).

| Exit code | Meaning |
|---|---|
| 0 | Clean shutdown |
| 2 | Unknown transport |
| 3 | A required port (MCP or Admin) is already in use |
| 4 | Background mode: another instance holds the lock (#38) |

## 5. Branches and releases

```mermaid
gitGraph
  commit id: "v1.0.2 (archived v1)" tag: "v1.0.2"
  branch next
  commit id: "M0 cleanup + firmware merge"
  commit id: "S0 catalog (#25 #26 #27)"
  checkout main
  merge next id: "Release v1.1.0" tag: "v1.1.0"
  checkout next
  commit id: "S1 work…"
```

`main` = released and always working; every push to it publishes the Docker image's `:latest`. Releases happen whenever `next` holds something worth shipping (see `docs/AI_WORKFLOW.md`, Releases). `next` = integration. One `claude/issue-*` branch per task.

## 6. Roadmap: where this is heading

| Phase | Milestone | What it changes in the diagrams above | Status |
|---|---|---|---|
| S0 | M2 | Hard-coded toolset chain → catalog + config (§1, §3) | ✅ v1.1.0 |
| S1 | M3 | Adds a **desired-state file**, a **reconciler**, a loopback **admin API** with a token, a port table, and a background run mode. The roster becomes changeable **while running** | ✅ v1.2.0 |
| S2 | M4 | Adds the **ToolBox.Desktop** GUI (Avalonia), which talks to the admin API | ✅ v2.0.0-alpha |
| S3 | M5 | Voxel page, "View world", the world persists across off/on | — |
| S4 | M6 | Copilot registration | — |
| S5 | M7 | **ToolBox.Rag** toolset (SQLite + sqlite-vec, ONNX embeddings) | — |
| S6 | M8 | Installers, start with the OS, v2.0 | — |

Shape as shipped in S2 (from Brainstorm 004). Releases use SemVer tags; a prerelease such as `v2.0.0-alpha` publishes the image as `:2.0.0-alpha`, while `:latest` follows pushes to `main`:

```mermaid
flowchart LR
  GUI["ToolBox.Desktop (GUI)"] -- "admin API (loopback + token)<br/>CONTROL PLANE" --> HOST
  CHAT["toolbox-chat (terminal)"] -- "admin API (loopback + token)<br/>CONTROL PLANE" --> HOST
  subgraph HOST["Background ToolBox.Host"]
    DS[("desired-state file")]
    R["Reconciler"]
    TS["Toolsets (on/off at runtime)"]
    DS --> R --> TS
  end
  Agents["Claude CLI · Copilot"] -- "MCP<br/>DATA PLANE" --> HOST
```

## 7. v2 decisions

These twelve decisions apply to every task in the v2 epic. They are copied from [epic #23](https://github.com/Timothy-Lee-Grant/Tool_Box/issues/23) so agents see them without reading the epic. **The epic is the source of truth; update both together.**

| # | Question | Decision |
|---|---|---|
| 1 | GUI technology | Avalonia; "View world" falls back to the default browser |
| 2 | Where the Host lives | Long-lived background service; the GUI connects to it |
| 3 | "Off" for voxel | Save the world to disk, stop the service |
| 4 | Embedded toolset | Out of the first version. Meaning now: the `ToolBox.Embedded` toolset exists and is registered, but is **off by default** (`Embedded` is not in the default `basics,voxel` roster); it is enabled only by explicit opt-in via configuration or the desired-state file. "Out" means not part of the default experience, not absent from the code |
| 5 | Vector store | SQLite + sqlite-vec by default, pgvector as a second implementation behind the same interface |
| 6 | Embeddings | ONNX in-process |
| 7 | Agent changes its own settings | No, not for now (prompt-injection risk) |
| 8 | Registering with agents | Run the agent's own CLI or show a snippet; no editing agents' config files for now |
| 9 | Copilot target | VS Code Copilot first |
| 10 | Viewer binding in desktop mode | Loopback only |
| 11 | Start with OS | Later (S6) |
| 12 | Project names | ToolBox.Desktop, ToolBox.Rag |

### Decisions from #31 (desired-state file, ADR-017)

- Layering: the file sits between appsettings and the `TOOLBOX_TOOLSETS` pin; the env var is authoritative for `enabled` on every known id, file settings still apply.
- Location: `LocalApplicationData/ToolBox/desired-state.json`, override `TOOLBOX_Desired__Path`; Docker skips it by default.
- Settings are opaque JSON in Core; no per-toolset validation until a toolset needs settings.
- Unknown ids: preserve, warn, never fail. Corrupt file: fall back and report in `/health`. Newer schema: unreadable, never overwritten.
