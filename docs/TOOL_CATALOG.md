# Tool Catalog

Every tool the platform exposes, by toolset. Conventions: snake_case tool names; every tool and parameter carries a `[Description]` (enforced by `DescriptionConventionTests`); all string output is bounded by `OutputLimiter`; each tool is classified **read** (observes) or **write** (mutates) — the classification that will later drive read-only deployment mode.

> **Admin endpoints are not tools.** The loopback admin API (`/api/v1/*`, ADR-019/ADR-020) that reads and changes toolset state is deliberately never registered as MCP tools, so agents cannot change their own settings (epic #23, decision 7). `AdminNotMcpTests` pins this.

## Toolset: Basics

Trivial connectivity and identity tools. They exist to prove the plumbing (plan 001); real capabilities arrive with later toolsets.

| Tool | Class | Parameters | Returns |
|---|---|---|---|
| `ping` | read | `message` (string, optional) — echoed back | `"pong"` or `"pong: <message>"` |
| `server_info` | read | none | `{ version, toolsets: [names], uptime }` |
| `current_time` | read | none | `{ utc, local, timeZone }` — ISO-8601 strings + zone id |

### Notes

- `server_info.toolsets` reports the toolsets loaded *in this process* — with config-driven loading it is deployment-dependent: only toolsets enabled via configuration appear (see "Enabling toolsets" below).
- `current_time` exists because models should not guess the date; its description says so explicitly.

## Toolset: Voxel

A live-buildable voxel world (plan 003). Tools describe *form*, not coordinates — `place_sphere`/`place_cylinder`/`place_cone`/`place_tube` rasterize a shape into cells server-side rather than exposing `place_block(x,y,z)` as the only primitive. First **write**-classified toolset in this catalog (see ADR-011) and first with its own companion infrastructure, a viewer broadcast service (ADR-010).

| Tool | Class | Parameters | Returns |
|---|---|---|---|
| `world_info` | read | none | Text: coordinate system, ground rule, reference sizes in blocks |
| `list_materials` | read | none | Text: the fixed 12-material palette, comma-joined |
| `place_block` | write | `x,y,z` (int), `material` (string) | Text: `"placed <material>"` |
| `place_box` | write | `x1,y1,z1,x2,y2,z2` (int), `material` (string), `hollow` (bool, default false) | Text: `"placed N <material>"` |
| `place_cylinder` | write | `x,z` (int), `r` (1-30), `h` (int, 1-120), `material` (string), `y` (int, default 0), `hollow` (bool, default **true**) | Text |
| `place_cone` | write | `x,z` (int), `y` (int), `r` (1-30), `h` (int, 1-80), `material` (string), `r2` (0-30, default 0) | Text |
| `place_sphere` | write | `x,y,z` (int), `r` (1-30), `material` (string), `ry,rz` (0-30, default 0), `hollow` (bool, default false) | Text |
| `place_tube` | write | `path` (2-24 `{x,y,z}` points), `r_start` (0.5-24), `r_end` (0.3-24), `material` (string) | Text |
| `mirror` | write | `axis` (`X`\|`Z`), `plane` (int, default 0) | Text: `"mirrored N blocks across ..."` |
| `remove_box` | write | `x1,y1,z1,x2,y2,z2` (int) | Text: `"removed N blocks"` |
| `clear` | write | none | `"world cleared"` |
| `describe_world` | read | none | Text: block count + bounding box |

### Notes

- **State is a single global singleton** (`VoxelWorld`), shared by every connected client — a documented v1 limitation, not an oversight (ADR-009). No session scoping yet.
- **Materials are validated against a fixed palette of 12** (deliberately fewer than the reference implementation this is modeled on's 100) — an unrecognized name returns a text hint, never an exception.
- **The agent cannot see the build.** A companion `BackgroundService` broadcasts world changes over a WebSocket (one fixed port, 8090 by default, loopback-only unless `Ports:Viewer:Address` is `0.0.0.0` — ADR-012, ADR-016; if the port is taken the viewer is reported as unavailable in `/health` `components` and the tools keep working) to a browser viewer (`viewer/index.html`) — but that channel is one-directional, server → browser, for human eyes only. The only feedback a tool call itself returns is the text above; there is no image or vision loop back to the model. Reachable at `ws://localhost:8090/voxel/` (or `127.0.0.1`) when run directly on a host, or at `ws://<published-host>:8090/voxel/` once a container sets the viewer address to `0.0.0.0` and publishes that port (a separate, deliberate exposure decision from the MCP endpoint's — ADR-012, ADR-016). Ports and the `/health` shape: `docs/ARCHITECTURE.md` §4.
- The viewer works identically regardless of which MCP transport the Host is running (stdio or HTTP) — it is not part of the MCP wire at all, just infrastructure the toolset brings with it (ADR-010).

## Toolset: Paint

A canvas an agent paints on with strokes (epic #162). The stroke list is the source of truth; pixels are rendered from it by `view_canvas`. Off by default (opt in with `TOOLBOX_TOOLSETS=basics,paint` or the GUI switch). Coordinates are logical units: x 0 to 1000, y 0 to the canvas height (1000 x canvasHeight/canvasWidth, see `canvas_info`). Points may lie up to half the canvas size outside it (x -500 to 1500, y -h/2 to 1.5h); anything further is refused, and rendering clips at the canvas edge. A `stroke` with one point is stored as a dab of the brush width. Every write call adds exactly one stroke against `maxStrokes`. Bad input returns a one-line `refused: ...` text (up to 5 coordinate errors at once), never an exception. A lowered limit refuses new strokes and never trims; `undo` and `new_canvas` still work. Colours are hex only (`#RRGGBB` or `#RRGGBBAA`). The painting is saved to disk (see the README).

| Tool | Class | Parameters | Returns |
|---|---|---|---|
| `canvas_info` | read | none | Text: size, background, revision, stroke count, limits, and the image size `view_canvas` will give (default 512 px, up to the live cap) |
| `new_canvas` | write | `background` (hex, default `#FFFFFF`) | Text; clears every stroke |
| `stroke` | write | `points` (2+ `{x,y}`), `color`, `width` (0.5-200, default 4), `opacity` (0-1) | Text: `"stroke N added (path, P points). N+1/MAX strokes."` |
| `fill_rect` | write | `x1,y1,x2,y2` (opposite corners), `color`, `opacity` | Text |
| `fill_ellipse` | write | `x1,y1,x2,y2` (bounding-box corners), `color`, `opacity` | Text |
| `gradient` | write | `x1,y1,x2,y2` (axis), `color`, `color2`, `shape` (`linear`\|`radial`), `opacity`, optional `rectX1,rectY1,rectX2,rectY2` (all or none; default whole canvas) | Text. Linear: `color` at point 1 to `color2` at point 2, clamped beyond both. Radial: point 1 is the centre, the distance to point 2 is the radius (its direction does not matter), `color2` at the radius and beyond. Opacity multiplies both colours |
| `view_canvas` | read | `max_size` (longest side in px, default 512, clamped to 16 up to 1024 or less if `maxImagePixels` is lower) | A text block (size, revision, strokes, background, dominant colours as `about #RRGGBB (NN%)`, notes such as `asked 4000, rendered 1024`) then a PNG image block, at most 1 MB. Text only, with the reason, if the render takes over 10 s, is cancelled or stays over 1 MB after 3 downscales. One result is cached per revision and size |
| `undo` | write | `count` (default 1, clamped) | Text: `"removed N, M left."` |

Settings (admin `PUT /api/v1/toolsets/paint/settings`, whole-object replace, a missing key means the default; unknown keys, non-integers and out-of-range values are rejected with 400 `invalid-settings`; read per call, so a change applies to the next call and never trims an existing painting):

| Key | Default | Minimum | Ceiling (compiled in) |
|---|---|---|---|
| `canvasWidth` | 1024 | 64 | 4096 |
| `canvasHeight` | 1024 | 64 | 4096 |
| `maxStrokes` | 10000 | 1 | 100000 |
| `maxPointsPerStroke` | 2000 | 2 | 20000 |
| `maxImagePixels` | 1048576 | 4096 | 16777216 |

## Toolset: AI Friends

Chat with local AI characters running on your own Ollama (epic #184). **AI Friends: no MCP tools, by design.** The chat is in the admin plane (ADR-035), so nothing is added to `tools/list`. Off by default. Chat, characters, models and conversations are admin routes under `/api/v1/friends`, used by the GUI and `toolbox-chat` (see the README and `docs/ARCHITECTURE.md`). It reports whether Ollama is reachable as `friends.llm` in `/health` and `/status` `components`: `ok`, `unavailable: cannot connect`, `unavailable: timed out after 2 s` or `unavailable: HTTP <code>`. With AI Friends on and Ollama not running, the host reports degraded; that's expected.

Settings (admin `PUT /api/v1/toolsets/friends/settings`, whole-object replace, a missing key means the default; unknown keys and bad values are rejected with 400 `invalid-settings`; read per call):

| Key | Default | Rule |
|---|---|---|
| `ollamaUrl` | `http://localhost:11434` | Absolute http(s) URL, no user-info. A non-loopback host is rejected unless `allowRemoteOllama` is true; `localhost`, `127.0.0.0/8`, `::1` and `host.docker.internal` are always allowed. |
| `allowRemoteOllama` | `false` | true or false |
| `defaultModelId` | `llama-3b` | 1 to 64 characters: lowercase letters, digits, `-` |
| `requestTimeoutSeconds` | 120 | whole number 5 to 600 (compiled-in ceiling) |

## Enabling toolsets

The Host registers every toolset but starts only the *enabled* ones; a disabled toolset's tools are hidden from `tools/list`, a call to one returns `toolset 'x' is off`, and its background services (e.g. the Voxel viewer on 8090) never run (ADR-018).

| Id | Toolset | Enabled by default |
|---|---|---|
| `basics` | Basics | yes |
| `voxel` | Voxel | yes |
| `embedded` | Embedded | **no** — opt in explicitly |

**Config keys**
- appsettings: `"Toolsets": { "Enabled": ["basics", "voxel"] }`
- env var: `TOOLBOX_TOOLSETS=basics,voxel` (comma-separated, like `TOOLBOX_TRANSPORT`)

**Precedence** (last wins): code default (`basics`, `voxel`) < appsettings `Toolsets:Enabled` < `TOOLBOX_TOOLSETS` < in-memory overrides (tests).

**Rules**
- Ids are case-insensitive; whitespace around commas is ignored.
- Nothing configured → `basics`, `voxel` (identical to before the catalog existed).
- An **empty** `TOOLBOX_TOOLSETS=` enables **nothing** — it is not "use the default".
- An unknown id fails startup with a message listing the valid ids.
- At startup the Host logs the enabled toolsets on stderr (ADR-004), e.g. `Enabled toolsets: basics, voxel`.
- The roster is applied at startup and again whenever the desired-state file changes (debounced) or a reconcile is requested. **Tool availability is dynamic**: the tools an agent sees depend on which toolsets are enabled right now, not on what was registered at startup. Over **stdio** the host sends `notifications/tools/list_changed` after any reconcile that changes the set of visible tools (and advertises `tools.listChanged`), so a connected client can re-run `tools/list`. Over **HTTP** the server is stateless (ADR-007), so nothing is pushed and `tools.listChanged` is not advertised: clients are **pull-only** and see the change on their next `tools/list`. HTTP push is tracked in #77. A client holding a stale list that calls a tool of an off toolset gets `toolset 'x' is off`. `/health` `toolsetDetails` shows desired/effective/actual per toolset.
- No tools were added. The only new agent-visible behaviour: a call to an off toolset's tool returns the error `toolset 'x' is off` instead of running.

## Transport independence

This catalog is identical over stdio and streamable HTTP — deliberately. Tools are defined once (plan 002 added a transport with zero toolset diffs); the wire is a deployment decision, never a capability decision. If a tool ever behaves differently per transport, that's a bug against this document. (The Voxel viewer broadcast is not a tool and sits outside this invariant entirely — see above.)
