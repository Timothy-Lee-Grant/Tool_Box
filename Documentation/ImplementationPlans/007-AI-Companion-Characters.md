2026_12_08_12_17-(AI-Companion-Characters)

# Implementation Plan 007 — AI Companion: characters you can talk to, on local models

**Status: Stage 2 opening position + Stage 3 draft plan, waiting for Timothy.** Nothing here is approved. The open questions in §2.10 decide the shape of the first epic; the step list in Stage 3 changes once they are answered. When this becomes real work, Stage 3's steps turn into an epic plus task issues (the GitHub workflow) or stay here for the local plan-driven workflow, whichever Timothy picks for it.

Working name: **Companion** (toolset id `companion`, project `ToolBox.Companion`). "AI Friend" is the user-facing label if you prefer it; the id should be one plain word.

---

# Stage 1 (Design Documentation)

*Timothy's goal, as stated 2026-12-08 (paraphrased):*

1. Something like Grok's companions: **characters you can hold a conversation with**, but running on **local models** (Ollama), so there are no time or message limits.
2. Three separate things that mix and match:
   - a **personality / character** (many of them),
   - a **model** (the same character can run on a different model),
   - the **memories** of the conversations.
3. A way to **create characters** and to **configure the local model**. Local models tend to refuse being "humanised"; a prompt should fix that.
4. A first stage that is small: **toggle the tool on, pick a character, click a button, and a terminal opens with a text chat** with that character.
5. Unsure whether the existing **RAG** plans help here, even though chat histories and prompts need storing.
6. Later stages: **voice** (speech → text → model → text → speech) and a **3D avatar** that reacts while it talks. Build in stages; keep the end goal in mind so the early stages don't paint us into a corner.

---

# Stage 2 (Discussion)

**[2026-12-08, AI]** Opening position. Read §2.1 first; it is the one idea the rest depends on.

## 2.1 The key observation: this is the first feature where Tool_Box *is* the agent

Everything Tool_Box has shipped so far points one way:

```
agent (Claude Code, Copilot, LLM_Monitor)  --MCP-->  Tool_Box toolsets
```

Tool_Box is the **server**; something else does the thinking. A companion flips that: the thinking (the model call, the prompt, the memory) happens **inside** Tool_Box, and the person talks to it directly. So the Companion is not "a toolset that agents call". It is a **small local agent that Tool_Box hosts**, with three properties that make Tool_Box a good home for it:

- Tool_Box already has the **plumbing a long-lived feature needs**: toggle on/off at runtime (reconciler + gate), per-toolset settings with validation (ADR-032/033), per-toolset storage (ADR-034), a lifecycle with start/stop hooks, health reporting (`ComponentStatusRegistry`), a GUI with per-toolset pages, and a token-guarded loopback API.
- Later, the companion can **use Tool_Box's own toolsets** (paint you a picture, build a voxel house with you). That turns the feature from "a chat app bolted on" into "the first agent that lives inside the toolbox". See §2.8.
- It stays **fully local**, the same principle the RAG epic chose (Brainstorm 004, D9).

So the recommendation is: **build it as a toolset-shaped module** (catalog entry, toggle, settings, storage, lifecycle), and accept honestly that it exposes **no MCP tools at first**. Its "front door" is the admin API, not MCP. That needs one new seam (§2.4).

## 2.2 Options considered

