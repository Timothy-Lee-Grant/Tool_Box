Dec 12, 2026

1. Give me a brief, high-level overview of AI Friends: what we're building, where the project is, which technologies we use and how they work together. Not a long document; I'll investigate the details myself.

---

# Answer — Dec 12

## What AI Friends is

Characters you can chat with (Juniper, Ferris, or ones you write or import), running on a **local model through Ollama**, so there are no limits and nothing leaves your Mac. It lives inside Tool_Box as a toolset (`friends`, off by default) but, unlike every other toolset, it has **no MCP tools**: Tool_Box itself is the agent here, and you talk to it through the token-protected admin API.

Full design: `Documentation/Brainstorms/006-AI-Friends.md`. Epic: #184 (milestone M10, stage F1 = text chat).

## Where it stands (F1)

| Task | What | Status |
|---|---|---|
| F-A #185 | Spike: streaming + SSE proven, model measured on your Mac, ADR-035 | done |
| F-B #186 | `ToolBox.Friends` project, settings, Ollama health probe | done |
| F-C #187 | Characters (Character Card V3), model profiles, conversation files, seeding | done |
| F-D #188 | Chat engine: prompt builder, streaming, cancel, retry (ADR-036) | done |
| F-E #189 | Admin routes `/api/v1/friends/*`, chat as a live event stream (ADR-037) | done |
| F-F #190 | `toolbox-chat` terminal client | planning (stage 3) |
| F-G #191 | GUI page with a Start chat button | not started |
| F-H #192 | End-to-end test, Docker fix, docs | not started |

Everything on the server side works; there's no client yet, which is why you can't chat with Juniper today. F-F fixes that. After F1: F2 memory + chat page in the GUI, F3 semantic memory, F4 friends using Tool_Box tools, F5 voice, F6 3D avatar.

## How the pieces connect

```
 you
  │
  ▼
 toolbox-chat (F-F) / GUI page (F-G)
  │  HTTP to 127.0.0.1:8095, Bearer token from the admin-token file
  ▼
 ToolBox.Host ── admin API guards (loopback, token, Host/Origin)
  │
  ▼
 ToolBox.Friends (the toolset)
  ├─ Admin/ ............ the /api/v1/friends routes; "toolset must be on" checked first
  ├─ ChatEngine ........ one reply at a time per conversation; streams events; cancel/retry
  │    ├─ PromptBuilder  character + you + history → messages, within the token budget
  │    └─ stores ....... files under ~/Library/Application Support/ToolBox/friends/
  └─ OllamaChatOptions . the ONLY file that knows OllamaSharp (the adapter)
        │  HTTP to 127.0.0.1:11434
        ▼
 Ollama ──► llama3.2:3b (default), qwen3.5:4b, gemma3:4b
```

## Technologies, and what each one does here

| Technology | Its job |
|---|---|
| .NET 10 / C# | everything Tool_Box is written in |
| ASP.NET minimal APIs | the admin routes (small lambdas mapped onto URLs) |
| Server-sent events (SSE) | the reply streams to the client word by word over one HTTP response |
| Microsoft.Extensions.AI (`IChatClient`) | Microsoft's neutral "chat with a model" interface; the engine only sees this |
| OllamaSharp | implements `IChatClient` for Ollama; hidden inside one adapter file |
| Ollama | runs the model on your Mac's GPU (Metal) |
| Character Card V3 (JSON) | the community format for characters, so cards can be imported/exported |
| JSON + JSONL files | characters/profiles are JSON; each conversation is a JSONL file (one line per message, append-only) |
| xUnit + a fake Ollama | tests run with a scripted fake model, so CI never needs a real one |
| Avalonia | the desktop GUI (F-G adds the AI Friends page) |

## The main shapes

```
Character                     ModelProfile                 Conversation (one .jsonl file)
├─ Id, Name                   ├─ Id: "llama-3b"            ├─ header: CharacterId, ModelId, Title
├─ Description, Personality   ├─ Model: "llama3.2:3b"      └─ Message, Message, ...
├─ Scenario, Greeting         ├─ NumCtx: 8192                  ├─ Role: user | assistant
├─ ExampleDialogue            ├─ KeepAlive: "10m"              ├─ Text
├─ PostHistory  ◄─ "stay in   └─ Think: null (not sent)        ├─ ModelId  (which model wrote it)
│   character" note, last                                      ├─ Interrupted (you stopped it)
├─ Provenance: authored|imported                               └─ Usage (real token counts)
└─ TrustedBy  (only you set it)

ChatEvent stream (what a client receives):
  state:thinking → state:speaking → token, token, ... → done → state:idle
                                                      (or error, with partial:true if words were shown)
```

