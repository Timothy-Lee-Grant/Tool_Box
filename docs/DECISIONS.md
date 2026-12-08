# Architecture Decision Records

Append-only. Each record: context → decision → consequences. Reversing a decision gets a new ADR that supersedes the old one, never an edit.

---

## ADR-001 — C# with the official ModelContextProtocol SDK (2026-07-16)

**Context:** Primary future client is LLM_Monitor (Python), but MCP is a language-neutral protocol; server language is independent of client language. Career target is .NET backend roles.
**Decision:** C#/.NET, using the official `ModelContextProtocol` NuGet package. Never hand-roll the JSON-RPC layer.
**Consequences:** Attribute-based tool registration, hosting/DI integration, stdio + HTTP transports for free. Python agents consume the server via `langchain-mcp-adapters`.

## ADR-002 — stdio transport first, HTTP later (2026-07-16)

**Context:** Simplest viable product wins; HTTP adds networking, auth, and container concerns to plan 001.
**Decision:** MVP speaks stdio only. Streamable HTTP (for LLM_Monitor's compose network) is plan 002.
**Consequences:** Architecture must keep transports swappable — hence ADR-003's boundary: only the Host knows the transport.

## ADR-003 — Host / Core / Toolsets project layout (2026-07-16)

**Context:** The platform will grow many toolsets; domain logic and protocol plumbing must not tangle.
**Decision:** Thin Host (composition root only), Core (shared plumbing, no MCP hosting deps), one project per toolset. Separate early, abstract late: no dynamic plugin loader until two real toolsets exist (plan 003).
**Consequences:** A toolset costs the Host one composition line. Tools are testable as plain methods with no server running.

## ADR-004 — stderr-only logging (2026-07-16)

**Context:** In a stdio MCP server, stdout is the JSON-RPC wire. Anything else written there corrupts the protocol, and the failure surfaces as a baffling parse error on the *client*.
**Decision:** `UseStderrOnly()` clears providers and pins console logging to stderr; it is the first line of Host configuration so nothing can register ahead of it.
**Consequences:** Verified by the stdout purity test: `dotnet run --project src/ToolBox.Host 2>/dev/null` must print nothing.

## ADR-005 — Toolsets register via IMcpServerBuilder extensions (2026-07-16)

**Context:** Step 2.4 originally sketched `IServiceCollection` extensions, but tool registration (`WithTools<T>()`) lives on `IMcpServerBuilder`.
**Decision:** Each toolset exposes exactly one public doorway: `Add<Name>Toolset(this IMcpServerBuilder)`, which registers its `ToolsetDescriptor` and its tool types.
**Consequences:** Host composition reads as a fluent list of capabilities and contains zero tool-type names. Toolsets reference the MCP package for attributes, but the *transport* choice remains exclusively the Host's.

## ADR-006 — Target net10.0 (current LTS) (2026-07-16)

**Context:** Scaffolding defaulted to net11.0 because a .NET 11 *preview* SDK was installed. Lesson learned during Step 3: an SDK can compile a target it cannot run — executing net10.0 binaries requires the net10.0 runtime to be installed separately.
**Decision:** Target `net10.0` (LTS, supported to Nov 2028), pinned once in `Directory.Build.props`. Projects must not set their own TFM (csproj values silently override the props file).
**Consequences:** Stable base until 2028; CI pins `dotnet-version: 10.0.x` to match.

## ADR-007 — Single binary, dual transport (2026-07-16)

**Context:** Plan 002 adds streamable HTTP for containerized/remote consumers (LLM_Monitor) while stdio remains the local-client transport. A second Host project was considered.
**Decision:** One `ToolBox.Host` binary; transport selected at startup with precedence `--transport` flag > `TOOLBOX_TRANSPORT` env > `appsettings.json` (default stdio). Shared composition lives in `AddToolBoxServer()`; each path attaches only its wire. HTTP mode runs stateless (SDK recommendation: no session affinity, simpler clients).
**Consequences:** Toolsets/Core needed zero changes to gain a transport (measured: zero diffs in plan 002). The same binary can later run on a Raspberry Pi with a different toolset roster — deployment identity is configuration, not compilation. Cost: the Host carries ASP.NET Core via FrameworkReference even in stdio mode (accepted; shared framework, not published weight per-mode).

## ADR-008 — HTTP security posture v1: unauthenticated, network-isolated (2026-07-16)

**Context:** The HTTP endpoint executes tools on behalf of anyone who can reach it. v1 has no authentication.
**Decision:** Isolation is the control, and it's layered: (1) inside consuming composes (LLM_Monitor) the service publishes **no ports** — reachable only on the internal network, and exposure is a conscious config change (the lockdown-is-a-config-change pattern); (2) Tool_Box's own dev compose publishes `8081:8080` because that file *is* the dev environment; (3) `AllowedHosts` is pinned to loopback + the compose service name per SDK guidance (DNS-rebinding defense — Kestrel doesn't validate Host headers by default); (4) all current tools are read-only.
**Consequences:** Never deploy this endpoint beyond a trusted network segment. Authentication (HTTP auth on the transport) is scheduled for whenever the first non-trusted network appears — and must land *before* any write-classified toolset ships over HTTP. **Superseded in part by ADR-011** (2026-07-21): item (4) turned out to be a promise this project didn't keep literally — read below.

## ADR-009 — Voxel world state: a single global singleton (2026-07-21)

**Context:** Plan 003 is the platform's first stateful toolset. A `VoxelWorld` must persist across tool calls within a session. The "correct" multi-tenant answer would be state scoped per MCP session (the SDK supports per-connection server instances over streamable HTTP), but no real multi-client scenario has been observed yet.
**Decision:** One process-wide singleton `VoxelWorld`, registered the same way `ServerInfoProvider` is — plain `Dictionary`-backed, no locking, no persistence. A reference implementation this toolset is modeled on (a working voxel-builder MCP server) uses the identical pattern for the identical reason: one client, one process, nothing to protect against. Session-scoped state is explicitly deferred until a real multi-client demo needs it — "abstract from evidence, not imagination," the same principle ADR-003 applied to the plugin loader.
**Consequences:** Two simultaneous HTTP-connected agents would edit the same world — a known, accepted v1 limitation, not an oversight. `world.Clear()` affects every connected viewer/client at once. Revisit if/when a genuine multi-client use case appears.

## ADR-010 — Toolsets may register companion `IHostedService`s (2026-07-21)

**Context:** The Voxel toolset needs a live browser viewer, which needs a WebSocket broadcast running continuously — but that has nothing to do with the MCP transport itself, and must work identically whether the Host is running stdio or HTTP (ADR-007's transport independence shouldn't have exceptions for one toolset's demo feature).
**Decision:** Generalizes ADR-005 one step further: a toolset's `Add<Name>Toolset()` extension may register not just tools, but its own `BackgroundService` (`VoxelViewerBroadcastService`), via the ordinary `services.AddHostedService<T>()`. This works unmodified under both Host composition paths (`Host.CreateApplicationBuilder` for stdio, `WebApplication.CreateBuilder` for HTTP) because both ultimately build on the same `Microsoft.Extensions.Hosting` `IHost` — proven directly, not assumed, by booting both shapes with a real WebSocket client attached during plan 003 Step 4.
**Consequences:** A new pattern precedent for future visual/interactive toolsets (a future scene-composer toolset, for example, could reuse this rather than re-deriving it). The companion service binds its own port range (8090-8093 for Voxel), independent of and never colliding with whatever port the MCP HTTP transport itself uses (8080) — verified directly, both running in the same process simultaneously.

## ADR-011 — Supersedes ADR-008 item (4): isolation, not tool classification, was always the real control (2026-07-21)

**Context:** ADR-008 listed "all current tools are read-only" as one of four mitigating factors for the unauthenticated HTTP posture, and its consequences line said authentication "must land before any write-classified toolset ships over HTTP." Plan 003's Voxel toolset is the first write-classified toolset (`place_*`, `remove_box`, `mirror`, `clear` all mutate), and plan 003 explicitly deferred HTTP authentication to a future plan — so shipping Voxel over HTTP now means literally doing the thing ADR-008 said shouldn't happen yet. This was surfaced explicitly to Timothy (plan 003, Stage 3 Step 7.3) rather than silently decided.
**Decision:** Ship Voxel over both transports, preserving ADR-007's "identical toolset roster regardless of transport" invariant. Re-examining ADR-008's own four items: (1)-(3) — no published ports outside a trusted network, dev-only port mapping, `AllowedHosts` pinned against DNS rebinding — are deployment-topology controls that apply equally to read and write tools; they were always the *actual* protection. Item (4) ("all current tools are read-only") was true by coincidence of what had been built so far, not a designed-in gate, and treating it as a hard precondition for every future toolset would mean no write toolset could *ever* ship over HTTP without a full auth implementation first — a much larger bar than this project's staged, evidence-driven process has applied anywhere else.
**Consequences:** Authentication is still real future work, scheduled for "whenever the first non-trusted network appears" exactly as ADR-008 said — that part stands. What's retired is treating tool read/write classification as itself a gating condition. The operative rule going forward: **never publish the HTTP transport's port beyond a trusted network** (ADR-008 items 1-3), regardless of what the toolset roster can do. This was a conscious, reviewed decision (not a silent policy drift) — recorded here specifically so a future reader doesn't find write tools shipping over HTTP and wonder whether ADR-008 was simply forgotten.

## ADR-012 — Voxel viewer listener binds all interfaces; its port is exposed independently of the MCP endpoint (2026-07-25)

*Superseded in part by ADR-016: the "always bind all interfaces" decision. The viewer is now loopback by default and a container opts in to `0.0.0.0`. The independent-exposure reasoning below still stands.*

**Context:** `VoxelViewerBroadcastService` (plan 003, ADR-010) bound its `HttpListener` to `http://127.0.0.1:{port}/voxel/` — correct for the toolset's original direct-on-host reference scenario (stdio, `dotnet run` on the same laptop as the browser), but a real bug once Tool_Box runs inside Docker for LLM_Monitor integration: Docker's `-p hostPort:containerPort` publishing forwards traffic addressed to the *container's* real interface, and a socket bound only to loopback never receives that traffic at all — no `ports:` configuration on any consuming compose could have worked around this, because the listener itself was never reachable from outside its own container's network namespace. Found while wiring up the viewer through LLM_Monitor's compose, where the tool calls themselves were already confirmed working over the MCP endpoint, but the browser viewer had never worked through any Docker path — not a regression, a gap present since plan 003 shipped.

**Decision:** Two changes, kept conceptually separate: (1) the listener now binds `http://+:{port}/voxel/` (HttpListener's strong wildcard — all interfaces), the same class of fix `ToolBoxHttpApp.cs` already needed for the MCP endpoint (`ASPNETCORE_URLS=http://0.0.0.0:8080`), just expressed in `HttpListener`'s own prefix syntax rather than Kestrel's; `+` still accepts loopback connections, so the direct-on-host scenario is unaffected. (2) Publishing the viewer's port (8090) is treated as its own, separate exposure decision from the MCP endpoint's (still unpublished per ADR-008/011) — because the viewer channel is receive-only and human-eyes-only by construction (`VoxelViewerBroadcastService`'s own doc comment: "the agent never talks to this"), exposing it carries none of the tool-execution risk ADR-008's lockdown posture is actually guarding against. Tool_Box's own dev compose and LLM_Monitor's consuming compose both now publish `8090:8090` explicitly, while the MCP port (8080) stays unpublished in the consuming compose exactly as before.

**Consequences:** Requires a new image publish before the fix takes effect anywhere it's consumed as a pinned tag (LLM_Monitor's compose currently pins `ghcr.io/timothy-lee-grant/tool_box:1.0.1`, built before this fix — the `ports:` entry added there is inert until a newer tag is pinned). `docs/TOOL_CATALOG.md`'s Voxel notes and `docker-compose.yml` both updated to stop asserting `127.0.0.1` as the bind address while still being accurate that `127.0.0.1`/`localhost` is exactly what a *host machine* browser should point at once the port is published. Establishes a reusable precedent: a toolset's companion infrastructure (ADR-010) can have its own exposure posture, decided independently of the MCP transport's, provided the reasoning (what capability does this channel actually grant a caller?) is written down here rather than assumed by analogy.

## ADR-013 — Issue-driven AI workflow: the GitHub issue is the task's memory (2026-11-06)

*Superseded in part by ADR-023: "one approved step at a time" and "Timothy merges PRs". The issue-as-memory model, the stage labels, the specialist agents and the `next`/`main` split still stand.*

**Context:** Development so far used long, staged implementation-plan documents, plus a `CLAUDE.md` that held every convention. Every agent session loaded all of it regardless of the task, so context grew with the project rather than with the task. The next phase (v2: GUI control center + RAG, plus consolidating old branches) is larger than any plan so far, and `main` must stay stable because it is linked from Timothy's résumé.
**Decision:** Work is tracked as GitHub issues and executed by Claude through `anthropics/claude-code-action` (`.github/workflows/claude.yml`), triggered by `@claude` mentions or the `claude` label. Memory is layered: `CLAUDE.md` holds only global facts and rules; the issue thread (body + comments, with an end-of-session `## Session notes` comment) holds task state; ADRs hold durable decisions; documentation conventions moved to `Documentation/CONVENTIONS.md`. The existing five-stage process is kept as `stage-*` labels. Specialist subagents (`planner`, `reviewer`, `lecturer`) run in fresh contexts. Verification is delegated to CI. All agent PRs target a new `next` integration branch; `main` changes only by an explicitly reviewed merge.
**Consequences:** Session context is bounded by the issue rather than by the project. The workflow file must live on the default branch (`main`) for issue events to fire, so this one docs-and-config change is merged to `main`; every later change goes through `next`. Agent runs consume the Claude subscription's usage (or API credit, if switched to a key), and Actions minutes are free for this public repo. The queue runner (`claude-queue.yml`) is manual-only until the interactive mode has proved itself. Plans 001–005 remain as the historic record.

## ADR-014 — v1 is archived as tag `v1.0.2` plus a GitHub Release, not a folder; v2 evolves in place (2026-11-07)

**Context:** Before the v2 work (GUI control center, RAG, Embedded toolset), v1 — a simple MCP server with the Basics and Voxel toolsets, plus its lectures, plans and ADRs — needed to stay permanently findable as a reference and study record. Three options were compared in issue #10: (1) a tag plus GitHub Release, (2) an `OlderImplementation/` folder, (3) keep v1 in place with no archive. Issue #11 separately decided that v2 evolves the existing Host/Core/Toolset code through a toolset-catalog seam rather than being rewritten.
**Decision:** Archive v1 as the **existing annotated tag `v1.0.2`** (the merge of PR #4, "Fixing Issues With Voxel World Viewer") with a GitHub Release carrying notes: what v1 is, links to its lectures, plans and ADRs, and `git checkout v1.0.2`. No new tag is created and there is no `archive/v1` branch. `v1.0.0` and `v1.0.1` stay untouched. No code is copied into a folder. `Documentation/` stays in place and intact, and `README.md` gains a "v1 archive" section pointing at the release.
**Consequences:** A tag is an immutable pointer, so there is no second copy of the code to build, test, or drift. CI and the Dockerfile are unaffected (`ci.yml` builds only what it checks out). Reusing an existing tag avoids re-triggering `docker_image_release.yml` (which fires on `v*.*.*`); Timothy confirmed a Docker publish would have been acceptable, but it is not needed. Cost: browsing v1 code means opening the tag on GitHub or checking it out, rather than seeing a folder. Lectures written after the tag exist only in the working tree, which is why `Documentation/` must never be moved.

## ADR-015 — Toolsets are composed from a catalog plus configuration; disabled toolsets are never registered (2026-11-08)

*Superseded in part by ADR-018: the "disabled toolsets are never registered" rule. Every toolset is now registered and the reconciler gates what is started and visible. The catalog, the config layering and the fail-loud rule for unknown ids still stand.*

**Context:** `ToolBoxServerComposition` hard-coded `.AddBasicsToolset().AddVoxelToolset()`, so the roster was fixed at compile time. The v2 GUI (S1/S2) needs to toggle toolsets, and the Embedded toolset must exist without being on by default. ADR-003 forbids Core from referencing any toolset, and Core must stay free of the MCP package.
**Decision:** Core defines `ToolsetCatalogEntry(Id, Name, Description, Action<IServiceCollection> Register)` and `ToolsetCatalog` (rejects blank/duplicate ids, case-insensitive; `Compose` throws on an unknown id and lists the valid ones). Each toolset exposes one `CatalogEntry` beside its `Add<Name>Toolset()` doorway; the doorway is refined, not superseded (ADR-005 still holds). The Host's `ToolBoxCatalog` is the only list of entries. `Register` takes `IServiceCollection` rather than `IMcpServerBuilder`, which keeps Core MCP-free; each entry calls `AddMcpServer()` (proved idempotent by test). The enabled set resolves, last wins: code default (`basics`, `voxel`) < appsettings `Toolsets:Enabled` < `TOOLBOX_TOOLSETS` (comma-separated, its own key so arrays don't merge by index) < in-memory overrides. An explicitly empty `TOOLBOX_TOOLSETS` enables nothing. Only enabled entries' `Register` runs, so a disabled toolset's tools, descriptor and hosted services (ADR-010) never exist. The Host logs the enabled toolsets on stderr at startup (ADR-004). The release version moves to 1.1.0, set once in `Directory.Build.props`.
**Consequences:** Default behaviour is unchanged (Basics + Voxel). Registering everything and filtering at runtime was rejected: more code, and Embedded's firmware lookup would still run. A bad id fails startup loudly. Changing toolsets still needs a restart; live switching and any control API are S1+. Adding a toolset is one project reference plus one line in `ToolBoxCatalog.Create`. `/health` now reports `1.1.0.0`.

## ADR-016 — Bind address is configuration, loopback by default; port conflicts fail fast (the viewer degrades visibly) (2026-11-08)

**Context:** Ports and bind addresses were scattered: Kestrel defaulted to `localhost:8080`, the viewer hard-coded `http://+:8090..8093/` (ADR-012: all interfaces, so Docker publishing works) with a silent fallback to the next port, and a taken MCP port surfaced as a raw Kestrel exception that named no service. A laptop run therefore exposed the viewer on every interface, and a background host could fail mysteriously. Issue #37 (epic #23, decision 10) asked for one port table, conflict detection and loopback in desktop mode.
**Decision:**
- **One table.** `PortTable` in the Host holds the defaults: MCP 8080, Admin 8095, Viewer 8090, all on `127.0.0.1`. It is seeded as the lowest configuration layer (HTTP and stdio), and Voxel reads its own `Ports:Viewer:*` keys from it. Keys are nested: `Ports:<Service>:Port` and `Ports:<Service>:Address`, overridable with `TOOLBOX_Ports__<Service>__Port` and `__Address`. Precedence is in `docs/ARCHITECTURE.md` §4. `ASPNETCORE_URLS` and `--urls` still win for MCP, with a warning if `Ports:Mcp:*` is also set. Port `0` means "OS picks" and skips the probe.
- **Bind address is configuration.** Loopback is the default. Containers set `0.0.0.0` explicitly in the `Dockerfile` and `docker-compose.yml` (`TOOLBOX_Ports__Mcp__Address`, `TOOLBOX_Ports__Viewer__Address`); the Dockerfile no longer sets `ASPNETCORE_URLS`. This supersedes only the "always bind all interfaces" part of ADR-012. The admin address must be loopback: any other value refuses to start. The viewer in loopback mode registers two `HttpListener` prefixes (`127.0.0.1` and `localhost`), because `HttpListener` matches the request `Host` header and `viewer/index.html` connects to `localhost`.
- **Conflict detection (D2 + thin D1).** A pre-flight `TcpListener` probe on the same address as the real bind reports a conflict by service, port, address and config key. The real bind failure is also translated into the same `PortConflictException`, which covers the race between probe and bind.
- **Required vs optional.** MCP is required, so a conflict stops the host with exit code **3**. The viewer is optional: a conflict never crashes the host; it sets `components.viewer` to `unavailable: port N in use`, logs a warning, and MCP keeps working. The 8091–8093 fallback is removed: one fixed port is what the browser page and the compose mapping both assume. Automatic reassignment stays out of scope.
- **Health.** `/health` adds `components` from a Core `ComponentStatusRegistry`. `status` is `"ok"` when every enabled component is healthy and `"degraded"` when an optional one is down, both with HTTP 200 so the container healthcheck keeps passing. The admin API (#35) and the GUI (S2) read the same snapshot.
- **Exit codes** are part of the host's contract: **2** = unknown transport, **3** = a required port is already in use.
**Consequences:** Desktop runs are private to the machine by default. The default MCP bind moves from `localhost` to `127.0.0.1`, which is IPv4 only, so a client that resolves `localhost` to `::1` will not connect (rare; set `Ports:Mcp:Address` to override). Images that still set `ASPNETCORE_URLS` keep working, because it takes precedence by design. A container needs the two bind-address variables or its published ports reach nothing. The stdio transport has no `/health`, so a degraded viewer there only appears as a stderr warning until the admin API exists. A probe cannot be perfect, so the bind-failure translation remains the backstop. The admin port is validated and listed now; #35 adds its listener and probe.

## ADR-017 — Desired-state file: user intent layered between appsettings and the env-var pin (2026-11-09)

**Context:** The GUI and background host (epic #23) need to persist what the user *wants* (which toolsets are on, per-toolset settings) separately from what is running. `TOOLBOX_TOOLSETS` and `Toolsets:Enabled` (ADR-015) are deployment config, a different question from user intent. Decision 7 of the epic says agents cannot change settings, so only the GUI and admin API write.
**Decision:**
- **Layering.** The file is a new layer between `appsettings.json` and `TOOLBOX_TOOLSETS`. Resolution yields *desired* (code default < appsettings < file) and *effective* (after the env-var pin and test overrides), plus `pinnedBy`. When `TOOLBOX_TOOLSETS` is set it is authoritative for `enabled` on every known id (named on, unnamed off), because today's Docker and CI behaviour must not change; file *settings* are still honoured. No file means exactly the pre-file behaviour. Rejected: the file replacing env/appsettings in a mode (two code paths, silently ignored env vars) and the env var seeding the file (write-once magic, makes the host a writer).
- **Location.** `Environment.SpecialFolder.LocalApplicationData/ToolBox/desired-state.json` (per-machine, no roaming, no platform branching; native `~/Library/Application Support` on macOS with .NET 8+). Override with `Desired:Path` / `TOOLBOX_Desired__Path`. Docker skips the file by default; a volume plus the path variable is the opt-in.
- **Format.** JSON, a map keyed by toolset id, `enabled` optional (absent = no opinion), `settings` an opaque `Dictionary<string, JsonElement>` so Core stays toolset-agnostic (ADR-003). Unknown fields round-trip via `[JsonExtensionData]`. Integer `schemaVersion` with a sequential migration table (empty at v1).
- **Store.** `Load()` never throws and never writes, returning Missing/Ok/Corrupt/Unsupported. `Save()` takes a process-wide lock, re-checks the file, writes a temp file in the same directory, flushes, and renames over the target (`0600` on Unix). A corrupt file is copied to `desired-state.json.bad-<UTC>` only at the next save. A newer `schemaVersion` is refused and left byte-identical.
- **Failure policy.** Fail soft: a corrupt or unsupported file falls back to defaults, logs one stderr line and reports `components.desiredState` in `/health` (`degraded`, HTTP 200). A missing file reports nothing. Unknown ids in the file are preserved and ignored with a warning; unknown ids in the env var or appsettings still fail startup, since those are operator errors.

**Consequences:** The roster is still read once at startup; the reconciler (#32) will compare desired and effective, and the admin API (#35) is the only caller of `Save`. Cross-process write safety relies on that single writer. Hand-editing is allowed but unsupported. Per-toolset setting validation is deferred until a toolset defines real settings. A file watcher is deferred to #32.

## ADR-018 — Registration is cheap and side-effect-free; startup is what's gated (2026-11-09)

*Supersedes ADR-015 in part: its "disabled toolsets are never registered" rule. ADR-015 was scoped to startup-only composition (S0), where the roster was fixed at `Build()`. Its catalog, its config layering and its fail-loud rule for unknown ids still stand.*

**Context:** The S1 reconciler (#32) must turn toolsets on and off while the process runs, but the DI container freezes at `Build()`, so a toolset that was never registered can never be switched on. Options compared on the issue: (A) rebuild the inner server, (B) register everything and gate at runtime, (C) one host per toolset. B was chosen: A loses Voxel's world and has no answer for the stdio session, and C is a process supervisor plus an aggregating proxy (out of scope).
**Decision:**
- `ToolsetCatalog.ComposeAll` registers every toolset. Registration must be cheap and side-effect-free: no port binding, no filesystem walk, no background work. Embedded's firmware lookup is a lazy factory resolved in `EmbeddedLifecycle.Start`.
- Side effects live behind Core's `IToolsetLifecycle` (`Start`/`Stop`). `ComposeAll` rejects any toolset that registers a raw `IHostedService`, because the container starts those at boot and nothing can stop them. The Voxel viewer is a restartable singleton driven by `VoxelLifecycle`.
- `ToolsetReconciler` (Core, pure logic, injected `TimeProvider`) diffs desired against actual, starts a toolset then opens the `ToolsetGate`, and closes the gate then stops. A failing toolset is marked `Failed` with a reason and the others carry on. A failed toolset is retried on the next desired change or manual request, with no timed retry. `ToolsetReconcilerService` (Host hosted service) reconciles to `EnabledResolution.Effective` at startup and to nothing at shutdown.
- One choke point: `ToolsetGateFilters` (MCP list and call filters) and `ServerInfoProvider` ask the gate. A closed toolset's tools are hidden from `tools/list`, and a call returns the error `toolset 'x' is off`, not "tool not found". The gate's `Open`/`Close` are internal to Core, `Host` and its tests, so only the reconciler writes it.
- Unknown ids from env or appsettings still fail startup, listing the valid ids (`ValidateIds`).
- Turning Voxel off keeps its `VoxelWorld` in memory; only an explicit reset clears it. S3 adds disk persistence. An occupied viewer port keeps Voxel On with `components.viewer` unavailable (ADR-016).

**Consequences:** Every toolset's tools exist in the container even when off, so every future toolset must follow the "cheap to register" rule; the hosted-service check enforces the most likely violation. HTTP mode is stateless (ADR-007), so changes reach clients on their next `tools/list` or session, and push notifications are #34's concern. File-watch and manual triggers come in a later step of #32.

**Addendum (2026-11-09, review of #32):** The gate fails open for a tool with no owning toolset, because failing closed would hide legitimate tools from every client if the owner map were ever wrong. The guard is a test that every registered `McpServerTool` has an owner, so a violation fails CI instead. The gate covers tools only: resources and prompts would bypass it, and no toolset registers any today. Any future toolset that adds resources or prompts must extend the gate first. `IToolsetLifecycle` also documents that `StartAsync` must leave nothing running if it throws, and `StopAsync` is never called after a failed start.

## ADR-019 — Admin API: a second loopback listener, separated by socket port, guarded by a bearer token (2026-11-10)

**Context:** The GUI (S2) and curl need to read and change toolset state, while agents must not (epic #23, decision 7). Issues #35 (API) and #36 (token) were planned together and ship as two PRs, auth first, so the API never exists on `next` unauthenticated.
**Decision:**
- **Control plane vs data plane.** MCP is the data plane. The admin API is plain minimal-API routes under `/api/v1`, never MCP tools, on its own loopback listener (`Ports:Admin`, 8095) added to the same `WebApplication` as a second URL (admin appended last). A second `WebApplication` and a hosted service owning its own Kestrel were rejected as more ceremony than a loopback API needs.
- **Socket-port separation.** `PlaneSeparationMiddleware` runs first and decides by `HttpContext.Connection.LocalPort`, recorded by `AdminListener` after start (port 0 in tests). `/api/v1` is 404 on the MCP port; everything else is 404 on the admin port. The `Host` header is client-controlled, so `RequireHost` is not a boundary; a test sends a forged `Host` to the MCP port.
- **Token auth.** 32 random bytes, base64url, in a file next to the desired-state file (0600 file, 0700 directory on Unix; Windows relies on the per-user LocalApplicationData ACL). Created at startup with a temp file plus move-without-overwrite so a lost race keeps the winner's token. Sent only as `Authorization: Bearer`; never in a query string, log, response or exception. Compared as SHA-256 hashes with `FixedTimeEquals`. Core owns `AdminTokenStore` so the GUI reads the same file as the same OS user; no endpoint hands the token out.
- **Rotation.** Replacing the file works with no restart (the token is re-read when mtime or length changes), and `POST /api/v1/token/rotate` returns 204 with no body. A CLI is deferred.
- **Rebinding defences.** One guard middleware on the admin socket, before routing and before auth: Host allowlist (loopback names plus the real port, else 421), Origin check (present and not loopback on the admin port, else 403), no CORS headers at all, JSON content type required on writes (415). Because it guards the socket rather than individual routes, a new endpoint cannot bypass it; a test enumerates `/api/v1` endpoints and asserts 401 without a token. Bearer auth is the real barrier; Host/Origin are defence in depth.
- **Startup.** HTTP mode only. The admin port gets the same preflight as MCP (exit 3, naming `Ports:Admin:Port`). **stdio opens no admin listener in v1**: several stdio hosts can run at once and would fight over the port; they still follow the file via the watcher. `Admin:Enabled` is the future switch (it would move the listener into a hosted service and need its own ADR). In Docker the token lives under `/tmp/toolbox` because the non-root user cannot write `/app`.

**Consequences:** The admin port is a required port, so a conflict stops the host. The admin URL being the last entry of `app.Urls` is an assumption pinned by tests; Kestrel options are the fallback. Tests run on real Kestrel through `HttpServerFixture`, since `TestServer` has no socket and cannot test port separation. A test `ModuleInitializer` redirects the token path so tests never touch the real home directory. The MCP port has the same DNS-rebinding exposure and is tracked separately in #66. Toolset endpoints and their write semantics get their own ADR in PR 2.

## ADR-020 — Admin write semantics: 202 Accepted, stable problem codes, one write lock (2026-11-12)

**Context:** With the guarded admin listener in place (ADR-019), the toolset endpoints of #35 make the admin API the single writer of the desired-state file (ADR-017). The reconciler is asynchronous and `RequestReconcile()` returns nothing, so a write cannot honestly claim the toolset has already changed.
**Decision:**
- **202 Accepted, not 200.** A write means "the intent is durable and a reconcile is queued". The body is `{saved, reconcile: "requested", backupPath, toolset}`. `desired` and `effective` are computed from the state just saved, not the roster's cache (stale until the loop refreshes); `actual` may still be the old state and callers poll `GET /status`. `?wait=true` (block until the reconcile finishes) is deferred until the GUI needs it.
- **Errors are `application/problem+json` with a stable `code`:** `unknown-toolset` 404, `pinned-by-env` 409 (nothing written; only `enabled` is pinned, so the settings PUT is allowed), `desired-state-unsupported` 409 (file from a newer build, left byte-identical; body has found and supported versions), `desired-state-write-failed` 500 (previous file intact), `invalid-body` 400; a write without a JSON content type is 415 from the guard. Clients switch on `code`, never on prose.
- **Check order:** unknown id, then pin, then body, then write. Two PUTs rather than one `PATCH`: each is idempotent, maps to one field of `DesiredToolset`, and a settings save cannot clear `enabled`. The settings PUT replaces the whole object and only checks it is a JSON object, since validation is deferred (ADR-017).
- **One write lock.** `AdminWriteService` holds a `SemaphoreSlim` around Load, modify, Save and `RequestReconcile`. The store's own lock covers only `Save`, so without this two concurrent PUTs could both load the same state and lose one change. An unchanged value skips the write but still requests a reconcile; a missing or corrupt file always gets a write.
- **Corrupt file.** `Save` backs it up and replaces it; the response reports `backupPath`. The new file then holds only this one change, because the corrupt state loaded as empty.
- **`POST /reconcile`** only requests a reconcile: no write, no lock, 202.
- **Unchanged:** `/health` on the MCP port still has no `settings` or `pinnedBy` (it is unauthenticated and settings may hold paths); they appear only on the admin API through a separate `AdminToolsetView`.

**Consequences:** The lock is per process; a hand edit during a PUT can still race (accepted, ADR-017). `GET /status` and `/toolsets/{id}` read the roster's cache, so they can lag a hand edit until the reconcile runs; only a write response uses the freshly saved state.

## ADR-021 — MCP port: explicit Host and Origin guard against DNS rebinding (2026-11-12)

**Context:** A malicious page can re-resolve its own name to `127.0.0.1` and make the victim's browser send requests to the MCP port with `Host: evil.example` and `Origin: http://evil.example`. Until now the MCP port relied on ASP.NET's `AllowedHosts`, which ADR-008 item 3 pinned only in our compose file: on desktop it was unset, so nothing was checked, and it never looked at `Origin`. The MCP streamable-HTTP spec requires servers to validate `Origin` (403 when invalid) and accept requests with none. The C# SDK does no Host or Origin checks of its own; its docs point to `AllowedHosts`. Issue #38 makes the port always-on, which widens the exposure window. Real-world precedent: CVE-2026-11624 (googleapis mcp-toolbox, CVSS 9.4) checked `Origin` but not `Host` and was exploitable by rebinding, which is why both checks are required here.
**Decision:**
- **One shared policy, two guards.** `HostOriginPolicy` holds the Host/Origin rules (case-insensitive, trailing dot stripped, IPv6 brackets kept). `AdminGuardMiddleware` uses it with a strict port and an exact-port origin; the new `McpGuardMiddleware` uses it hostname-only.
- **Whole socket, by port.** The MCP guard covers `/mcp` and `/health` and acts only when the request is not on the admin port, the ADR-019 principle: a route added later cannot sit outside it. No `/health` exemption, since it returns toolset details.
- **Host: hostname only on MCP.** Loopback names (`localhost`, `127.0.0.1`, `[::1]`) are always allowed on any port, plus `Security:Mcp:AllowedHosts`. The port is ignored because the Docker published port (`localhost:8081`) differs from the listener's (8080), and rebinding needs an attacker-controlled name, which is what gets rejected. Anything else: **421**, empty body. IP literals stay explicit (not auto-allowed).
- **Origin.** Absent: allowed. Present: a loopback `http`/`https` origin on any port, or one listed in `Security:Mcp:AllowedOrigins`; else **403**. `Origin: null` does not parse and is rejected. No CORS headers, matching admin.
- **Fail closed, loudly.** With no extra names configured, only loopback names pass. `McpGuardOptions.LogStartup` logs a WARN when MCP binds a non-loopback address (wildcards count) with only the defaults, and each rejection logs a WARN naming the rejected value (control characters removed, length capped) and the config key. Wildcard entries in the allowlist are dropped, not honoured.
- **Legacy fallback.** If `Security:Mcp:AllowedHosts` is unset, the bare `AllowedHosts` key is used (unless empty or `*`) with an INFO log suggesting the new key, so external composes such as LLM_Monitor keep working. Our own compose migrates to `TOOLBOX_Security__Mcp__AllowedHosts__0=toolbox` and drops the bare key.
- **400 before 421.** ASP.NET's implicit HostFiltering runs before our middleware and reads `AllowedHosts`; when that key is set, a forged Host gets 400 and never reaches our 421. That is why our compose no longer sets it. Fallback users see 400; a test pins both outcomes.

**Consequences:** Refines ADR-008 item 3 (an explicit, tested guard replaces reliance on one deployment file) and extends ADR-019's rebinding bullet to the MCP port. Desktop HTTP mode is now protected by default. A consumer addressing the server by another name (a LAN name, a service name) must list it, or gets 421. A browser-based MCP client on a non-loopback origin must be listed in `Security:Mcp:AllowedOrigins`. Authentication on the MCP port is still out of scope.

## ADR-022 — Tool-list change notification: stdio push, stateless HTTP pull-only, notify on gate snapshot diff (2026-11-12)

**Context:** The reconciler (#32) changes which tools are visible while the host runs. Connected agents should learn of it via MCP `notifications/tools/list_changed` (#34). A spike on SDK 1.4.1 (characterization tests in `SdkListChangedSpikeTests`) showed: over stdio the server can send it and advertises `tools.listChanged`; over stateless HTTP nothing can be delivered (no long-lived channel; `GET /mcp` returns 405) and the SDK correctly does not advertise `tools.listChanged`.
**Decision:**
- **Fire once per reconcile pass, from `ToolsetReconcilerService` (Host), not from `ToolsetGate` (Core).** Core must not know MCP (ADR-003), and the gate flips several times per pass, which would send a burst while the roster is half-applied.
- **Edge-triggered on a snapshot diff.** The service takes `gate.Snapshot()` before and after each pass and notifies only if they differ. This covers a failed start (the gate is closed again, nothing visible changed) and a start plus a stop in one pass (one notification). Startup and shutdown reconciles never notify.
- **A seam with a no-op default.** `IToolListChangedNotifier` is registered as `NullToolListChangedNotifier` by `AddToolBoxServer`; `RunStdioAsync` replaces it with `StdioToolListChangedNotifier`, which resolves `McpServer` lazily from DI and does nothing before a client exists. A notifier failure is logged to stderr and never stops the loop (ADR-004).
- **HTTP stays stateless and pull-only.** Stateful HTTP was rejected: it reverses ADR-007's stateless choice, needs session tracking, and MCP spec 2026-07-28 removes HTTP sessions in favour of subscriptions. HTTP push comes from a later SDK 2.0 evaluation (#77). A regression test pins that stateless HTTP does not advertise `tools.listChanged`.
- **Test strategy.** Unit tests with a counting fake; an in-process pipe-pair test of the production composition; and one child-process test through the real Host, which is the only test that proves `Program.cs` registers the real notifier.

**Consequences:** Stdio clients refresh immediately; HTTP clients and clients that ignore the notification still get correct state on their next `tools/list`, and a stale call gets `toolset 'x' is off`. When SDK 2.0 lands, the characterization tests will show what changed and the HTTP notifier can be replaced without touching the reconciler.

## ADR-023 — Supervised autonomy: risk tiers enforced by GitHub, auto-merge into `next`, one PR per run (2026-11-14)

**Context:** Under ADR-013 Timothy relayed between GitHub and a chat assistant at every step (open PR, wait for CI, merge, paste output), and the gates had become rubber stamps: PRs #82 and #78 merged before CI or manual checks finished. Epic #84 moves Timothy from in the loop at every step to on the loop at every decision: shaping, exceptions, and milestone acceptance. Phase 1 was built and proven in steps 1-7 (#87, #88, #89, #90, #92, #93, #96).
**Decision:**
- **Approval is a comment, not a label.** An owner comment whose first line starts with `APPROVED` (written `@claude APPROVED ...`), verified through `authorAssociation == OWNER`. Labels can be changed by agents, so they never count. A new plan cancels earlier approvals.
- **Risk tiers enforced by GitHub.** `.github/CODEOWNERS` lists the high-risk paths (workflows, `CLAUDE.md`, `.claude/`, `docs/DECISIONS.md`, Docker files, package versions and `*.csproj`, `scripts/`, `Program.cs`, `ToolBoxHttpApp.cs`, `Ports/`, guards, auth and admin code, plane separation, and the tests of those). The `next-gate` ruleset requires a PR, the `build-and-test` and `docker` checks, an up-to-date branch, and code-owner review (0 other approvals, stale approvals dismissed), with an **empty bypass list**. A naming rule in `CLAUDE.md` says security-boundary code must match a CODEOWNERS pattern. CODEOWNERS protects by path, not intent, so the reviewer also flags low-risk files that add command, file or network capabilities.
- **Auto-merge for every agent PR into `next`.** `gh pr merge --auto --squash <n>`, only into `next`. Low-tier PRs merge when CI is green. High-tier PRs also enable auto-merge and get `needs-timothy`; GitHub holds them until Timothy's code-owner review, so his approval is the single click. A custom risk-gate workflow was rejected as more YAML than CODEOWNERS plus the ruleset, which GitHub enforces itself.
- **One PR per run, one PR per issue.** The push helper allows one branch per run. A continuation workflow that resumes the issue after a merge was deferred to Phase 3: a bot comment fails the `OWNER` filter and does not trigger workflows, so it needs a PAT or App token and widens the trust surface of the workflow that holds write tokens.
- **Single-flight and kill switches.** `claude.yml` uses one repo-wide concurrency group (it removes most conflict and ADR-number races) and skips runs when the issue has `claude:paused` or the repo variable `CLAUDE_PAUSED` is `true`. Never open a new PR while `next` is red; fix or revert in the same run.
- **Syncs and closing.** `main` goes into `next` only by PR with a merge commit (the ruleset blocks pushes). `Closes #N` does not auto-close issues on `next`, so the agent writes "Ready to close" and Timothy closes issues at milestone acceptance. Milestone acceptance is a digest PR (`docs/MILESTONE_DIGEST_TEMPLATE.md`).
- **Allowlist.** `gh pr merge` is allowed only as `--auto` (in `claude.yml` and `.claude/settings.json`). The settings deny entry `Bash(gh pr merge:*--admin*)` probably does not match, since permission patterns are prefix patterns. That is acceptable: the real enforcement is the ruleset's empty bypass list, which stops `--admin` from skipping the gate.

**Consequences:** Supersedes in part ADR-013 ("one approved step at a time", "Timothy merges PRs"). Verified facts: App-opened PRs trigger CI (#88); a low-risk PR merges with no approval (#88, #93, #96); a high-risk PR waits for code-owner review (#89, "Waiting on code owner review"). A GitHub quirk: Timothy's own PRs on CODEOWNERS paths are not blocked, because a code owner cannot be asked to review their own PR, while agent PRs are; no bypass list is needed. A new toolset `.csproj` or package bump always needs Timothy's approval. Phase 2 (independent reviewer workflow and review loop) and Phase 3 (queue) are not built; their triggers need a token decision first.

## ADR-024 — Background run mode: a run profile with an OS-held lock, a verified discovery file, and a graceful-stop endpoint (2026-11-17)

**Context:** The GUI and CLI (epic #23, decision 2) need a long-lived host to connect to, next to stdio and Docker (#38). HTTP mode already ran MCP, the admin API and the reconciler; it lacked a single-instance guarantee, a way for other programs to find it, and a portable graceful stop.
**Decision:**
- **A run profile, not a third transport.** `--mode background` (config key `Mode`, env `TOOLBOX_Mode`) implies HTTP, loopback defaults, the lock and `host.json`. `Transport` stays `stdio|http` (ADR-007). An explicit `--transport stdio` with background mode is a startup error (exit 2).
- **An OS-held file lock is the single-instance authority.** `instance.lock` in the per-user `ToolBox` folder (override `Instance:Dir`) is opened with `FileShare.None` and held for the process lifetime. The OS releases it however the process dies, so there is no stale-lock cleanup. Rejected: the port bind alone (cannot tell our instance from another app), a named `Mutex` (cross-platform semantics), a pid file (goes stale).
- **`host.json` is a hint, never the authority.** Written after Kestrel binds (so port 0 works), holding pid, start time, version and the MCP and admin URLs, never the token (ADR-019). Removed after the toolsets have stopped. Clients verify it with an unauthenticated `GET /health`; a stale file fails that check. A second launch prints `Tool_Box is already running (pid N) - MCP <url>, admin <url>` (or says honestly that `host.json` is missing or unreachable) and exits with **code 4**.
- **`POST /api/v1/shutdown`** on the admin plane (bearer token, 202, then `StopApplication()` after a short delay so the response is delivered). It runs the normal shutdown path, so every toolset's stop/persist hook runs. It is the only portable graceful stop for a hidden Windows process; Ctrl+C and SIGTERM keep working through `ConsoleLifetime`. A token holder could already disable every toolset, so this adds little capability, but it is a new write on the control plane.
- **MCP default stays 8080.** Changing a default touches `Ports/`, Docker, docs and every client config; a collision already fails cleanly (exit 3, naming `Ports:Mcp:Port`) and is fixable with `--Ports:Mcp:Port=8081`.
- **CODEOWNERS** gains `src/ToolBox.Core/Instance/`, `BackgroundMode.cs` and their tests (naming rule: the lock and `host.json` sit next to the token).
- **Known overlap, documented only:** stdio, background and Docker hosts each run Voxel's viewer and compete for port 8090 and keep separate worlds. A follow-up issue covers a fail-soft viewer.

**Consequences:** S2 (GUI/tray) finds the host through `host.json` and quits it through `/shutdown`; S6 (OS service installers) can wrap the same mode. The MCP port can now be up all day with no MCP authentication, so loopback-only by default (ADR-021's guard and non-loopback warning) matters more. HTTP stays pull-only for `tools/list` changes (ADR-022). Exit codes are now an interface: 2 bad transport or mode combination, 3 port in use, 4 already running.


## ADR-025 — E2E tests: a black-box project, gated by trait plus environment variable, with a random-port compose override (2026-11-28)

**Context:** The checks Timothy did by hand for #38, #66 and v1.2.0 (container healthy, forged Host 421, foreign Origin 403, a real MCP client, background-host discovery, toggle and shutdown) needed to be repeatable, and S2's GUI needs its host contract pinned (#113).
**Decision:**
- **One separate project, `tests/ToolBox.E2E.Tests`, black box.** It builds the Host (`ReferenceOutputAssembly="false"`) but references no Tool_Box type; it uses processes, files, HTTP, the MCP client SDK and exit codes only. Anything it can observe is the public contract. Rejected: a folder inside `ToolBox.Host.Tests` (mixes slow with fast, and can reach internals).
- **Two gates.** Every test has `[Trait("Category","E2E")]` and uses `[E2EFact]`, which skips unless `TOOLBOX_E2E=1`. A plain `dotnet test` stays fast and needs no Docker; CI runs `--filter "Category!=E2E"` for the fast path and `--filter "Category=E2E"` with `TOOLBOX_E2E=1` for the E2E step. With the variable set and no Docker, the Docker test fails loudly rather than skipping.
- **Docker test uses the shipped compose file plus an override.** `docker-compose.e2e.yml` resets `container_name` and publishes container ports 8080 and 8090 with no host port; the test runs under project name `toolbox-e2e` and reads the ports with `docker compose port`. It cannot collide with a dev stack on 8081/8090, and it still tests the image, environment and healthcheck that ship. `down -v` runs before and after.
- **`/health` version must equal `<Version>` in `Directory.Build.props`** (compared as four-part versions, since the host reports the assembly version `1.2.0.0`).

**Consequences:** `.github/workflows/ci.yml` needs a hand edit (filter plus an `e2e` job); until then the tests show as skipped in CI. The project path is in CODEOWNERS because it tests guards and the admin plane. Adding an E2E test means adding `[Trait]` plus `[E2EFact]`, nothing else.

## ADR-026 — Desktop GUI: Avalonia 12.2.0, Core-only reference, headless xunit.v3 tests (2026-12-01)

**Context:** Epic #23 (S2) needs a desktop GUI and tray that talks to the background host (ADR-024). S2-A (#133) creates the shell every later S2 issue builds on.
**Decision:**
- **Avalonia is the GUI technology**, plain `net10.0` (no per-OS target), so one CI matrix builds and tests it everywhere. Project: `src/ToolBox.Desktop` (WinExe).
- **Version 12.2.0**, the latest stable 12.x on NuGet when this was written, pinned once as `<AvaloniaVersion>` in the root `Directory.Build.props` and used by both Desktop csproj files, so the Avalonia packages cannot drift apart. Central package management (`Directory.Packages.props`) was considered and left out of scope. **Compiled bindings stay on** (the Avalonia 12 default, also set explicitly); XAML needs `x:DataType`.
- **Desktop references `ToolBox.Core` only** (ADR-003). Never Host, never a toolset; it will reach the host over HTTP like any other client. A Layer 0 test (`ArchitectureTests`) enforces it two ways: the compiled assembly's referenced assemblies, and the csproj `ProjectReference` items (the compiler drops unused references, so reflection alone would miss them). Rule: any `ToolBox.*` assembly except `ToolBox.Core` and `ToolBox.Desktop` is forbidden, so future toolsets are covered with no list to maintain. Its CODEOWNERS entry is added because it guards a boundary.
- **Headless testing with `Avalonia.Headless.XUnit`, no renderer** (`UseHeadlessDrawing`): opens windows and checks the visual tree and bindings with no display server, so Linux CI needs no Xvfb. Screenshot tests are a later switch-on.
- **`ToolBox.Desktop.Tests` uses xunit.v3 (3.2.2)**; every other test project stays on xunit 2.9.3. Avalonia.Headless.XUnit 12.x depends on `xunit.v3.extensibility.core`, with no v2 line. A v3 test project is an `Exe` and carries its own runner. The split is temporary: backlog issue #142 migrates the rest.
- **Not decided here:** whether the GUI polls the host while hidden (decided in the tray/status issues).

**Consequences:** two xUnit generations coexist until #142. A v3 project that discovers zero tests still passes, so CI logs must show `Total` greater than 0 for Desktop.Tests. Docker is unaffected: the image restores and publishes `ToolBox.Host` only.

## ADR-027 — Desktop connection layer: loopback-only URLs, per-request token, result type (2026-12-02)

**Context:** S2-C (#135) gives the GUI its connection to the background host. `host.json` is a hint any process under the user's account can rewrite, and the admin API takes a bearer token. ADR-021 protects the server side against DNS rebinding; the client side needed its own rule.
**Decision:**
- **Loopback-only, client side (counterpart to ADR-021).** `LoopbackUrl` accepts a `host.json` URL only in the forms the Host writes (`BackgroundMode.Reachable`): scheme `http`, host `127.0.0.1` or `[::1]`, an explicit port, no credentials. `localhost` is rejected. `HostLocator` checks both the MCP and the admin URL before it probes, and `AdminClient` re-checks in its constructor, so a tampered file cannot make the GUI send the token to another machine. Redirects are not followed.
- **Token read per request, never cached, never logged.** A missing, empty or unreadable file is one state, `AdminTokenUnavailable(path)`, carrying the path and never the contents (`AdminTokenStore.Read()` cannot tell them apart; Core is unchanged). One 401 re-reads the token and retries once.
- **Result type, not exceptions, for expected outcomes** (202, 204, 409, problem+json, 401, unreachable). Unexpected statuses and unparseable bodies are `AdminProblem`, never success. Caller cancellation throws; only an HttpClient timeout or transport failure is `AdminUnreachable`. One shared `HttpClient` per client with a 5 s default timeout.
- **Desktop declares its own DTOs** (Host's views are internal and Desktop may not reference Host, ADR-026); the real-Host contract test in `Desktop.Tests` is what keeps them in sync. Namespace `ToolBox.Desktop.Connection`.
- **Known limitation:** the locator uses `InstanceLock.DefaultDirectory()` and `AdminTokenStore.DefaultPath()`; a host started with a non-default `Instance:Dir` or `Admin:TokenPath` is not found until a GUI setting exists.

**Consequences:** `src/ToolBox.Desktop/Connection/` and its tests are in CODEOWNERS (they read the admin token). `Desktop.Tests` references the Host project with `ReferenceOutputAssembly="false"` (never `ToolBox.Desktop`) and carries copies of `HostProcess` and `E2EFact` until #142 removes the v2/v3 split. CI's `e2e` job must run `--filter "Category=E2E"` across the solution to include them.

## ADR-028 — Desktop home page: poll `/status` every 2 s while visible, never overlap, never optimistic (2026-12-02)

**Context:** S2-D (#136) is the first page that shows live state. ADR-026 left "does the GUI poll while hidden" open. Writes to the admin API are intents (ADR-020), so the GUI must not claim a toolset changed before the host says so.
**Decision:**
- **One call, `GET /status`,** every 2 s, flat (no back-off). It carries name, description and `Actual` for every toolset, so it feeds the banner and the rows. `HostLocator` runs on every tick, so a host that starts later flips the banner without restarting the GUI (`IHostConnection` is the seam; the real one reuses one `AdminClient` while the admin URL is unchanged).
- **Polls only while the window is visible:** shown and not minimised. Occlusion by other windows is not detected (it differs per OS). Showing polls at once; hiding cancels the timer and any in-flight poll. This closes the open point in ADR-026. Tray polling belongs to the tray issue.
- **Polls never overlap:** a tick that finds a poll in flight is skipped, not queued. The one exception is the extra poll after a toggle, which is queued once.
- **The host's `Actual` is the source of truth** (`off`, `starting`, `on`, `stopping`, `failed`; `DesiredRosterSource.Describe`) and an unknown value is shown as raw text. The GUI adds only a *pending* state (`starting`/`stopping`) between a click and the poll that confirms it: the switch is disabled while pending, one immediate poll follows the 202, and pending clears when `Actual` reaches the requested value, or `failed` after the state was seen to move, or after a 10 s timeout (the row then shows what the host says plus a note). A 409 is no pending state; the next poll re-syncs.
- **Unreachable host: dim, don't clear.** Rows stay (dimmed, not toggleable) and only the banner changes. Banner states: connected, not running, can't read token (path only), token refused (401 twice), unreachable.
- **Time and threading are injected** (`TimeProvider`, a UI-post callback) so layer-1 tests use `FakeTimeProvider` (`Microsoft.Extensions.TimeProvider.Testing`) and no UI timer.
- **Headless tests now use the Skia renderer** (`UseSkia()`, `UseHeadlessDrawing = false`) so `CaptureRenderedFrame()` can write a screenshot; windows still open with no display server.

**Consequences:** `Desktop.Tests` gains two package references (`Avalonia.Skia` arrives transitively; the Testing package is explicit). Rows are matched by id and updated in place, so switches are not re-created per poll. A host started with a non-default `Instance:Dir` is still not found (ADR-027).

## ADR-029 — Desktop GUI may spawn the host: detached child, no redirected pipes, exit-code protocol, `Host:Path` trust (2026-12-02)

**Context:** S2-E (#137) lets the GUI start and stop the background host. This is the first time the GUI executes another program, so what it runs, how, and what survives the GUI closing are all security and reliability decisions.
**Decision:**
- **New capability, stated plainly: `ToolBox.Desktop` spawns a process.** The launcher is `Connection/HostLauncher` (covered by the `Connection/` CODEOWNERS patterns), behind `IHostProcessStarter` so unit tests use a fake.
- **What it runs.** `TOOLBOX_Host__Path` (dev) if set, else `ToolBox.Host(.exe)` then `ToolBox.Host.dll` next to the GUI; a `.dll` runs as `dotnet <dll>`. A configured path that does not exist is an error, never a silent fallback. Trust model: whoever controls the GUI's environment chooses what runs, the same trust as the user's own shell, so the resolved path is always shown in the start and error text. No file-name check (it would only guard against mistakes). No GUI settings file yet; that belongs to the settings issue.
- **Detached child.** `UseShellExecute=false`, `CreateNoWindow=true`, arguments via `ArgumentList`, **no stdout/stderr/stdin redirection** (no pipe for the GUI to leave open, so the host cannot die on a write after the GUI exits) and no job object. The host therefore survives GUI exit on every OS. Dev caveat: Ctrl+C in the terminal that ran the GUI also kills the host (same process group); test "survives" by closing the window.
- **Exit code is the protocol:** 2 bad mode/transport, 3 port taken, 4 already running (not an error: connect), anything else is "exited with code N". A child that exits during the wait fails at once. Ready means `host.json` present and the probe passing (`HostLocator`), polled every 200 ms for at most 30 s.
- **Races:** the host's single-instance lock decides; the GUI has no lock of its own. Start is disabled while a start is in flight.
- **Stopping:** `Quit and stop host` calls `POST /shutdown` only, stops any host (the confirmation says so, even one this GUI did not start), waits up to 5 s for it to stop answering, and stays open with a message on failure. The GUI never kills by PID, because `/shutdown` runs the persist hooks. Closing the window never stops the host. Test code may kill by PID in cleanup; product code may not.
- **Instance dir:** production leaves the launcher's `instanceDir` null; tests set it (and extra environment) so they never touch the real instance folder. ADR-027's limitation still applies.

**Consequences:** the real-Host contract tests in `Desktop.Tests` now spawn hosts and stop them in cleanup (graceful shutdown, then a test-only kill). A GUI-subsystem process on Windows may have no valid std handles for the child to inherit; if the host dies on its first console write there, the fix lives in `Program.cs` (high risk) and is a separate decision.

## ADR-030 — Desktop GUI is single-instance per user: lock file + current-user-only pipe, one fixed message (2026-12-03)

**Context:** S2-F (#138) adds close-to-tray, so the GUI can be alive with no visible window. A second launch must bring the first to the front instead of creating a second window and a second `/status` poller. This is the first time the GUI opens an inter-process channel (a named pipe), so it is a security-relevant decision.
**Decision:**
- **Claim = exclusive lock file** (`FileShare.None`) in the per-user `LocalApplicationData/ToolBox` folder. Exactly one process gets it, even when two start in the same millisecond, and the OS releases it if the first instance crashes, so a stale file never blocks a new launch. A named pipe alone cannot decide a race on every OS (Unix pipes are socket files).
- **Signal = named pipe**, name `ToolBox.Desktop.<user name>` (per user; two logged-in users never collide). `PipeOptions.CurrentUserOnly` on **all** OSes (Windows ACL, Unix socket permissions), on both server and client. Not a loopback port: no port to collide with or to reach from a browser.
- **One fixed message.** The server accepts exactly the 8 bytes `activate` followed by end-of-stream. Reads are capped at 16 bytes and time-limited to 2 s; anything else (empty, wrong, longer, silent) is dropped. Message content is never parsed, logged as a command or acted on; a valid message only raises an `Activated` event, whose handler shows the window.
- **Always one listener armed.** The server allows two pipe instances and re-arms before reading, so a client queued behind a connection is never dropped (found by the junk-message tests).
- **Started before Avalonia** (`Program.Main`), so a signal that arrives while the first window is still being built is remembered and applied when the handler is set. If the guard cannot be set up (folder not writable), the GUI runs without it rather than not at all.
- **Independent of the host.** It does not use the host's instance lock, admin port or token; the host can run or not without affecting which GUI is "first".
- **Tray (same PR):** closing the window hides it only when a tray icon exists (`CloseReason == WindowClosing`); app shutdown, OS shutdown and Cmd-Q still exit. With no tray the window closes and the app exits as before. Tray Quit quits the GUI and leaves the host running; tray Stop host shows the window, asks the same confirmation, then calls `StopHostAsync` and keeps the GUI alive.

**Consequences:** `src/ToolBox.Desktop/Tray/` and its tests are in CODEOWNERS (naming rule: code that opens a connection). Linux is not a GUI target for now. A tray that reports success but is invisible (an unusual desktop) would leave a hidden app; only an exception from tray creation triggers the fallback.

## ADR-031 — Paint renders with SkiaSharp (`SkiaSharp.NativeAssets.Linux.NoDependencies`); ImageSharp ruled out (2026-12-06)

**Context:** P-A (#163, epic #162) chooses the image library for the Paint toolset before P-C builds on it. The choice has to hold for v2 textured brushes and v3 wet mixing (brainstorm 005 §4), not just v1 round strokes. A throwaway spike (draft PRs #171 and #172, both closed unmerged, never in `next`) ran six probes: **a** 50 % alpha round strokes, **b** multiply/overlay/screen, **c** a code-generated brush tip stamped along a curve with seeded jitter, **d** a soft-edged stroke, **e** a custom per-pixel blend, **f** raw pixel read/write, plus a 1000-stroke benchmark at 1000×1000 (warm-up, median of 5). CI run 47578521720; CI artifacts expire after 14 days, so the evidence is copied below.

**Decision:** Use **SkiaSharp** (4.159 in the spike) with **`SkiaSharp.NativeAssets.Linux.NoDependencies`** on Linux. Rule out **ImageSharp**.

**Why ImageSharp is ruled out**
- **Build-time licence key.** `SixLabors.ImageSharp.Drawing` 3.x fails every Release build with `No Six Labors license found` unless a key or `sixlabors.lic` is provided. CI builds Release with `-warnaserror`, and we will not manage a key. We did not bypass the check.
- **Conditional licence.** The Six Labors Split License depends on revenue and on how the consuming code is licensed. Recorded as a point against it, not analysed further.
- **Capability (local run, not CI).** ImageSharp could only be built in Debug on one Linux machine, so its numbers are not repeatable measurements and none of its renders are in an artifact. In that run probes a–f all ran and the 1000-stroke benchmark took about 38 ms (Skia about 92 ms on the same machine). `LineCap.Round` was ignored on 2-point lines (flat ends); 3-point strokes got round caps. It has no shader language, so probe e was a managed per-pixel loop, which is weaker evidence for v3 mixing than a shader.

**Evidence for SkiaSharp (CI, Release, SkiaSharp only)**

| | Linux CI | macOS CI (arm64) | Windows CI | Docker |
|---|---|---|---|---|
| OS | Ubuntu 26.04, uid 1001 | macOS 26.7 | Windows 10.0.26100 | Ubuntu 24.04.5 (`aspnet:10.0`), uid 1654, no apt packages |
| Loads, probes a–f | all ok | all ok | all ok | all ok |
| 1000 strokes, 1000×1000 (median) | 308 ms | 85 ms | 146 ms | 89 ms |

- Every OS is far under the 1 s bar. Probe e is a real SkSL `SKRuntimeEffect`, so a per-pixel blend for v3 is possible.
- **Native size:** `libSkiaSharp` is about 12.5 MB (linux-x64), 13.3 MB (win-x64), 16.1 MB (osx); `SkiaSharp.dll` is 0.6 MB.
- **PNG bytes:** Linux and Docker are byte-identical on every probe. Windows matches Linux except probe c (suspected floating-point differences in the jittered path; not confirmed). macOS differs on all rendering probes. Small anti-aliasing differences are accepted; tests must not compare hashes across OSes.
- **Docker, non-root:** the runtime image is Ubuntu (glibc). `.NoDependencies` loads as `$APP_UID` with no apt packages, so **the real Dockerfile needs no change**. Native loading needs only readable `.so` files under `/app`, not root.
- The Docker proof ran in two jobs (`build-and-test`, which produced the PNGs, and as an E2E-category test).

![Probes a to e rendered by SkiaSharp on Linux CI: crossing 50 % strokes, blend modes, texture stamp, soft stroke, SkSL blend](images/paint-render-spike-skia.png)

*Left to right: a strokes, b blend modes, c texture stamp, d soft stroke, e SkSL runtime effect (Skia, Linux CI).*

**Native packages in a toolset (for S5, #161).** A native dependency is chosen at three levels: the NuGet package carries one native binary per RID, the `.NoDependencies` variant drops the system libraries (fontconfig) that a toolset without text does not need, and the Docker base image ultimately decides what can load (glibc vs musl, which apt packages exist). So a toolset that adds native code must be proven in the real image as the real user, not only on a developer machine. S5 should ask the same three questions of its own native package. See #161.

**Consequences**
- **Nothing ships in the Host from this issue.** P-C (#165) adds the SkiaSharp reference and the toolset skeleton. P-E uses it for rendering.
- **Work for P-C (#165):**
  1. Publish the Host per RID (`linux-x64` and `linux-arm64` for the multi-arch image) so the image does not carry every platform's native `libSkiaSharp` (the package ships all RIDs, about 150 MB that would never load).
  2. `linux-arm64` native loading is **untested** (the spike ran x64 only, and the release workflow builds an arm64 image). P-C or P-G must prove it before relying on it.
- Tests must not compare rendered bytes across OSes; compare within one OS, or by tolerance.
- Adding SkiaSharp package versions touches `*.csproj`, which is a CODEOWNERS path, so P-C is high tier.

## ADR-032 — Host-side settings validation: an optional delegate on the catalog entry (2026-12-07)

*Amends ADR-017 ("per-toolset setting validation is deferred") and ADR-020 (adds two error codes).*

**Context:** Settings are an opaque `Dictionary<string, JsonElement>` (ADR-017, ADR-003), and the admin PUT only checked "is an object". Paint (#165) is the first toolset with real limits that a typo must not be able to remove. Options compared on the issue: (A) a delegate on `ToolsetCatalogEntry`, (B) a validator service in DI, (C) JSON Schema, (D) validate only at `StartAsync`.
**Decision:** (A).
- `ToolsetCatalogEntry` gets an optional last member `ValidateSettings: Func<IReadOnlyDictionary<string, JsonElement>, IReadOnlyList<SettingsError>>?` and Core gets `SettingsError(Key, Message)`. Null means "accept anything", so Basics, Voxel and Embedded are unchanged. It is plain data in and out with no DI, so it runs for a toolset that is switched off. Rejected: B (the admin path would resolve services for a toolset that may be off), C (a new schema package, more than one toolset needs), D (fails late and marks the toolset `Failed`).
- **PUT rejects.** Order: unknown id 404, body shape 400 `invalid-body`, settings 400 `invalid-settings`, then write. The 400 carries `errors: [{key, message}]` for programs and a readable `detail` (`key: message; ...`, at most 5 entries, each message capped, then "…and N more") because the GUI editor shows title + detail only. Unknown keys are errors. The PUT still replaces the whole object, and a missing key means "default", so a validator checks only what is present.
- **Load falls back per key.** When the file holds invalid or unknown keys, only those keys are dropped, with one warning that names the keys (never the values), and the valid keys are kept. If the validator still objects after the drop (a cross-key rule), that toolset's whole settings are treated as defaults. The file is never rewritten, and each distinct warning is logged once, not on every reconcile.
- **A throwing validator never crashes the host.** On load, the toolset's stored settings are treated as invalid (defaults) with one warning naming the exception type only. On PUT it is 500 `settings-validator-failed` (type only, nothing written).
- **Code ceilings (for toolsets).** A setting may lower a limit or raise it up to a ceiling compiled into the toolset, so a settings typo cannot remove a guard against unbounded growth. Paint's step applies this.
**Consequences:** `ToolsetCatalogEntry` is a positional record, so the new optional parameter is source-compatible but not binary-compatible (no other consumers in this repo). Validators run on every roster refresh, so they must be cheap and pure. No toolset has a validator yet; Paint adds the first in the next step, together with a way for a running toolset to read its settings per call.

## ADR-033 — Paint skeleton: live per-call settings via `IToolsetSettingsSource`, code ceilings, a placeholder holder, per-RID Docker publish (2026-12-07)

*Builds on ADR-031 (SkiaSharp) and ADR-032 (validation). Part of #165, epic #162.*

**Context:** ADR-032 let a toolset validate its stored settings, but no running toolset could *read* them: `DesiredRosterSource` is Host-internal and toolsets cannot reference the Host. Paint is the first toolset with limits that must apply to the next call, and ADR-031 left two Docker consequences for this step.

**Decision**
- **Live settings.** Core gets `IToolsetSettingsSource { Get(toolsetId) }`; the Host implements it over `DesiredRosterSource.Current`, which the reconciler refreshes on every reconcile (about a second after a PUT or file edit). A toolset reads it **per call** and never caches. Rejected: reading the file in the toolset (duplicates the loader, ignores env layering), `IOptionsMonitor` (heavier, the roster already watches), restarting the toolset on change (costs a restart and would invite trimming the painting).
- **Limits are code-ceilinged and never trim.** `PaintSettings` has default, minimum and a ceiling per key (`canvasWidth/Height` 64–4096, `maxStrokes` 1–100000, `maxPointsPerStroke` 2–20000, `maxImagePixels` 4096–16777216). The validator rejects out-of-range values on PUT. `PaintSettings.From` never throws: a missing or non-integer value is the default, an out-of-range number is clamped. A lowered limit only refuses new strokes (`PaintLimits.CanAddStroke`); the stored painting is never touched. `viewerPort` is left to P-F because collision checks need Host-level knowledge (`PortTable`).
- **Placeholder holder.** `PaintCanvasHolder` is a singleton with a revision counter, standing in for the painting. It pins "the painting survives off/on" (Paint has no lifecycle, so off/on only flips the gate, like Voxel's world, ADR-018). P-D replaces it with the stroke list; disk persistence comes with P-D and S3.
- **Opt-in.** Paint is in the catalog but not in `DefaultEnabled`.
- **Docker.** The image publishes the Host for one runtime identifier, mapped from `TARGETARCH` (`amd64` to `linux-x64`, `arm64` to `linux-arm64`), `--no-self-contained`. Measured locally on linux-x64: `/app` is 16 MB with exactly one `libSkiaSharp.so`, instead of every platform's binary.
- **linux-arm64 loading is not proven here.** No arm64 job exists and workflows are owner-only. Accepted because Paint is opt-in and Skia loads lazily; the Skia smoke test running inside the arm64 image is a release blocker for the next `next` to `main` release, tracked in #169 (P-G).

**Consequences:** A new native dependency is in the Host build for everyone, but only Paint loads it. The per-RID restore means a plain `docker build` on an unsupported architecture fails loudly. A toolset must treat settings as possibly changing between two calls. `IToolsetSettingsSource` is available to Voxel and Embedded later without another Core change.

## ADR-034 — Toolset storage follows the desired-state path: `IToolsetStorage` (2026-12-08)

*Part of #166 (Paint P-D), epic #162. Builds on ADR-003 (Core knows no toolset) and ADR-017 (desired-state file).*

**Context:** Paint must persist its painting across host restarts, and Voxel (S3) and RAG (S5) will need the same. Hard-coding `DesiredStateStore.DefaultPath()` would put test and manual-check data in the real user folder, because tests and manual checks override `Desired:Path` (`TOOLBOX_Desired__Path`).
**Decision:** Core gets `IToolsetStorage { DirectoryFor(toolsetId) }`. The Host implements it (`HostToolsetStorage`) from the *resolved* desired-state path and returns `<directory of that file>/<toolsetId>/`.
- The id must be lowercase letters, digits and `-` (not starting with `-`), so it cannot escape the root; anything else throws `ArgumentException`.
- The directory is never created by the interface. The caller creates it lazily on first save, so a toolset that never saves leaves nothing behind.
- One source of truth: it is built from `DesiredStateStore.Path`, the same value the roster and the admin writer use.
- Rejected: a per-toolset path setting (every toolset would re-solve the same problem and a typo could write anywhere), and hard-coding the default path (breaks test isolation).
**Consequences:** Overriding `Desired:Path` moves all toolset data with it. In Docker there is no volume, so toolset data is lost with the container (a volume is a later decision). Changing the interface or the layout is a High-tier change (Host composition, ADR log).