| Option | Where the companion lives | Good | Bad |
|---|---|---|---|
| **A. Toolset in the Host** (recommended) | `src/ToolSets/ToolBox.Companion`, composed by the Host; chat over new admin API routes | Reuses toggle, settings, storage, lifecycle, health, GUI page registry; any client (GUI, CLI, later a web avatar page) talks to the same API; memory lives in one place | Admin API grows a "chat" surface (needs an ADR); Host must reach Ollama (Docker: `host.docker.internal`) |
| B. Inside the Desktop GUI | `ToolBox.Desktop` calls Ollama directly | Fastest first demo; audio devices are already on this side | Breaks the "GUI is a thin client" rule (Desktop references Core only); a terminal/CLI client can't reuse it; memory owned by a GUI process that hides to tray |
| C. Its own service process | `ToolBox.Companion.Service` next to the Host | Strong isolation (a hung model can't hurt MCP) | A second background process to locate, lock, start and stop: everything S1 built once, built again |

**Why A over C:** the risk C protects against (a slow model call blocking the Host) is handled by ordinary `async` + cancellation; model inference itself already runs in a different process (Ollama). If voice/STT later gets heavy, Brainstorm 004 §3.2's "hybrid: opt-in child process for heavy toolsets" is still available.

**Why A over B:** B is quicker for one week and worse for every week after. The GUI would own state, and the terminal chat you asked for could not share it.

## 2.3 The entities, as shapes

These are the abstractions and how they point at each other. Fields marked `(later)` exist in the shape from day one so later stages don't need a migration, but nothing reads them yet.

```text
Character                                   // "who" — the personality. A file you can share.
├── Id              : string                //  "mira" (lowercase, '-' allowed)
├── Name            : string                //  "Mira"
├── Description     : string                //  who she is, appearance, background
├── Personality     : string                //  traits, speech style, quirks
├── Scenario        : string                //  the situation the chat starts in
├── Greeting        : string                //  first message, sent as the assistant's first turn
├── ExampleDialogue : List<Turn>            //  few-shot examples of how she talks
├── SystemTemplate  : string?               //  override of the default system prompt template
├── PostHistory     : string?               //  "stay in character" reminder placed AFTER the history
├── DefaultModelId  : string?  ──────────►  ModelProfile.Id
├── Tags            : List<string>
├── Avatar  (later) : { Image, VrmPath, IdleAnimation }
└── Voice   (later) : { TtsEngine, VoiceId, Speed }

ModelProfile                                // "how it thinks" — an Ollama model + its knobs
├── Id              : string                //  "llama-warm"
├── Provider        : "ollama"              //  only one for now; the engine sees IChatClient (§2.5)
├── Model           : string                //  "llama3.1:8b", "qwen3:14b", ...
├── Options         : { Temperature, TopP, RepeatPenalty, NumCtx, Seed? }
├── KeepAlive       : string                //  "30m": keep the model in RAM between messages
└── Think           : bool                  //  reasoning models: off for chat (latency)

UserProfile                                 // "who am I to the character" — one per user
├── Name            : string                //  fills {{user}} in prompts
└── About           : string                //  what every character may know about you

Conversation                                // one chat thread: a character + a model, over time
├── Id              : string
├── CharacterId     : string   ──────────►  Character.Id
├── ModelId         : string   ──────────►  ModelProfile.Id  (can change mid-thread)
├── Title, CreatedAt, UpdatedAt
├── Summary         : string                //  rolling summary of turns that fell out of the window (C2)
└── Messages        : append-only log of Message

Message
├── Id, At          : string, DateTimeOffset
├── Role            : user | assistant | system-note
├── Text            : string
├── ModelId         : string                //  which model wrote it (mixing models is visible)
├── Emotion (later) : Emotion?              //  §3.4: drives the avatar's face
└── Usage           : { PromptTokens, CompletionTokens, Ms }

MemoryItem                                  // long-term memory: belongs to the CHARACTER, not the model (C2)
├── Id, CharacterId
├── Text            : string                //  "Tim's sister is called ..." — one fact per item
├── Kind            : fact | preference | event | relationship
├── SourceMessageIds: List<string>          //  where it came from, so you can check it
├── Importance      : 1..5
├── CreatedAt, LastUsedAt
└── Embedding (later): float[]              //  C3: semantic recall via the S5 vector store
```

Two design choices worth calling out:

- **Memory belongs to the character, not the model.** Switch Mira from `llama3.1` to `qwen3` and she still remembers you. That is exactly the "mix and match" you described, and it falls out of where the arrow points.
- **A `Conversation` records a model per message**, so changing models mid-thread is allowed and visible, not a hidden corruption.

**Character file format:** store characters as **Character Card V3 JSON** (`spec: "chara_card_v3"`), with Tool_Box-only fields under `data.extensions.toolbox`. That's the de facto format the local-character ecosystem (SillyTavern and others) imports and exports, so you can download a card someone else wrote, or export yours, instead of inventing a format nobody else reads. Our `Character` shape above maps onto its fields (`description`, `personality`, `scenario`, `first_mes`, `mes_example`, `system_prompt`, `post_history_instructions`, `tags`). Import of PNG-embedded cards is a later nicety.

## 2.4 Where things live and how they connect

```mermaid
flowchart LR
  subgraph Clients["Clients (on your machine)"]
    CLI["ToolBox.Chat<br/>terminal chat (C1)"]
    GUI["ToolBox.Desktop<br/>Companion page (C1), chat page (C2)"]
    AV["Avatar page (C6)<br/>three.js + VRM, in browser/web view"]
  end

  subgraph Host["ToolBox.Host (background mode)"]
    ADM["Admin API :8095<br/>/api/v1/companion/* (new)"]
    subgraph Comp["ToolBox.Companion (toolset, off by default)"]
      LC["CompanionLifecycle<br/>probe Ollama, report health"]
      ENG["ChatEngine<br/>turn loop, streaming, cancel"]
      PB["PromptBuilder<br/>character + user + memory + history → messages"]
      MEM["Memory (C2)<br/>summarizer, extractor, retriever"]
      ST["Stores<br/>characters · models · conversations · memories"]
    end
    STG[("IToolsetStorage<br/>…/ToolBox/companion/")]
    CSR["ComponentStatusRegistry<br/>companion.llm = ok / unavailable"]
  end

  OL["Ollama :11434<br/>(separate app)"]

  CLI -- "HTTP + Bearer token<br/>SSE stream" --> ADM
  GUI -- same --> ADM
  AV -. "cue events (C6)" .-> ADM
  ADM --> ENG --> PB --> MEM
  ENG -- "IChatClient (streaming)" --> OL
  ENG --> ST --> STG
  LC --> OL
  LC --> CSR
```

**The new seam: toolset-owned admin routes.** Today `AdminApi.MapAdminApi()` maps only control-plane routes and Core knows no toolset (ADR-003). The companion needs its own routes. Proposed (new ADR):

- `ToolBox.Companion` exposes `CompanionAdminEndpoints.Map(RouteGroupBuilder group)` (the project adds `<FrameworkReference Include="Microsoft.AspNetCore.App" />`).
- The **Host** calls it from `MapAdminApi()`, one line. The Host already knows every toolset by name (`ToolBoxCatalog`), so no new plugin mechanism is needed, and Core stays ASP.NET-free.
- Every companion route checks the gate first: toolset off → `409 toolset-off` (problem+json, same style as `pinned-by-env`).
- Because the routes sit inside the existing `/api/v1` group, `AdminGuardMiddleware` already guards them (loopback, Host/Origin checks, Bearer token). The existing test that enumerates the endpoint table keeps that true.
- RAG's planned ingestion endpoints (S5 R-E) have the same need; this ADR gives them the pattern.

**Why the admin plane and not MCP:** epic #23 decision 7 keeps agents away from settings. A chat endpoint isn't a setting, but it reads your private conversations and writes memory, so it belongs behind the token, not on the agent-facing port. Agents get no companion tools in C1. (Whether Claude Code should ever be able to *ask* a character something is open question 7.)

**Docker:** inside the container `localhost:11434` is the container itself. The `ollamaUrl` setting must be `http://host.docker.internal:11434` there. The lifecycle reports that clearly instead of hanging (§2.6).

## 2.5 Talking to the model: `IChatClient`, not "the Ollama API"

The engine should depend on **`Microsoft.Extensions.AI`'s `IChatClient`** abstraction, with an Ollama implementation behind it (OllamaSharp's client implements it — *verify in spike C-A*). Reasons:

- **Swap the backend without touching the engine:** Ollama today; LM Studio, llama.cpp server or Foundry Local tomorrow (all speak an OpenAI-compatible API).
- **Tests use a fake `IChatClient`** that streams scripted tokens. No model needed in CI.
- It's Microsoft's own abstraction for this problem; worth knowing for the job.

Ollama-specific knobs still matter and live in `ModelProfile`:

| Knob | Why it matters for a companion |
|---|---|
| `num_ctx` | Ollama's default context window is small. A companion with a long history needs it raised, and the prompt builder must budget against it. |
| `keep_alive` | Default unloads the model after a few minutes idle; the next message then pays a multi-second load. `30m` keeps conversation snappy. |
| `think` | Reasoning models (qwen3, gpt-oss) "think" before answering; for chat that's latency you don't want. Off by default. |
| `format` (JSON schema) | Not for chat replies (it kills streaming), but **perfect for memory extraction** in C2: ask for `{memories: [{text, kind, importance}]}` and get valid JSON back. |
| tool calling | Needed in C4 (companion uses Tool_Box toolsets). Only some models support it; the profile should say so. |

## 2.6 Startup and runtime flow

```mermaid
sequenceDiagram
  participant G as GUI / CLI
  participant A as Admin API
  participant R as Reconciler
  participant L as CompanionLifecycle
  participant O as Ollama
  participant E as ChatEngine
  participant S as Stores

  Note over G,A: Host already running (background mode, host.json + token)
  G->>A: PUT /toolsets/companion/enabled {true}
  A->>R: RequestReconcile
  R->>L: StartAsync
  L->>S: ensure storage dir; seed sample characters if empty
  L->>O: GET /api/tags (timeout 2 s)
  alt Ollama answers
    L-->>R: started; companion.llm = "ok"
  else no answer
    L-->>R: started anyway; companion.llm = "unavailable: no Ollama at http://…"
  end
  R-->>A: gate open for companion

  G->>A: GET /companion/characters, GET /companion/models
  G->>A: POST /companion/conversations {characterId, modelId}
  A->>E: create → greeting stored as first assistant message
  G->>A: POST /companion/conversations/{id}/messages {text}  (Accept: text/event-stream)
  A->>E: SendAsync(text, ct)
  E->>S: append user message
  E->>E: PromptBuilder.Build(character, user, memory, history, budget)
  E->>O: streaming chat
  loop tokens
    O-->>E: token
    E-->>A: event: token
    A-->>G: event: token
  end
  E->>S: append assistant message (+usage)
  A-->>G: event: done
  Note over E: C2: queue memory extraction in the background, never blocks the reply
```