Memory belongs to the **character**, not the model: switch Juniper from llama to qwen and she keeps the same history.

## One message, start to finish

1. `toolbox-chat` POSTs your text to `/api/v1/friends/conversations/{id}/messages`.
2. The guards check it's local and has the token; the Friends gate checks the toolset is on.
3. `ChatEngine` takes the conversation's lock (a second send gets 409 busy).
4. `PromptBuilder` assembles: system template (with the three friend rules) → example dialogue → as much history as fits → your message → the character's post-history note. It reserves room for the reply so Ollama never has to trim silently.
5. Your message is saved (only once it's known to fit).
6. The adapter streams from Ollama; each piece becomes a `token` event sent to you immediately.
7. The reply is saved with its real token counts; `done` is sent. If Ollama counted more prompt tokens than estimated, the estimate for that model is raised next time.
8. Ctrl-C / closing the connection cancels: the adapter drops the Ollama connection, the partial reply is saved as interrupted, and the lock is released.

## Design rules worth knowing

- **Local only.** A non-local Ollama URL needs `allowRemoteOllama: true`.
- **Prompt order matters.** Small models obey the end of the prompt most, so the "stay in character" note goes last (your emoji observation is why).
- **Deletion is real**, including backup copies; reads never write files.
- **Imported cards are untrusted.** They can't grant themselves trust or settings; only you can.
- **Friend rules in every character:** honest about being an AI when sincerely asked, never messages first or guilt-trips you, encourages your real-world relationships.

## Where to look in the code

- `src/ToolSets/ToolBox.Friends/ChatEngine.cs` (the heart), `PromptBuilder.cs`, `OllamaChatOptions.cs`
- `src/ToolSets/ToolBox.Friends/Admin/FriendsConversationEndpoints.cs` (streaming routes)
- `src/ToolSets/ToolBox.Friends/ConversationStore.cs` (the JSONL files), `CharacterCardMapper.cs`
- `docs/DECISIONS.md` ADR-035, 036, 037 (the why)
- `tests/ToolBox.Host.Tests/FriendsAdmin/` (end-to-end route tests with the fake Ollama)

## Poke at it now (optional, before F-F exists)

With the host running from the GUI and AI Friends switched on:

```
TOKEN=$(cat "$HOME/Library/Application Support/ToolBox/admin-token")
curl -s -H "Authorization: Bearer $TOKEN" http://127.0.0.1:8095/api/v1/friends/characters
curl -s -H "Authorization: Bearer $TOKEN" http://127.0.0.1:8095/api/v1/friends/models
```

The first lists Juniper and Ferris, the second the three model profiles with whether each is pulled in Ollama.

---

2. Give me a brief overview of the Paint toolset: what we're doing, where it stands, which technologies are used and how they work together, and how the painting actually happens.

---

# Answer — Dec 12 (Paint)

## What Paint is

A toolset (`paint`, off by default) that lets an **AI agent paint**. The agent (Claude Code, for example) calls MCP tools like `stroke` and `fill_ellipse`. Tool_Box records each mark on a canvas and saves the painting to disk. The goal for v1: the agent can also **look at** its painting (`view_canvas` returns a picture) and correct it, while you watch live in a browser.

Design: `Documentation/Brainstorms/005-Paint-Toolset.md`. Epic: #162 (milestone M9). It's parked while AI Friends is built.

## Where it stands

| Task | What | Status |
|---|---|---|
| P-A #163 | Spike: choose the drawing library → **SkiaSharp** (ADR-031) | done |
| P-B #164 | Spike: return an image from an MCP tool → works; size limits measured | done |
| P-C #165 | `ToolBox.Paint` project, validated settings, live limits (ADR-032, 033) | done |
| P-D #166 | Canvas model, 7 tools, saving to disk (ADR-034) | done |
| P-E #167 | **Rendering** + `view_canvas` (the agent sees its painting) | next, not started |
| P-F #168 | Browser viewer, live updates, replay | not started |
| P-G #169 | End-to-end test, README, release prep (incl. arm64 check) | not started |

**The important point for "how does the painting happen":** today **no pixels exist anywhere**. A painting is a list of instructions (strokes). SkiaSharp is installed and proven to load, but nothing draws with it yet. Turning strokes into an image is exactly P-E. (The landscape picture I showed you on Dec 8 came from a quick Python stand-in, not Tool_Box.)

## How the pieces connect

```
 Claude Code (or any MCP client)
  │  MCP tool call: stroke {points, color, width, opacity}
  ▼
 ToolBox.Host ── gate: is "paint" on?  (off → "toolset 'paint' is off")
  │
  ▼
 ToolBox.Paint
  ├─ PaintTools ........ the 7 MCP tools; turn bad input into "refused: ..." text, never exceptions
  ├─ PaintLimits ....... reads your settings on every call (live, no restart)
  ├─ PaintCanvas ....... the stroke list + one lock + a Revision counter
  ├─ PaintPersistence .. saves ~2 s after the last change → canvas.json (atomic: .tmp then move)
  └─ PaintLifecycle .... on: load the file (first time only) · off/shutdown: save now
        │
        ▼
 <your ToolBox data folder>/paint/canvas.json      (follows TOOLBOX_Desired__Path when overridden)

 P-E adds:  PaintCanvas.Snapshot() → SkiaSharp draws it → PNG → returned to the agent as an image
 P-F adds:  the stroke list → browser page (live) → you watch it being painted
```

## Technologies, and what each one does here

| Technology | Its job | In use now? |
|---|---|---|
| .NET 10 / C# | everything | yes |
| MCP C# SDK (`ModelContextProtocol`) | turns `[McpServerTool]` methods into tools an agent can call | yes |
| JSON (System.Text.Json) | `canvas.json`, the saved painting | yes |
| `TimeProvider` | the 2-second save timer, swappable for a fake clock in tests | yes |
| `IToolsetSettingsSource` / `IToolsetStorage` (Core) | live settings / the data folder, provided by the Host | yes |
| **SkiaSharp** | 2D drawing engine (the same one Chrome and Avalonia use): anti-aliased strokes, gradients, blend modes, PNG encoding | installed, **drawing starts in P-E** |
| `SkiaSharp.NativeAssets.Linux.NoDependencies` | the native Skia library for the Docker image, without font libraries | yes (image builds and loads it) |
| MCP image content (`ImageContentBlock`) | sends the PNG back to the agent, text summary first | proven in the P-B spike; real use in P-E |
| Browser + WebSocket | the live viewer, the same pattern as Voxel's | P-F |

## The main shapes

```
Stroke  (one tool call = one stroke)          Canvas  (canvas.json)
├─ Kind: path | rect | ellipse | gradient     ├─ version: 1
├─ Points: [(x, y), ...]   logical units      ├─ canvas: { width: 1000, height, background }
├─ Color, Opacity, Width, Brush ("round")     └─ strokes: [ Stroke, Stroke, ... ]   in drawing order
└─ Color2, Shape (gradients only)

Coordinates: x always 0..1000; height follows the aspect ratio of the canvasWidth/canvasHeight
settings (1024×1024 by default → 1000×1000 logical). Pixels are decided only at render time.

Settings (each with a default, a minimum and a hard ceiling):
  canvasWidth 1024 · canvasHeight 1024 · maxStrokes 10000 · maxPointsPerStroke 2000 · maxImagePixels ~1M
```

**Why store strokes, not pixels:** undo is "remove the last stroke"; layering comes for free (strokes are drawn in order, with opacity); the painting can be rendered at any size; and P-F can replay it stroke by stroke as a timelapse.

## One stroke, start to finish

1. The agent calls `stroke` with points, colour, width and opacity.
2. The gate checks that Paint is on.
3. `PaintLimits` reads the current settings; `PaintCanvas` validates everything at once (colour format, point count, coordinates, stroke limit) and either adds the stroke or returns `refused: ...` listing up to 5 problems.
4. The Revision counter goes up, and `Changed` fires.
5. `PaintPersistence` (re)starts its 2-second timer; when it fires, it copies a snapshot under the lock and writes `canvas.json` atomically.
6. The agent gets short text back: `stroke 4 added (path, 8 points). 5/10000 strokes.`

## Where to look in the code

- `src/ToolSets/ToolBox.Paint/PaintTools.cs` (the 7 tools), `PaintCanvas.cs` (the heart), `PaintModel.cs` (the shapes)
- `PaintPersistence.cs` (saving and loading), `PaintSettings.cs` (limits and validation)
- `docs/DECISIONS.md` ADR-031 to 034 (why SkiaSharp, validation, live settings, storage)
- `docs/images/paint-render-spike-skia.png` (what SkiaSharp produced in the spike)
- `tests/ToolBox.Paint.Tests/` (canvas, limits, persistence tests)

## When you come back to Paint

Start at P-E (#167). Its open choices are written down: a 512 px default image and a 1024 px maximum, a ~1 MB cap so Claude Code never disconnects (a stdio message over 16 MB drops the whole server), quantized colour buckets for the text summary, allowing strokes slightly off the canvas, and one-point "dabs".
