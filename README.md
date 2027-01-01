# Tool_Box

[![CI](https://github.com/Timothy-Lee-Grant/Tool_Box/actions/workflows/ci.yml/badge.svg)](https://github.com/Timothy-Lee-Grant/Tool_Box/actions/workflows/ci.yml)
![.NET 10](https://img.shields.io/badge/.NET-10.0-512BD4)

An MCP (Model Context Protocol) server platform: a thin host that exposes independent, hot-swappable **toolsets** to AI agents — Claude Desktop, Claude Code, and, over HTTP, other agent systems such as [LLM_Monitor](https://github.com/Timothy-Lee-Grant/LLM_Monitor)'s LangGraph tool loop.

The LLM is the brain; this project is the hands.

<p align="center">
  <img src="docs/images/voxel-viewer-castle-grid.jpg" alt="A castle built live by an AI agent through Tool_Box's Voxel toolset, rendered in the browser viewer" width="850">
</p>

<p align="center"><sub>Every block above was placed by a real MCP tool call — <code>place_box</code>, <code>place_cylinder</code>, <code>place_cone</code>, <code>remove_box</code> — over the same wire an agent uses, rendered live in a browser as the calls land. No part of that image was hand-placed.</sub></p>

---

## What this is

Tool_Box is a C#/.NET 10 implementation of an [MCP](https://modelcontextprotocol.io/) server — the same open protocol Claude Desktop, Claude Code, and a growing set of agent frameworks use to call tools. Most MCP servers wrap one API. This one is a **platform**: a Host that knows nothing about any specific capability, a Core library of shared plumbing (bounded output, structured logging, server metadata), and a growing set of **toolsets** — independent class libraries that plug into the Host through exactly one line of composition code each.

Two toolsets exist today:

- **Basics** — connectivity/identity tools (`ping`, `server_info`, `current_time`) that proved the platform's plumbing before anything interesting was built on it.
- **Voxel** — a live, agent-buildable 3D world. Twelve tools (`place_box`, `place_sphere`, `place_cylinder`, `place_cone`, `place_tube`, `mirror`, `remove_box`, ...) that describe *shape*, not coordinates — an agent says "a hollow cylinder, radius 3, height 8," and the server rasterizes that into cubes. Every change broadcasts over a WebSocket to a live Three.js browser viewer, independent of whichever MCP transport the agent is actually connected over.

## What this project demonstrates

Not a list of buzzwords — every line below is backed by something you can actually run or read in this repo.

| Area | Evidence |
|---|---|
| **System architecture under real constraint** | Host/Core/Toolset boundary held through a second toolset with genuinely different needs (stateful, write-classified, its own background service) — with **zero diffs** required in `Core/` (measured, not claimed — see [ADR-003](docs/DECISIONS.md), [ADR-010](docs/DECISIONS.md)). |
| **Protocol & networking depth** | A single binary serving two MCP transports (stdio, streamable HTTP) selected at runtime, plus a hand-rolled `HttpListener`-based WebSocket server with a correct close handshake — a real bug in that handshake was found and fixed during development, not shipped (see [Lecture 004, §9 and §17](Documentation/Learning/004-State-Sockets-And-Shapes.md)). |
| **Testing discipline** | Tests across every test project — pure-logic unit tests, tool-layer functional tests with zero MCP/server involved, and wire-level integration tests that boot the real HTTP app and call it with the real MCP client SDK. CI runs all of it, plus a container boot-and-healthcheck smoke test, on every push. |
| **Engineering judgment under review** | Every non-trivial decision is a dated, append-only [Architecture Decision Record](docs/DECISIONS.md) (12 so far) — including one that explicitly revises an earlier security assumption once circumstances changed, with the reasoning written down rather than silently overridden. |
| **Security posture, stated not assumed** | The HTTP transport's threat model (isolation vs. authentication, what actually gates exposure) is documented and was re-examined, on the record, the moment a write-classified toolset made the original assumption stale ([ADR-008](docs/DECISIONS.md), [ADR-011](docs/DECISIONS.md)). |
| **AI-assisted engineering, done deliberately** | This project is built through a staged process — written design goals → recorded discussion → a reviewed implementation plan → step-by-step permissioned execution — logged in full in [`Documentation/ImplementationPlans`](Documentation/ImplementationPlans/). It's a real, repeatable answer to "how do you use AI tools responsibly as an engineer," not an anecdote. |
| **Communicating technical work** | Every feature has a companion lecture in [`Documentation/Learning`](Documentation/Learning/) written to teach the concepts it required — dependency injection and IoC, hosted-service lifecycles, WebSocket protocol mechanics, discriminated-union patterns in C#, and more, each grounded in this codebase's own files. |

## Architecture

```
  MCP client (Claude Desktop / Code / Inspector / LangGraph agent)
        │  stdio  ─or─  streamable HTTP (127.0.0.1:8080/mcp, /health)
        ▼
  ToolBox.Host        thin composition root: config → toolsets → transport
        │
  ToolSets/*          independent capability libraries (Basics, Voxel, ...)
        │
  ToolBox.Core        shared plumbing: bounded output, server info, logging rules
```

The Voxel toolset also brings its own companion infrastructure — a `BackgroundService` that broadcasts world changes over a WebSocket (`:8090`, independent of the MCP HTTP transport's own `:8080`) to the live browser viewer shown above. It binds loopback only by default; a container opts in to all interfaces explicitly (ADR-016, which revises ADR-012). If its port is taken the viewer is reported as unavailable instead of taking the server down. Ports, bind addresses and conflict behaviour: [`docs/ARCHITECTURE.md` §4](docs/ARCHITECTURE.md#4-ports-and-endpoints). Design rules that held across both toolsets: toolsets never know about the protocol or each other; the Host never contains domain logic; all tool output is bounded; a stdio server's stdout belongs to the protocol — logs go to stderr, always, checked on every change, not assumed.

## Run the GUI (alpha)

> **v2.0.0-alpha.** Windows and macOS only; the Linux GUI is not supported. Not packaged yet (installers are S6), so you run it from source.

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download).

```bash
git clone git@github.com:Timothy-Lee-Grant/Tool_Box.git
cd Tool_Box
dotnet run --project src/ToolBox.Desktop
```

1. The window opens on the home page. If the host is not running it shows a **Start** button; click it (it starts the host in the background).
2. Flip a toolset's switch to turn it on or off. The row shows `starting` or `stopping` until the host confirms.
3. Click a toolset's name to open its page: state, the switch and a JSON settings editor.
4. Closing the window hides it to the tray; **Quit** from the tray (or `File → Quit and stop host…`) ends it.

![The Desktop home page: Basics and Voxel on, Embedded off, and the RAG coming-soon button](docs/images/home-page.png)

*A headless render (Avalonia + Skia on Linux) of the home page with fake host data; fonts differ slightly from a real window.*

Docker note: the `:latest` image is published on every push to `main`; the `v2.0.0-alpha` tag publishes `:2.0.0-alpha`.

## Quickstart

Requires the [.NET 10 SDK](https://dotnet.microsoft.com/download) (current LTS).

```bash
git clone git@github.com:Timothy-Lee-Grant/Tool_Box.git
cd Tool_Box
dotnet build            # zero warnings — Directory.Build.props makes any warning fatal
dotnet test              # runs every test project under tests/
```

The end-to-end tests (background host and Docker container) are skipped by default. To run them, with Docker running:

```bash
TOOLBOX_E2E=1 dotnet test tests/ToolBox.E2E.Tests --configuration Release
```

If both commands finish clean, the environment is verified end to end — nothing below requires anything you haven't already proven works.

## See it build something live

This is the fastest way to see the platform actually do something, using the same MCP wire a real agent uses.

**1. Build once in Release** (register the built DLL, not `dotnet run` — no build system in the protocol's launch path):

```bash
dotnet build -c Release
```

**2. Start the viewer** (a plain static page — no Tool_Box code serves it, no build step required):

```bash
cd viewer && npx --yes serve .        # or: python3 -m http.server 5500
```

Open the printed URL in a browser — it will read **connecting…**, then **live**, showing an empty grid.

**3. Point an MCP client at the Host.** Any of the following work identically — the tool catalog is transport-independent by design:

<details>
<summary><b>Claude Desktop</b> (<code>claude_desktop_config.json</code>)</summary>

```json
{
  "mcpServers": {
    "toolbox": {
      "command": "dotnet",
      "args": ["/absolute/path/to/Tool_Box/src/ToolBox.Host/bin/Release/net10.0/ToolBox.Host.dll"]
    }
  }
}
```
</details>

<details>
<summary><b>Claude Code</b></summary>

```bash
claude mcp add toolbox -- dotnet /absolute/path/to/Tool_Box/src/ToolBox.Host/bin/Release/net10.0/ToolBox.Host.dll
```
</details>

<details>
<summary><b>MCP Inspector</b> (interactive, no client needed)</summary>

```bash
npx @modelcontextprotocol/inspector dotnet src/ToolBox.Host/bin/Release/net10.0/ToolBox.Host.dll
```
</details>

**4. Ask it to build something** — `world_info`, then `place_box`/`place_cylinder`/`place_cone`/`mirror`, in whatever order makes sense for what you're describing. Watch the browser tab; each call renders within about a second. (An agent following `.claude/skills/voxel/SKILL.md` — this project's own skill file — will do this well on its own; ask for "a small castle" and compare the result to the screenshot above.)

<p align="center">
  <img src="docs/images/voxel-viewer-castle-clean.jpg" alt="The same build, edges and grid toggled off for a cleaner render" width="850">
</p>
<p align="center"><sub>Drag to orbit, scroll to zoom, right-drag to pan. <code>F</code> reframes, <code>R</code> toggles auto-rotate, <code>G</code>/<code>E</code> toggle the grid and edges shown above.</sub></p>

<p align="center">
  <img src="docs/images/voxel_world.gif" alt="The world in motion, captured live from the browser viewer as tool calls land" width="850">
</p>
<p align="center"><sub>The world in motion, captured live from the browser viewer as tool calls land.</sub></p>

Full tool reference: [`docs/TOOL_CATALOG.md`](docs/TOOL_CATALOG.md). Design rationale for every non-obvious choice: [`docs/DECISIONS.md`](docs/DECISIONS.md).

## Transports

One binary, two wires, selected at startup — precedence `--transport` flag > `TOOLBOX_TRANSPORT` env var > `appsettings.json` (default: stdio).

| Transport | Start | Use for |
|---|---|---|
| stdio (default) | client launches the DLL | Claude Desktop, Claude Code — local, client-as-parent |
| streamable HTTP | `dotnet run --project src/ToolBox.Host -- --transport http` | remote/containerized consumers (LLM_Monitor); serves `/mcp` + `/health` on `127.0.0.1:8080` by default, stateless |

## Configuration

Every setting can come from `appsettings.json`, a `TOOLBOX_` environment variable (use `__` for `:`), or the command line. Later sources win: defaults < `appsettings.json` < `TOOLBOX_` env < command line.

**Toolsets** — which toolsets are enabled (ADR-015). Default: `basics,voxel`. Every toolset is registered, but only enabled ones are started and visible: a disabled toolset's tools are hidden from `tools/list`, a call to one returns `toolset 'x' is off`, and its background services (e.g. the Voxel viewer on 8090) never run (ADR-018). `Embedded`, `Paint` and `AI Friends` (`friends`, needs a local Ollama; it has no MCP tools by design, the chat lives in the admin plane) are off by default. With AI Friends on and Ollama not running, the host reports degraded; that's expected. See [AI Friends in Docker](#ai-friends-in-docker) for reaching an Ollama on the host from a container. Paint's painting is saved to `paint/canvas.json` next to the desired-state file (so overriding `Desired:Path` moves it), about 2 s after the last stroke and again on shutdown, and is reloaded on the next start. The Paint live viewer (P-F, replay and Docker publishing still to come) serves a page on `http://127.0.0.1:8096/` that shows the painting appearing live (`canvas_info` prints the URL while it runs), loopback only by default, and reports `components.paintViewer` unavailable instead of failing if its port is taken; the optional Paint setting `viewerPort` (1024-65535) overrides `Ports:PaintViewer:Port`, takes effect the next time Paint is switched off and on, and is refused on PUT if it equals the MCP, admin or Voxel viewer port. `view_canvas` returns a text summary then a PNG (default 512 px on the longest side, at most 1024 px and 1 MB; text only, with the reason, if rendering takes over 10 s). In Docker the painting lives in the `toolbox-data` volume (see "Where container state lives" in the Docker section), so it survives restarts and is lost only if you remove the volume. Paint is unverified on linux-arm64 (#169): the native Skia library has not been checked there, and the release does not wait for it. An unknown id fails startup and lists the valid ones. The roster is applied at startup and again live when the desired-state file changes or a reconcile is requested (see the desired-state file below).

```bash
TOOLBOX_TOOLSETS=basics dotnet run --project src/ToolBox.Host -- --transport http
```

**Desired-state file** (ADR-017) — your saved intent: which toolsets are on, plus per-toolset settings. Enabled toolsets are decided, last wins: code default < `appsettings.json` < **desired-state file** < `TOOLBOX_TOOLSETS` < test overrides. `TOOLBOX_TOOLSETS` is an operator pin: when set it decides `enabled` for every toolset (named on, others off), but settings still come from the file. With no file, behaviour is unchanged.

| OS | File |
|---|---|
| Windows | `%LOCALAPPDATA%\ToolBox\desired-state.json` |
| macOS | `~/Library/Application Support/ToolBox/desired-state.json` |
| Linux | `~/.local/share/ToolBox/desired-state.json` (or under `$XDG_DATA_HOME`) |
| Docker | skipped by default |

```bash
TOOLBOX_Desired__Path=/tmp/tb/desired-state.json dotnet run --project src/ToolBox.Host -- --transport http
```

```json
{ "schemaVersion": 1, "toolsets": { "voxel": { "enabled": false } } }
```

- The host reads the file at startup and **again whenever it changes** (edits within about 300 ms are coalesced into one reconcile), so toolsets turn on and off without a restart. It **never creates or writes the file**; the GUI/admin API will be the writer. Hand-editing is allowed but unsupported.
- Turning Voxel off stops the viewer and frees its port; the world stays in memory, so turning it back on restores it. Over stdio, connected clients are sent `tools/list_changed` and can refresh at once; over HTTP (stateless) clients see the change on their next `tools/list`. A call to a toolset that is off returns `toolset 'x' is off`.
- `TOOLBOX_TOOLSETS` still pins `enabled`: file edits to a pinned toolset are ignored.
- The file is only watched if its directory exists when the host starts. Otherwise changes apply on a manual reconcile request (the admin API will expose one in #35).
- A corrupt or newer-version file is left untouched and `/health` shows `status: "degraded"` with `components.desiredState`. At startup defaults apply; while running, the last good roster is kept. A missing file is normal.
- Docker: the image sets `TOOLBOX_Desired__Path=/data/desired-state.json` and `docker-compose.yml` mounts the named volume `toolbox-data` at `/data`, so toggles persist across restarts. The container runs as non-root and `/data` is owned by that user.

**Ports** — one table for all services (ADR-016). The full table, precedence diagram and conflict behaviour are in [`docs/ARCHITECTURE.md` §4](docs/ARCHITECTURE.md#4-ports-and-endpoints).

| Setting | Default | Env var |
|---|---|---|
| `Ports:Mcp:Port` / `Ports:Mcp:Address` | `8080` / `127.0.0.1` | `TOOLBOX_Ports__Mcp__Port` / `__Address` |
| `Ports:Viewer:Port` / `Ports:Viewer:Address` | `8090` / `127.0.0.1` | `TOOLBOX_Ports__Viewer__Port` / `__Address` |
| `Ports:PaintViewer:Port` / `Ports:PaintViewer:Address` | `8096` / `127.0.0.1` | `TOOLBOX_Ports__PaintViewer__Port` / `__Address` |
| `Ports:Admin:Port` / `Ports:Admin:Address` | `8095` / `127.0.0.1` (must be loopback) | `TOOLBOX_Ports__Admin__Port` / `__Address` |

```bash
TOOLBOX_Ports__Mcp__Port=8085 dotnet run --project src/ToolBox.Host -- --transport http
```

- **The default bind is now `127.0.0.1`** (it used to be `localhost` for MCP, and all interfaces for the viewer). Only your machine can connect. Set the address to `0.0.0.0` to listen on every interface; the Docker image and `docker-compose.yml` already do.
- `ASPNETCORE_URLS` / `--urls` still work for MCP and win over `Ports:Mcp:*`.
- **`/health`** also returns `toolsetDetails`: per toolset `desired` and `effective` (they differ only when `TOOLBOX_TOOLSETS` pins the roster), `actual` (`off`, `starting`, `on`, `stopping` or `failed`) and, for `failed`, a `reason`. `toolsets` lists only the toolsets that are on. `off` is normal; a `failed` toolset makes `status` `degraded` while the others keep working.
- **`/health`** returns `status` (`ok`, or `degraded` when an optional component such as the viewer is down or a toolset failed; always HTTP 200) and a `components` map, e.g. `{"viewer":"unavailable: port 8090 in use"}` or `{"desiredState":"corrupt: …"}`.

**Desktop GUI: start and stop the host** — when the host is not running the GUI shows a **Start** button. It runs `ToolBox.Host --mode background` from `TOOLBOX_Host__Path` (a dev setting; point it at the built `ToolBox.Host.dll` and it runs via `dotnet`), or else the `ToolBox.Host` next to the GUI. If neither exists the GUI prints the terminal command: `dotnet run --project src/ToolBox.Host -- --mode background`. `File → Quit, leave host running` (the default) quits the GUI only; `File → Quit and stop host…` asks the host to shut down (`POST /shutdown`). The host survives the GUI closing, but in a dev terminal Ctrl+C also kills a host the GUI started (same process group), so close the window instead.

**Desktop GUI: tray and single instance** — the GUI puts an icon in the tray (Windows notification area, macOS menu bar). Clicking the window's X hides it to the tray and stops its polling; the tray menu has **Open**, **Stop host** (shows the window, asks to confirm, stops the host, the GUI stays) and **Quit** (quits the GUI, the host keeps running). Cmd-Q and OS shutdown still quit. If no tray can be created, X quits as before. Only one GUI runs per user: launching it again brings the first one to the front. Linux is not a GUI target yet.

**Desktop GUI: toolset pages and settings** — click a toolset's name on the home page to open its page: state, reason, the on/off switch (locked when the host's environment pins it) and a JSON settings editor. Save sends your settings as an intent; the page says "Saved, applying…" and shows the host's copy once the next poll confirms it. Invalid JSON is flagged before anything is sent; anything else the host refuses is shown with the host's own message, and your text is kept. If the host's settings change while you have unsaved edits, your text stays and a Reload button appears. "RAG (coming soon)" on the home page opens a placeholder.

**Admin API (HTTP mode only)** — a loopback-only control channel on `127.0.0.1:8095` for the GUI and curl; MCP agents cannot reach it (ADR-019). Endpoints: `GET /api/v1/health`, `GET /api/v1/status`, `GET /api/v1/toolsets[/{id}]`, `PUT /api/v1/toolsets/{id}/enabled`, `PUT /api/v1/toolsets/{id}/settings`, `POST /api/v1/reconcile`, `POST /api/v1/token/rotate`, and for AI Friends `GET /api/v1/friends/status` and `POST /api/v1/friends/recheck` (both answer `409` with code `toolset-off` while AI Friends is off; `recheck` returns `{"llm": "ok"}` or `{"llm": "unavailable: cannot connect"}`; also, all under `/api/v1/friends` and all `409 toolset-off` while it is off: `GET /characters`, `GET|PUT|DELETE /characters/{id}`, `POST /characters/import` (a V3 card as JSON; `201` with `{character, dropped, warnings}`; `400 invalid-card`), `PUT /characters/{id}/trust` (`{"trustedBy": "…"|null}`, the only way to change trust; a character save ignores `provenance` and `trustedBy`), `GET /models` (profiles flagged `pulled`, `installed` tags and the `ollama` label; `200` even when Ollama is down), `PUT|DELETE /models/{id}`, `GET|PUT /user`; list and get responses carry `warnings`. Request bodies are capped (import 1 MiB, the others 64 KiB; `413 payload-too-large`) and malformed JSON is `400 invalid-body`. conversations: `GET /conversations[?characterId=]`, `POST /conversations` (`{characterId, modelId?, title?}`; stores the character's greeting as the first assistant message; `409 model-profile-missing` when the profile does not exist), `GET /conversations/{id}[?limit=&before=]` (newest 50, at most 200, by message-id cursor; `hasMore`; the header and warnings come only without `before`), `PATCH` and `DELETE /conversations/{id}` (`409 busy` while a reply runs), `POST /conversations/{id}/cancel` (`204`, also when nothing runs), and the two streaming routes `POST /conversations/{id}/messages` (`{"text": "…"}`, 64 KiB) and `POST /conversations/{id}/retry`, which answer `text/event-stream`: `event: state` (`thinking`, `speaking`, `idle`), `token` (`{text}`), `done` (`{messageId, usage, finish, interrupted}`), `error` (`{code, message, partial}`) and `: keep-alive` comments every 15 s. Problems known before the first byte (`404 unknown-conversation`, `400 empty-message`, `409 busy`, `409 nothing-to-regenerate`) are normal HTTP errors; later ones are `error` events with the engine's code (`model-error`, `model-not-pulled`, `prompt-too-large`, …). If `error` has `partial: true`, the tokens already shown were **not saved** and the client must discard or mark them. A cancel after tokens ends with `done{interrupted: true}` (the partial reply is saved); a cancel before any token ends with `state idle` and neither `done` nor `error`, so end of stream is the real terminator. Closing the connection cancels the reply. Writes go to the desired-state file and return `202 Accepted`: the change is saved and a reconcile is queued, but `actual` may still show the old state, so poll `GET /status`. Errors are `application/problem+json` with a stable `code`: `unknown-toolset` (404), `pinned-by-env` (409, `enabled` only), `desired-state-unsupported` (409), `desired-state-write-failed` (500), `invalid-body` (400), `invalid-settings` (400, from a toolset's own validator; has an `errors` list), `settings-validator-failed` (500); a write without `Content-Type: application/json` gets 415. Every request needs `Authorization: Bearer <token>`. The host creates the token on first start in `admin-token` next to `desired-state.json` (Linux `~/.local/share/ToolBox/admin-token`, macOS `~/Library/Application Support/ToolBox/admin-token`; override with `TOOLBOX_Admin__TokenPath`). stdio mode never opens it. A non-loopback `Host` gets 421 and a non-loopback `Origin` gets 403.

Linux:

```bash
export TB="http://127.0.0.1:8095/api/v1"
export TOKEN="$(cat "$HOME/.local/share/ToolBox/admin-token")"
```

macOS:

```bash
export TB="http://127.0.0.1:8095/api/v1"
export TOKEN="$(cat "$HOME/Library/Application Support/ToolBox/admin-token")"
```

With the host running (`dotnet run --project src/ToolBox.Host -- --transport http`), expect 401, 401, 200 with JSON, then 404 on the MCP port:

```bash
curl -i "$TB/health"
curl -i -H "Authorization: Bearer wrong" "$TB/health"
curl -i -H "Authorization: Bearer $TOKEN" "$TB/health"
curl -i "http://127.0.0.1:8080/api/v1/health"
```

Expect 421, then 403:

```bash
curl -i -H "Authorization: Bearer $TOKEN" -H "Host: evil.example:8095" "$TB/health"
curl -i -H "Authorization: Bearer $TOKEN" -H "Origin: http://evil.example" "$TB/health"
```

Expect 204, then 401 for the old token; re-run the `export TOKEN=...` line for your OS and the last request returns 200:

```bash
curl -i -X POST -H "Authorization: Bearer $TOKEN" "$TB/token/rotate"
curl -i -H "Authorization: Bearer $TOKEN" "$TB/health"
```

Toolset endpoints (the `TOKEN` and `TB` variables from above). Expect 200 JSON, then 202 with `"desired":false`, then `actual` moving from `on` to `off`:

```bash
curl -s -H "Authorization: Bearer $TOKEN" "$TB/status"
curl -i -X PUT -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" -d '{"enabled":false}' "$TB/toolsets/voxel/enabled"
curl -s -H "Authorization: Bearer $TOKEN" "$TB/toolsets/voxel"
```

Expect 202 twice:

```bash
curl -i -X PUT -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" -d '{"key":"value"}' "$TB/toolsets/voxel/settings"
curl -i -X POST -H "Authorization: Bearer $TOKEN" "$TB/reconcile"
```

Expect 404 `unknown-toolset`, 400 `invalid-body`, then 415:

```bash
curl -i -X PUT -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" -d '{"enabled":true}' "$TB/toolsets/nope/enabled"
curl -i -X PUT -H "Authorization: Bearer $TOKEN" -H "Content-Type: application/json" -d '{"enabled":"yes"}' "$TB/toolsets/voxel/enabled"
curl -i -X PUT -H "Authorization: Bearer $TOKEN" -d '{"enabled":true}' "$TB/toolsets/voxel/enabled"
```

For 409 `pinned-by-env`, restart the host with `TOOLBOX_TOOLSETS=basics` set and repeat the `enabled` PUT. For 409 `desired-state-unsupported`, set `"schemaVersion": 99` in the desired-state file and repeat it; the file stays byte-identical.

Docker check: the container must still start with the admin listener inside it (unreachable from outside, by design). Expect 200 from the curl:

```bash
docker compose up -d --build
curl -i localhost:8081/health
docker compose down
```

**Exit codes**

| Code | Meaning |
|---|---|
| 0 | Clean shutdown |
| 2 | Unknown transport (valid: `stdio`, `http`) |
| 3 | A required port is already in use. The message names the service, port and the setting to change. A taken viewer port does not exit; it shows up in `/health`. |

## AI Friends: install to first chat

AI Friends lets you chat with characters (a name, a personality, a greeting) that run on **your own Ollama**. Nothing leaves your machine unless you point it at another one. It is off by default and has no MCP tools, so agents never see it. This is the whole path, once, in order.

1. **Install Ollama** from [ollama.com](https://ollama.com/download) and start it. It listens on `http://localhost:11434`.
2. **Optional: keep the model files on an external drive.** Models are gigabytes. Ollama reads `OLLAMA_MODELS` for the folder. On macOS the menu-bar app does **not** read your shell's exports, so either run `launchctl setenv OLLAMA_MODELS /Volumes/T7/ollama-models` and restart the app, or quit the app and run `OLLAMA_MODELS=/Volumes/T7/ollama-models ollama serve` in a terminal you keep open. On Linux, set it in the service environment or in front of `ollama serve`.
3. **Pull the default model.**

   ```bash
   ollama pull llama3.2:3b
   ```

4. **Start Tool_Box and turn AI Friends on.** In the GUI (see [Run the GUI](#run-the-gui-alpha)), start the host, then flip the AI Friends switch. Without the GUI:

   ```bash
   dotnet run --project src/ToolBox.Host -- --mode background
   ```

   and send `PUT /api/v1/toolsets/friends/enabled` (see the admin API above), or put `friends` in the roster.
5. **Check Ollama.** Open the AI Friends row, press **Recheck**: the status should read `ok`. If Ollama is not running the host reports degraded; that is expected, and nothing else breaks.
6. **Chat.** In the GUI pick a character and a model and press **Start chat** (macOS opens Terminal; elsewhere it shows a command to copy). Or run the terminal client yourself:

   ```bash
   dotnet run --project src/ToolBox.Chat -- --character juniper
   ```

   Details, slash commands and exit codes are in [Chat from the terminal](#chat-from-the-terminal-ai-friends).

**Where your data lives.** In a `friends` folder next to the desired-state file (Linux `~/.local/share/ToolBox/friends`, macOS `~/Library/Application Support/ToolBox/friends`): `characters/`, `conversations/` (one `.jsonl` file each), `models.json`, `user.json`. Conversations survive a host restart.

**If something is off.**

- *Status says `unavailable: cannot connect`*: Ollama is not running, or `ollamaUrl` in the AI Friends settings is wrong.
- *A model is marked not pulled*: run `ollama pull <tag>` for that profile.
- *`toolbox-chat` exits 3*: AI Friends is off. *Exits 2*: the host is not running or not reachable.

**The 8 GB Mac advice.** Use 3 to 4B models, one at a time, run the host natively (not in Docker, whose VM takes memory the model needs), and quit memory-heavy apps first. `ollama ps` should say `100% GPU` while you chat. The default profile is `llama3.2:3b` with `num_ctx` 8192 and `keep_alive` 10m: it was fastest and lightest in the measurements, ran fully on the GPU at both window sizes, and the larger window gives about twice the history for roughly 0.5 GB more (see [`docs/measurements/ai-friends-models.md`](docs/measurements/ai-friends-models.md)). If it ever reports less than 100% GPU, use `num_ctx` 4096.

**Ollama on another machine.** Set `ollamaUrl` and turn on `allowRemoteOllama`. The connection is plain HTTP, so only do this on a network you trust; the AI Friends page shows which host your conversations go to.

**Docker.** A container can reach the Ollama on its host, but chatting needs a native host: see [AI Friends in Docker](#ai-friends-in-docker).

## Chat from the terminal (AI Friends)

`toolbox-chat` is a small terminal client for AI Friends. It talks to the background host's admin API, so start the host first (`dotnet run --project src/ToolBox.Host -- --mode background`, or from the GUI) and turn AI Friends on. It is not part of the Docker image.

```bash
dotnet run --project src/ToolBox.Chat -- --character juniper
```

- **Arguments.** `--character <id>`, `--model <id>` (a model profile id), `--conversation <id>`. With no arguments it shows a picker (resume a conversation, or choose a character and a model). `--conversation` resumes (adding `--model` switches that conversation's model first) and cannot be combined with `--character`. Without a terminal and without `--character` or `--conversation` it exits with code 4 instead of waiting.
- **While chatting.** Replies stream as they arrive. **Ctrl-C during a reply** asks the host to stop it (the part already shown is saved and marked interrupted); a **second Ctrl-C** quits. Ctrl-C at the prompt quits. If a reply fails after some text was shown, that text is marked `[not saved]`. Slash commands: `/new`, `/model [id]`, `/character [id]`, `/history` (20 earlier messages at a time, printed below what is on screen), `/retry`, `/quit`, `/help`. Start a message with `//` to send a literal leading `/`.
- **Finding the host.** From `host.json` and the `admin-token` file in the per-user `ToolBox` folder. To use a host started with a different folder or token path, set the same variables the host reads: `TOOLBOX_Instance__Dir` and `TOOLBOX_Admin__TokenPath`. Addresses that are not loopback are refused and the token is never printed.
- **Exit codes** (the GUI launcher relies on these): `0` normal, `1` unexpected error, `2` Tool_Box not running or unreachable (also: the admin token can't be read, `host.json` fails the loopback check, the connection was lost; a lost connection gives 2 only when input is piped or redirected, a terminal session that ends normally exits 0), `3` AI Friends is off, `4` invalid arguments.
- **Colour** is used only when stdout is a terminal and `NO_COLOR` is not set.
- **From the GUI.** The desktop app has an AI Friends page (open the AI Friends row on Home): the Ollama status with a Recheck button, your characters, your model profiles (a model that Ollama has not pulled is marked), and **Start chat**. It loads when you open it and on Refresh; it never polls. On **macOS**, Start chat opens a Terminal window running `toolbox-chat` for the character and model you picked. On **Linux and Windows**, or if Terminal can't be opened, it shows the exact command with a **Copy** button (the Windows form is for PowerShell). The GUI looks for `toolbox-chat` in this order: the `TOOLBOX_Chat__Path` environment variable (visible only if the GUI was started from a terminal; a path that is set but missing is reported, not skipped), next to the GUI, then a Tool_Box checkout above the GUI (`dotnet run --project <repo>/src/ToolBox.Chat --`). If none is found it shows the documented command and says so; run it from the repository root. If `allowRemoteOllama` is on, the page says which host your conversations go to and that it is plain HTTP. You can also **edit characters** there: **New character** (the id is made from the name and is never an existing one; a taken name gets `-2`, `-3`), **Edit** (name, description, personality, scenario, greeting, example dialogue, system template, post-history, default model, tags; provenance is shown and cannot be changed), and **Import card…** (a Character Card V3 `.json` file up to 1 MiB; the page lists the card fields that were dropped). An imported character starts **not trusted**; trusting it is a separate button with its own confirmation, and saving never changes trust. Model profiles are edited as JSON (**New profile**, **Edit profile (JSON)**); deleting one asks first, because a character that still uses it will fail to chat.

## Run in the background

`--mode background` runs the host as a long-lived local service for the GUI and CLI: HTTP MCP on `127.0.0.1:8080`, the admin API on `127.0.0.1:8095`, and the reconciler. It is a run profile on top of HTTP (ADR-024), so it cannot be combined with `--transport stdio`.

Start it manually (start-with-OS is not built yet). Linux and macOS:

```bash
nohup dotnet run --project src/ToolBox.Host -- --mode background > toolbox.log 2>&1 &
```

Windows (PowerShell):

```powershell
Start-Process -WindowStyle Hidden dotnet -ArgumentList 'run','--project','src/ToolBox.Host','--','--mode','background'
```

- **One instance per user.** A second launch prints `Tool_Box is already running (pid N) - MCP ..., admin ...` and exits with code **4**. The lock is `instance.lock` in the per-user `ToolBox` app-data folder (override with `Instance:Dir`); the OS frees it even if the host is killed.
- **Finding it.** `host.json` in the same folder holds the pid and the real MCP and admin URLs (never the token). Treat it as a hint and check `GET <mcp>/health`.
- **Stopping it.** Ctrl+C or SIGTERM stop it cleanly. A hidden process (Windows) can be stopped with the admin token from the `admin-token` file in the same folder: `curl -X POST -H "Authorization: Bearer $(cat ~/.local/share/ToolBox/admin-token)" http://127.0.0.1:8095/api/v1/shutdown` (Linux path shown; macOS uses `~/Library/Application Support/ToolBox`, Windows `%LOCALAPPDATA%\ToolBox`). Either way every toolset is stopped through its persist hook before the process exits.
- **Exit codes.** 2 bad transport or mode combination, 3 a required port is in use (for example `--Ports:Mcp:Port=8081` to move MCP off 8080), 4 already running.
- **Caveats.** HTTP is pull-only: agents see roster changes on their next `tools/list` (ADR-022). A stdio host and the background host each try to run the Voxel viewer on port 8090. If a second native host starts while another already holds 8090, it keeps running with all its MCP tools but has no viewer: its warning log says so, and `/health` reports `degraded` with `components.viewer` = `unavailable: port 8090 in use`. The viewer is not retried automatically. Once the port is free, toggle the Voxel toolset off and on (admin API, or the desired-state file) and the bind is attempted again; restarting the host does the same. Docker is different: the container has its own network namespace, so a native host holding `127.0.0.1:8090` does not make the container's viewer degrade (`/health` on the published MCP port 8081 stays `ok`). Any clash happens at Docker's port publishing, not inside the container. On macOS the native `127.0.0.1:8090` bind and Docker's published `0.0.0.0:8090` can both listen, so which one a browser reaches on `localhost:8090` is not guaranteed; stop one of them if you need the viewer to be unambiguous.

## Containerized

```bash
docker compose up --build        # healthy at http://localhost:8081/health
# Inspector → Streamable HTTP → http://localhost:8081/mcp
```

**Where container state lives:** `/data` (desired-state file, Paint's `canvas.json`, Friends files) on the named volume `toolbox-data`, so it survives `docker compose down` and restarts. `docker compose down -v` removes the volume and resets all of it. The admin token stays in `/tmp/toolbox` and is regenerated per container.

Multi-stage, non-root, layer-cache-ordered Dockerfile; CI builds the image and polls `/health` on every push, so "the container boots" is a continuously-verified claim, not documentation that quietly drifted from reality. Consuming this from another project (LLM_Monitor's LangGraph agent, via `langchain-mcp-adapters`): [`docs/LLM_MONITOR_INTEGRATION.md`](docs/LLM_MONITOR_INTEGRATION.md).

**DNS-rebinding defence on the MCP port (ADR-021).** In HTTP mode every request to `/mcp` and `/health` is checked, so a web page in your browser cannot talk to the local server:

- `Host` must be `localhost`, `127.0.0.1` or `[::1]` (any port, so the published `localhost:8081` works) or a name you list in `Security:Mcp:AllowedHosts`; anything else gets **421**. In compose that is `TOOLBOX_Security__Mcp__AllowedHosts__0: "toolbox"`, the service name other containers use.
- `Origin`, when present, must be a loopback origin (any port) or listed in `Security:Mcp:AllowedOrigins`; anything else gets **403**. Requests with no `Origin` (agents, curl) pass.
- Binding a non-loopback address with no extra names logs a startup warning, because only loopback names will work.
- **Migrating an external compose** (LLM_Monitor): the bare `AllowedHosts` key still works as a fallback and logs an INFO line suggesting the new key. While it is set, ASP.NET's own host filtering answers a forged `Host` with 400 before our guard can answer 421. Switch to `Security:Mcp:AllowedHosts` to get 421.

The Voxel viewer works through the container too — this compose file publishes `8090:8090` alongside the MCP port and sets both bind addresses to `0.0.0.0` explicitly (a loopback socket inside a container can't be reached through published ports), so `viewer/index.html` (`ws://localhost:8090/voxel/`) connects the same way whether the Host is running via `dotnet run` or inside Docker.

**Paint live viewer in Docker.** `docker compose up` also publishes the Paint viewer as `"127.0.0.1:8096:8096"` (loopback only on your machine) and sets `TOOLBOX_Ports__PaintViewer__Address=0.0.0.0` inside the container. Open `http://127.0.0.1:8096/` while Paint is on. The **same port must be used on both sides**: the viewer's Host/Origin check requires the port it is bound to, so a request that arrives as `localhost:9000` is refused. If you publish a different host port, also set the Paint setting `viewerPort` to that number (and change both sides of the mapping to match). On a wildcard bind (`0.0.0.0`) only `localhost` and loopback IPs are accepted as Host; `0.0.0.0` itself is refused. The page has play/pause, step, a scrub slider, a speed control (1-200 strokes per second, default 10) and a Live button; replay runs in the browser from the stroke list, and strokes undone earlier are not part of it.

### AI Friends in Docker

The container can reach an Ollama running on the machine that runs Docker, but you cannot chat with a containerised host in this release. What works and what doesn't:

- **Reaching Ollama.** `docker-compose.yml` has `extra_hosts: ["host.docker.internal:host-gateway"]`, so the name `host.docker.internal` resolves inside the container on Linux Docker Engine too (Docker Desktop on macOS and Windows already defines it). Inside the container, the default `ollamaUrl` (`http://localhost:11434`) is the container itself, so set it to `http://host.docker.internal:11434` (that name is always allowed by the AI Friends settings).
- **Ollama must listen where the container can reach it.** Ollama binds `127.0.0.1` by default, and `host-gateway` points at the Docker bridge address. On Linux, set `OLLAMA_HOST` so Ollama also listens on the bridge address (often `172.17.0.1`, see `ip addr show docker0`). Bind to that address, not `0.0.0.0`: `0.0.0.0` exposes Ollama to your whole network.
- **Chatting needs a native host.** The admin API (which the app and `toolbox-chat` use) listens on loopback inside the container and is deliberately not published, to keep the admin plane separate from the published MCP port. `toolbox-chat` is also not in the image. So in Docker AI Friends can reach Ollama and report `friends.llm` on `/health`, but to chat, run the host natively (`dotnet run --project src/ToolBox.Host -- --mode background`).
- **Storage.** Conversations are kept in the `toolbox-data` volume with the rest of the container's state, so they survive restarts.

## The engineering process behind this repo

Every plan in this project follows the same staged shape, and the full back-and-forth is preserved, not summarized after the fact:

1. **Design goals**, written down before any code.
2. **Discussion** — architecture options, tradeoffs, open questions, argued out and recorded.
3. **A step-by-step implementation plan**, reviewed before execution begins.
4. **Permissioned execution**, one step at a time, each with a checkpoint verified for real (a real browser, a real socket, a real second process) rather than assumed from reading the diff.
5. **Verification and retrospective**, including the actual bugs found and how.

Read the source material, not a summary of it:

- [`Documentation/ImplementationPlans/`](Documentation/ImplementationPlans/) — every plan's full design-through-execution log, this feature's included.
- [`Documentation/Learning/`](Documentation/Learning/) — a teaching lecture per feature, each grounded entirely in this codebase's own files, code snippets included.
- [`Documentation/Brainstorms/`](Documentation/Brainstorms/) — the open-ended exploration that fed the roadmap before anything was scoped into a plan.
- [`docs/DECISIONS.md`](docs/DECISIONS.md) — the append-only architecture decision log (Michael Nygard's ADR format): context, decision, consequences, superseded-not-edited.

## How this project is built

Work is driven by GitHub issues: an issue moves through stages (design → discussion → plan → implement → verify) set by the owner's comments, and an AI agent works only as far as the current stage allows, leaving session notes as it goes. The full rules are in [`docs/AI_WORKFLOW.md`](docs/AI_WORKFLOW.md).

## v1 archive

Version 1 — a simple MCP server with the Basics and Voxel toolsets — is preserved as the Git tag [`v1.0.2`](https://github.com/Timothy-Lee-Grant/Tool_Box/releases/tag/v1.0.2) and its GitHub Release, rather than as a copy of the code in a folder (reasoning: ADR-014 in [`docs/DECISIONS.md`](docs/DECISIONS.md)). To browse or run it:

```bash
git checkout v1.0.2
```

Its lectures, plans and decisions are in [`Documentation/`](Documentation/) and [`docs/DECISIONS.md`](docs/DECISIONS.md), which stay in place on every branch.

## Status

- **Plan 001** — MVP foundation: Host/Core/Basics, DI conventions, stdio transport, honest CI. *Done.*
- **Plan 002** — Streamable HTTP transport, Docker, LLM_Monitor integration walkthrough. *Done.*
- **Plan 003** — Voxel toolset: stateful world model, shape-rasterization primitives, a live WebSocket viewer, a Claude Code skill file. *Done — this is the feature shown above.*
- **Plan 004** — A SPICE-backed electrical circuit design toolset (describe a circuit, get it simulated and exported). *Reopened, pre-implementation.* A concepts/feasibility pass ([Lecture 008](Documentation/Learning/008-The-Solver-And-The-Draftsman.md), verified against a from-scratch MNA solver in `Documentation/Learning/008-Spikes/`) is done and fed back into the plan; Stage 3's step-by-step build plan is not drafted yet — it waits on an actual `ngspice` round-trip spike (blocked so far by no package-install access in the environment this work was done in).
- **Plan 005 (Release 1.0)** — *Done.* `v1.0.0`, `v1.0.1`, `v1.0.2` tagged and published to GHCR (multi-arch, `linux/amd64`+`linux/arm64`); real cross-project consumption verified end to end — LLM_Monitor's LangGraph agent calling Voxel tools live through a real model, rendered in the browser viewer through the container (ADR-012). LICENSE decision remains open.
- **Post-release** — [Lecture 009](Documentation/Learning/009-The-Whole-Machine.md): a capstone teaching document plus an adversarial audit of the shipped 1.0, including a genuine data-race finding in `VoxelWorld`'s singleton state.
- **Next** — resolve the LICENSE decision; run the `ngspice` spike and resume plan 004.

Current toolset/tool count: **2 toolsets, 15 tools**, all documented in [`docs/TOOL_CATALOG.md`](docs/TOOL_CATALOG.md).