Rules the flow encodes:

- **Ollama down is "degraded", not "failed".** The toolset still turns on (you can edit characters offline); `/status` shows `companion.llm = unavailable: …`, the same pattern as the voxel viewer's port. A chat request then fails fast with `503 llm-unavailable`.
- **One generation per conversation at a time** (a per-conversation lock); a second send gets `409 busy`.
- **Cancellation is first-class**: the client closing the stream, or `POST …/cancel`, cancels the model call. Voice barge-in (C5) is just this, triggered by your voice.
- **Writes are append-only** (JSONL), so a crash mid-reply loses at most the half-written reply, never the history.

**Streaming over SSE.** The admin API returns `text/event-stream` with typed events. Define the full event vocabulary now, even though C1 only emits the first four, because this stream is the thing the avatar will listen to later (§3.4):

| Event | Data | Emitted from |
|---|---|---|
| `token` | `{text}` | C1 |
| `state` | `{state: thinking \| speaking \| idle}` | C1 |
| `done` | `{messageId, usage}` | C1 |
| `error` | problem+json | C1 |
| `emotion` | `{emotion, intensity}` | C2/C6 |
| `memory` | `{added: [...]}` | C2 |
| `audio` / `viseme` | chunk refs + timings | C5/C6 |

## 2.7 "Local models refuse to be human": why, and the fix

Instruction-tuned models are trained to be *assistants*, so a bare "you are Mira" in the system prompt fights a lot of training, and the model drifts back to "As an AI language model…". What works, in order of impact:

1. **Post-history instruction.** A short reminder placed *after* the chat history, right before the model writes ("Write Mira's next reply. Stay in character; speak as Mira, in first person."). Models weight the end of the prompt most; this is the single most effective lever.
2. **The greeting as a real assistant turn.** The first message is stored as if the character said it, so the model continues a voice it has already "used".
3. **Example dialogue as few-shot turns**, not as prose in the system prompt.
4. **A system template written as a role-play frame**, with `{{char}}` and `{{user}}` macros, rather than "You are a helpful assistant who pretends…".
5. **Model choice.** Some models follow persona prompts far better than others. The `ModelProfile` makes it cheap to try several with the same character; that comparison *is* the mix-and-match feature.

One guardrail worth keeping in the default template, configurable per character: stay in character, but **don't claim to be a real human if the user sincerely asks**. It's your own app, but future-you (or anyone you show it to) will thank you, and it costs nothing in normal chat.

The default template is a file (`companion/templates/default-system.txt`), so you tune it without a rebuild.

## 2.8 Does RAG help? Yes, but as infrastructure, and not in the MVP

Memory for a companion comes in three tiers. Only the third needs RAG-style machinery:

| Tier | What | How | Stage |
|---|---|---|---|
| Short-term | the last N turns | fit as many recent turns as the token budget allows | C1 |
| Mid-term | everything older in *this* conversation | **rolling summary**: when turns fall out of the window, the model summarizes them into `Conversation.Summary` | C2 |
| Long-term | facts across *all* conversations with this character | **memory extraction** (structured output → `MemoryItem`s) + **retrieval** of the relevant few per turn | C2 (keyword + recency), C3 (semantic) |

The RAG **toolset** (S5: document collections that agents search over MCP) is the wrong thing to reuse: different owner, different trust model (decision 7 says agents only read it). The RAG **infrastructure** is exactly right: `IEmbeddingProvider` (ONNX) and `IVectorStore` (SQLite + sqlite-vec). Proposal: when S5 builds those, put them in a small shared library (`ToolBox.Retrieval`) that both `ToolBox.Rag` and `ToolBox.Companion` reference, instead of inside the RAG toolset. Toolsets then never reference each other, and Core stays generic. The companion's memory retrieval sits behind `IMemoryRetriever`, so C2 ships a keyword/recency retriever and C3 swaps in a semantic one without touching the engine.

**Memories must be visible and editable.** You should be able to open "what Mira remembers about me", fix a wrong one, and delete any. That's both good UX and the honest version of memory (the same principle as Claude's own memory).

## 2.9 The terminal idea: keep it, but as the first client, not the final UI

Your step 1 ("click a button, a terminal opens with a text chat") is a good first milestone for a less obvious reason: **a CLI client proves the API is client-agnostic**, the same reason S1 built an admin API before S2 built the GUI. So:

- **`ToolBox.Chat`** — a small console app. It finds the host through `host.json`, reads the admin token (both already in `ToolBox.Core/Instance` and `Core/Admin`, so no Desktop code is needed), lists characters and models, and chats with streaming output. Slash commands: `/new`, `/model <id>`, `/character <id>`, `/history`, `/quit`.
- **The GUI's "Start chat" button launches it in a terminal.** That part is fiddly per OS (macOS: Terminal via `open`/AppleScript; Linux: `x-terminal-emulator`/`gnome-terminal`, varies by desktop; Windows: `wt` or `cmd /c start`), so it gets its own small `TerminalLauncher` with a "copy this command" fallback when no terminal is found.
- **C2 adds a chat page inside the GUI** (Avalonia list + streaming text). That's where the avatar will eventually sit, so the terminal is a stepping stone. The CLI stays as the debugging and scripting client.

## 2.10 Open questions for Timothy

1. **Toolset in the Host (A) vs. something else (§2.2)?** Recommendation A. This is the one that changes everything else.
2. **First UI:** CLI + "open in terminal" button (your idea, recommended for C1), or skip straight to a GUI chat page?
3. **Storage in C1:** plain files (characters as CCv3 JSON, conversations as JSONL, memories as JSON) behind store interfaces, with SQLite arriving in C3 alongside the vector store — or SQLite from day one? Recommendation: files first; readable, debuggable, and Paint already uses the same atomic-write pattern.
4. **Which machine runs Ollama, and which models?** Your Mac (low disk, RAM?) or the Ubuntu box? If the Ubuntu box serves Ollama to the Mac over the LAN, `ollamaUrl` must allow a non-loopback host, and conversations then cross the network in plain HTTP. Fine on a home LAN, worth one sentence in the README. This also picks the default model and `num_ctx`.
5. **Ship sample characters?** Recommendation: two small, original ones (e.g. a cheerful study buddy and a dry-witted engineer mentor) so the feature works out of the box and tests have fixtures.
6. **Where does this sit against Paint?** Paint v1 (M9) is in flight. The companion is isolated (its own toolset), so it can run in parallel, but step C-E touches `AdminApi.cs` (High tier, your review).
7. **Should agents ever reach a character?** E.g. a read-only `ask_character` MCP tool so Claude Code can consult a persona. Recommendation: no for now (decision 7 spirit; your private chats stay off the agent plane); revisit later.

---

# Stage 3 (Implementation Planning) — draft

Epic name: **Companion** (new milestone, e.g. M10). Step ids follow Paint's style (`C-A`, `C-B`, …). **One PR per step into `next`.** Each step's PR follows CLAUDE.md rule 9 (Where this fits, Before → After diagram, plain-language explanation; ARCHITECTURE.md and README updated when structure or behaviour changes). ADR numbers are assigned when written, not here.

## Stage map

```mermaid
flowchart LR
  C1["C1 Text chat MVP<br/>characters · models · CLI · GUI page"] --> C2["C2 Memory + in-GUI chat<br/>summary · extraction · memory editor"]
  C2 --> C3["C3 Semantic memory<br/>needs S5's ToolBox.Retrieval"]
  C1 --> C4["C4 Companion uses toolsets<br/>MCP client, allowlist"]
  C2 --> C5["C5 Voice<br/>push-to-talk → VAD + barge-in"]
  C5 --> C6["C6 3D avatar<br/>VRM, emotions, lip sync"]
  S5["S5 RAG infrastructure"] --> C3
```

## C1 — Text chat MVP (the "toggle, pick, chat" milestone)

**Done when:** you turn Companion on in the GUI, pick a character and a model on its page, click **Start chat**, a terminal opens, and you have a streaming conversation that survives a host restart.

### C-A · Spike + ADR (High tier: new packages)
- Prove from the Host: `IChatClient` (Microsoft.Extensions.AI) over OllamaSharp, **streaming**, against a local Ollama; cancel mid-stream; set `num_ctx`, `keep_alive`, `think: false`.
- Prove an SSE response passes through `PlaneSeparationMiddleware` + `AdminGuardMiddleware` unchanged and is flushed per token (no response buffering).
- Measure: first-token latency with the model warm vs. cold, on your hardware.
- Write the ADR: *companion is a toolset with admin-plane routes, no MCP tools; toolset-owned admin endpoints mapped explicitly by the Host; IChatClient as the model seam.*
- **Output:** spike test (like the #173 image spike), ADR, numbers in the PR.

### C-B · `ToolBox.Companion` skeleton (High tier: new `.csproj`)
- New project under `src/ToolSets/`, `CatalogEntry` with id `companion`, **off by default**, `AddCompanionToolset()`.
- `CompanionSettings` + `Validate` (ADR-032): `ollamaUrl` (absolute http(s) URL), `defaultModelId`, `requestTimeoutSeconds` (ceiling), `maxHistoryTokens` (ceiling). Read per call via `IToolsetSettingsSource` (ADR-033), so the GUI's existing JSON settings editor configures it on day one.
- `CompanionLifecycle`: creates the storage dir lazily, probes Ollama (`/api/tags`, 2 s timeout), sets/removes `companion.llm` in `ComponentStatusRegistry`. Never fails the toolset because Ollama is down.
- Tests: validator cases, lifecycle with a fake HTTP handler (up, down, slow).

### C-C · Domain + stores
- Records from §2.3 (`Character`, `ModelProfile`, `UserProfile`, `Conversation`, `Message`); `MemoryItem` defined but unused.
- `CharacterCardMapper`: CCv3 JSON ⇄ `Character` (extras under `data.extensions.toolbox`); round-trip tests, including a card with unknown fields (preserved, never dropped).
- File stores behind interfaces (`ICharacterStore`, `IModelProfileStore`, `IConversationStore`) under `IToolsetStorage.DirectoryFor("companion")`:
  ```text
  companion/
  ├── characters/<id>.json          CCv3 card
  ├── models.json                   model profiles
  ├── user.json                     user profile
  ├── templates/default-system.txt  editable system template
  └── conversations/<id>.jsonl      line 1 = header, then one message per line
  ```
- Atomic writes for JSON (temp + move, like `PaintPersistence`); JSONL is append + flush.
- Seed two original sample characters and one model profile on first start (open question 5).

### C-D · Engine
- `PromptBuilder`: system template with macros (`{{char}}`, `{{user}}`, `{{description}}`, …) → example dialogue as turns → greeting/history newest-first until the token budget is spent → post-history instruction last. Token estimate is a simple chars/4 heuristic behind `ITokenCounter` (good enough to start; swappable).
- `ChatEngine.SendAsync(conversationId, text, ct) → IAsyncEnumerable<ChatEvent>`: per-conversation lock, append user message, build prompt, stream from `IChatClient`, append assistant message with usage, emit `token/state/done/error`.
- Tests with a fake `IChatClient`: prompt order, budget trimming, cancel mid-stream (partial reply saved and marked `interrupted`), busy conversation → error, Ollama error → `error` event and nothing half-written.

### C-E · Admin endpoints (High tier: Host admin code)
- `CompanionAdminEndpoints.Map(group)` + one call in `AdminApi`, gate check → `409 toolset-off`.

| Route | Purpose |
|---|---|
| `GET /companion/characters`, `GET/PUT/DELETE /companion/characters/{id}` | list, read, create-or-replace, delete (validated card) |
| `GET /companion/models` | profiles + models Ollama actually has (`/api/tags`), flagged when a profile names a model that isn't pulled |
| `PUT /companion/models/{id}` | create or replace a profile |
| `GET/PUT /companion/user` | the user profile |
| `GET /companion/conversations?characterId=` | list (id, title, character, updated) |
| `POST /companion/conversations` | `{characterId, modelId?}` → new conversation with the greeting |
| `GET /companion/conversations/{id}` | header + messages (paged) |
| `POST /companion/conversations/{id}/messages` | `{text}` → **SSE stream** (§2.6) |
| `POST /companion/conversations/{id}/cancel` | stop the running generation |
| `PATCH /companion/conversations/{id}` | change model or title |

- Errors: problem+json with stable codes (`toolset-off`, `llm-unavailable`, `busy`, `unknown-character`, `model-not-pulled`).
- Tests: endpoint table still all guarded; each code path; SSE framing.

### C-F · `ToolBox.Chat` CLI (High tier: new `.csproj`)
- Console app: locate host (`HostInfoFile` + `HostProbe`), token (`AdminTokenStore` read path), friendly errors ("Host not running — start it from the GUI", "Companion is off").
- `toolbox-chat [--character mira] [--model llama-warm] [--conversation <id>]`; with no args, an interactive picker.
- Streams tokens as they arrive; Ctrl-C cancels the reply (sends `/cancel`), a second Ctrl-C quits.
- Slash commands from §2.9.

### C-G · GUI Companion page
- `PageRegistry.Register("companion", …)` + one `DataTemplate` (the documented way to add a page).
- Page: Ollama status line, character list (name, description, default model), model dropdown, **Start chat**, simple character editor (form over the CCv3 fields), "Edit model profiles" (JSON editor is fine for C1).
- `TerminalLauncher` (per-OS, §2.9) runs `toolbox-chat --character … --model …`; if no terminal is found, shows the command with a Copy button.

### C-H · Verify + docs
- E2E test (opt-in, `TOOLBOX_E2E=1`): Host in background mode + a **fake Ollama** (tiny HTTP stub that streams NDJSON like `/api/chat`) → create conversation → stream → restart host → history intact.
- README section (setup Ollama, pull a model, Docker `host.docker.internal` note), ARCHITECTURE.md (new toolset, new admin routes, new seam), TOOL_CATALOG note ("Companion: no MCP tools").
- Manual checks list, epic lecture (one per epic, per your preference).

## C2 — Memory + chat inside the GUI
- **Rolling summary**: when the budget drops turns, summarize them into `Conversation.Summary` (one extra model call, in the background, cheap prompt).
- **Memory extraction**: after each exchange (debounced) or at conversation end, a structured-output call returns new `MemoryItem`s; deduplicate against existing ones; emit `memory` events.
- **Retrieval v1** (`KeywordRecencyRetriever`): top-k memories by keyword overlap + importance + recency, inserted into the system prompt under "What {{char}} remembers".
- **Memory editor** in the GUI: list/search/edit/delete per character; "forget this conversation".
- **GUI chat page**: message list, streaming, cancel, model switcher, character header (this replaces the terminal as the main UI; the CLI stays).
- **Emotion tag (cheap start for C6)**: template asks the model to begin each reply with a tag like `[happy]`; a stream filter strips it and emits an `emotion` event. Even with no avatar, the chat page can show it as an icon. This gets the data flowing early.

## C3 — Semantic memory (after S5's R-A … R-D)
- Move `IEmbeddingProvider` / `IVectorStore` into `ToolBox.Retrieval` (shared library) as part of S5, or as the first C3 step if S5 already shipped them inside `ToolBox.Rag`.
- `SemanticMemoryRetriever`: embed memories on write, embed the latest user turn, cosine top-k, blended with recency.
- Optional: move conversations + memories to SQLite at the same time (one DB with the vectors).

## C4 — The companion uses Tool_Box toolsets
- The engine becomes an **MCP client of its own host** (the C# MCP SDK has a client; its tools can be handed to `IChatClient` as functions) and passes tools to models that support tool calling.
- **Per-character allowlist** of toolsets, default empty; read-only tools first (time, voxel queries); write tools (paint, voxel build) behind an explicit per-character opt-in. Never control-plane tools.
- Result: "Mira, paint me a sunset" ends in a painting on the Paint canvas. This is the feature that makes the companion *belong* in Tool_Box.

## C5 — Voice
- **Audio I/O in the client** (GUI), always: the Host may be in Docker with no microphone or speakers. Audio is sent to the Host over the same loopback API.
- **STT in the Host**: Whisper.net (whisper.cpp bindings, GGML models; CoreML runtime exists for Apple). **TTS in the Host**: Kokoro (82M, ONNX; KokoroSharp packages it for .NET) as the default, Piper as a lighter alternative. Both behind interfaces (`ISpeechToText`, `ITextToSpeech`).
- Order: **push-to-talk** first (hold a key, record, transcribe, send), then **VAD** (Silero) for hands-free, then **barge-in** (you start talking → cancel TTS playback and the generation; this is C1's cancellation path, reused).
- **Sentence-chunked TTS**: speak sentence 1 while the model is still writing sentence 3. That is what makes it feel conversational; a rough local budget is a few seconds end to end, dominated by the model.
- Character gets `Voice { engine, voiceId, speed }`.

## C6 — 3D avatar
See §3.4 below for the design guardrails that make this stage cheap when it comes.
- **Renderer:** a web page using three.js + `@pixiv/three-vrm` (VRM is the standard format for humanoid avatars with face expressions and spring-bone hair/cloth physics). The project already has a three.js viewer, and decision 1's fallback (open in the default browser) applies. Whether Avalonia can embed a web view reliably on all three OSes is a spike, not an assumption.
- The page subscribes to the conversation's event stream and drives: **expressions** from `emotion` events, **mouth** from `viseme` events (or simply audio amplitude as v1), **idle/talking/thinking animations** from `state` events, blinking and look-at on its own.
- Character gets `Avatar { vrmPath, idleAnimation }`; VRM files live in the character's storage folder.

---

# 3. Keeping the future in mind now (cheap decisions in C1 that save rewrites later)

## 3.1 The event stream is the contract
Every client (CLI, chat page, voice loop, avatar) is just a subscriber to `ChatEvent`s. If C1 already streams **typed events** (not raw text), C2–C6 *add event types*; nobody rewrites the transport. This is the single most important future-proofing choice in the plan.

## 3.2 Cancellation everywhere
Voice barge-in, "stop generating", closing the window and switching characters mid-reply are all the same operation. If every engine call takes a `CancellationToken` from C1 and a cancelled reply is saved as `interrupted`, voice gets barge-in for free.

## 3.3 Reserve the fields, don't build them
`Character.Avatar`, `Character.Voice`, `Message.Emotion`, `MemoryItem.Embedding` exist in the shapes from C-C (nullable, ignored). The CCv3 extension object makes this free: unknown fields round-trip.

## 3.4 An emotion vocabulary that maps onto VRM
Define `Emotion` now as `neutral, happy, sad, angry, surprised, relaxed` — VRM 1.0's preset expressions are `happy, angry, sad, relaxed, surprised` (plus `neutral`), and its mouth presets `aa, ih, ou, ee, oh` are the five visemes a TTS-driven lip sync needs. Choosing the vocabulary to match the avatar standard means the C2 emotion tag drives a C6 face with a lookup table, not a redesign.

## 3.5 Audio stays on the client side of the wire
Decide now that the Host never touches audio devices. It keeps Docker mode working and keeps one obvious place (the client) for platform-specific audio code.

## 3.6 Keep the model behind `IChatClient`
When a better local runtime appears, it's a new implementation, not a refactor.

---

# 4. Risks

| Risk | Mitigation |
|---|---|
| Local model quality varies a lot for role-play | Model profiles make comparison cheap; post-history instruction (§2.7); document 2–3 models that worked on your hardware |
| Small context windows | Token budget in `PromptBuilder` from C1; summaries and memory in C2 |
| Slow first token (model load) | `keep_alive`; lifecycle can pre-warm the default model when the toolset starts (optional setting) |
| Disk on the Mac (models are GBs) | Run Ollama on the Ubuntu box (open question 4); or set `OLLAMA_MODELS` to the T7 |
| SSE through the guard/middleware buffers instead of streaming | Proven in spike C-A before any feature work |
| Scope creep (voice and avatar are each epics) | C1 has a hard "done when"; C5/C6 are separate epics with their own spikes |
| Private conversations on disk | Same per-user directory and permissions model as the desired-state file; "forget" deletes for real; nothing leaves the machine unless you point `ollamaUrl` elsewhere |

---

# 5. What this teaches (for the lecture at the end of C1)

- Hosting an **agent loop** vs. serving tools: the same platform from the other side of MCP.
- **Streaming** end to end: `IAsyncEnumerable`, SSE framing, back-pressure, cancellation propagating from a closed socket to a model call.
- **Prompt assembly as a data structure** with a budget, not string concatenation.
- **Memory architecture**: working memory, summaries, extracted facts, retrieval (the same tiers real assistants use).
- **Abstractions at the right seams**: `IChatClient`, `IMemoryRetriever`, `ISpeechToText`, and why each one exists.

---

# 6. References

- Character Card V3 spec — https://github.com/kwaroran/character-card-spec-v3
- Ollama API (chat, streaming, `keep_alive`, `num_ctx`, structured outputs, tools) — https://docs.ollama.com/api/chat.md · https://docs.ollama.com/capabilities/structured-outputs.md
- `@pixiv/three-vrm` (VRM in three.js) — https://github.com/pixiv/three-vrm
- Whisper.net (whisper.cpp for .NET) — https://github.com/sandrohanea/whisper.net
- KokoroSharp (Kokoro TTS on ONNX for .NET) — https://github.com/Lyrcaxis/KokoroSharp
- Local VAD → STT → LLM → TTS pipeline in .NET (design reference for C5) — https://elbruno.com/2026/03/02/%f0%9f%8e%99%ef%b8%8f%f0%9f%a4%96-real-time-ai-conversations-in-net-local-stt-tts-vad-and-llm-no-cloud-required/

---

## Stage 3 Discussion

*(Timothy and the AI revise the plan here.)*
