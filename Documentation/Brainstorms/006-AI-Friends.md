2026_12_08_12_17-(AI-Friends)

# 006 — AI Friends: characters you can talk to, on local models

**Status (2026-12-08): design agreed, F1 plan final.** Timothy, the author and a reviewer agreed the design in the Stage 3 Discussion at the bottom; its decisions are folded into the text above it. F1 becomes GitHub epic **M10 — AI Friends F1** with task issues F-A … F-H (drafts in `Claude outputs/epic-drafts/08*`). F2–F6 stay here as future epics. This document is the design record; the GitHub issues are where the work happens.

**Names.** The feature is **AI Friends** (renamed from "Companion" on 2026-12-08). Toolset id `friends`, project `ToolBox.Friends`, admin routes `/api/v1/friends/*`, stages **F1–F6**, task codes **F-A …**. One AI friend is a *character* (the Character Card term) paired with a *model*.

---

# Stage 1 (Design Documentation)

*Timothy's goal, as stated 2026-12-08 (paraphrased):*

1. Something like Grok's AI friends: **characters you can hold a conversation with**, but running on **local models** (Ollama), so there are no time or message limits.
2. Three separate things that mix and match:
   - a **personality / character** (many of them),
   - a **model** (the same character can run on a different model),
   - the **memories** of the conversations.
3. A way to **create characters** and to **configure the local model**. Local models tend to refuse being "humanised"; a prompt should fix that.
4. A first stage that is small: **toggle the tool on, pick a character, click a button, and a terminal opens with a text chat** with that character.
5. Unsure whether the existing **RAG** plans help here, even though chat histories and prompts need storing.
6. **Why "AI Friends"** (added 2026-12-08): the point is friendship, including for someone who is alone, not a novelty chatbot. That shapes the design rules in §2.7.
7. Later stages: **voice** (speech → text → model → text → speech) and a **3D avatar** that reacts while it talks. Build in stages; keep the end goal in mind so the early stages don't paint us into a corner.

---

# Stage 2 (Discussion)

**[2026-12-08, AI]** Opening position. Read §2.1 first; it is the one idea the rest depends on.

## 2.1 The key observation: this is the first feature where Tool_Box *is* the agent

Everything Tool_Box has shipped so far points one way:

```
agent (Claude Code, Copilot, LLM_Monitor)  --MCP-->  Tool_Box toolsets
```

Tool_Box is the **server**; something else does the thinking. An AI friend flips that: the thinking (the model call, the prompt, the memory) happens **inside** Tool_Box, and the person talks to it directly. So AI Friends is not "a toolset that agents call". It is a **small local agent that Tool_Box hosts**, with three properties that make Tool_Box a good home for it:

- Tool_Box already has the **plumbing a long-lived feature needs**: toggle on/off at runtime (reconciler + gate), per-toolset settings with validation (ADR-032/033), per-toolset storage (ADR-034), a lifecycle with start/stop hooks, health reporting (`ComponentStatusRegistry`), a GUI with per-toolset pages, and a token-guarded loopback API.
- Later, the friend can **use Tool_Box's own toolsets** (paint you a picture, build a voxel house with you). That turns the feature from "a chat app bolted on" into "the first agent that lives inside the toolbox". See §2.8.
- It stays **fully local**, the same principle the RAG epic chose (Brainstorm 004, D9).

So the recommendation is: **build it as a toolset-shaped module** (catalog entry, toggle, settings, storage, lifecycle), and accept honestly that it exposes **no MCP tools at first**. Its "front door" is the admin API, not MCP. That needs one new seam (§2.4).

## 2.2 Options considered

| Option | Where the friend lives | Good | Bad |
|---|---|---|---|
| **A. Toolset in the Host** (recommended) | `src/ToolSets/ToolBox.Friends`, composed by the Host; chat over new admin API routes | Reuses toggle, settings, storage, lifecycle, health, GUI page registry; any client (GUI, CLI, later a web avatar page) talks to the same API; memory lives in one place | Admin API grows a "chat" surface (needs an ADR); Host must reach Ollama (Docker: `host.docker.internal`) |
| B. Inside the Desktop GUI | `ToolBox.Desktop` calls Ollama directly | Fastest first demo; audio devices are already on this side | Breaks the "GUI is a thin client" rule (Desktop references Core only); a terminal/CLI client can't reuse it; memory owned by a GUI process that hides to tray |
| C. Its own service process | `ToolBox.Friends.Service` next to the Host | Strong isolation (a hung model can't hurt MCP) | A second background process to locate, lock, start and stop: everything S1 built once, built again |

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
├── Provenance      : authored | imported   //  where it came from; never changes on edit
├── TrustedBy       : string?               //  set only by you, in the GUI (gates tools in F4)
├── Avatar  (later) : { Image, VrmPath, IdleAnimation }
└── Voice   (later) : { TtsEngine, VoiceId, Speed }

ModelProfile                                // "how it thinks" — an Ollama model + its knobs
├── Id              : string                //  "llama-warm"
├── Provider        : "ollama"              //  only one for now; the engine sees IChatClient (§2.5)
├── Model           : string                //  "llama3.1:8b", "qwen3:14b", ...
├── Options         : { Temperature, TopP, RepeatPenalty, NumCtx, Seed? }
├── KeepAlive       : string                //  "10m": keep the model in RAM between messages (§2.11)
└── Think           : bool                  //  reasoning models: off for chat (latency)

UserProfile                                 // "who am I to the character" — one per user
├── Name            : string                //  fills {{user}} in prompts
└── About           : string                //  what every character may know about you

Conversation                                // one chat thread: a character + a model, over time
├── Id              : string
├── CharacterId     : string   ──────────►  Character.Id
├── ModelId         : string   ──────────►  ModelProfile.Id  (can change mid-thread)
├── Title, CreatedAt, UpdatedAt
├── Summary         : string                //  rolling summary of turns that fell out of the window (F2)
└── Messages        : append-only log of Message

Message
├── Id, At          : string, DateTimeOffset
├── Role            : user | assistant | system-note
├── Text            : string
├── ModelId         : string                //  which model wrote it (mixing models is visible)
├── Emotion (later) : Emotion?              //  §3.4: drives the avatar's face
└── Usage           : { PromptTokens, CompletionTokens, Ms }

MemoryItem                                  // long-term memory: belongs to the CHARACTER, not the model (F2)
├── Id, CharacterId
├── Text            : string                //  "Tim's sister is called ..." — one fact per item
├── Kind            : fact | preference | event | relationship
├── SourceMessageIds: List<string>          //  where it came from, so you can check it
├── Importance      : 1..5
├── CreatedAt, LastUsedAt
└── Embedding (later): float[]              //  F3: semantic recall via the S5 vector store
```

Two design choices worth calling out:

- **Memory belongs to the character, not the model.** Switch Mira from `llama3.1` to `qwen3` and she still remembers you. That is exactly the "mix and match" you described, and it falls out of where the arrow points.
- **A `Conversation` records a model per message**, so changing models mid-thread is allowed and visible, not a hidden corruption.

**Character file format:** store characters as **Character Card V3 JSON** (`spec: "chara_card_v3"`), with Tool_Box-only fields under `data.extensions.toolbox`. That's the de facto format the local-character ecosystem (SillyTavern and others) imports and exports, so you can download a card someone else wrote, or export yours, instead of inventing a format nobody else reads. Our `Character` shape above maps onto its fields (`description`, `personality`, `scenario`, `first_mes`, `mes_example`, `system_prompt`, `post_history_instructions`, `tags`). Import of PNG-embedded cards is a later nicety.

## 2.4 Where things live and how they connect

```mermaid
flowchart LR
  subgraph Clients["Clients (on your machine)"]
    CLI["ToolBox.Chat<br/>terminal chat (F1)"]
    GUI["ToolBox.Desktop<br/>AI Friends page (F1), chat page (F2)"]
    AV["Avatar page (F6)<br/>three.js + VRM, in browser/web view"]
  end

  subgraph Host["ToolBox.Host (background mode)"]
    ADM["Admin API :8095<br/>/api/v1/friends/* (new)"]
    subgraph Comp["ToolBox.Friends (toolset, off by default)"]
      LC["FriendsLifecycle<br/>probe Ollama, report health"]
      ENG["ChatEngine<br/>turn loop, streaming, cancel"]
      PB["PromptBuilder<br/>character + user + memory + history → messages"]
      MEM["Memory (F2)<br/>summarizer, extractor, retriever"]
      ST["Stores<br/>characters · models · conversations · memories"]
    end
    STG[("IToolsetStorage<br/>…/ToolBox/friends/")]
    CSR["ComponentStatusRegistry<br/>friends.llm = ok / unavailable"]
  end

  OL["Ollama :11434<br/>(separate app)"]

  CLI -- "HTTP + Bearer token<br/>SSE stream" --> ADM
  GUI -- same --> ADM
  AV -. "cue events (F6)" .-> ADM
  ADM --> ENG --> PB --> MEM
  ENG -- "IChatClient (streaming)" --> OL
  ENG --> ST --> STG
  LC --> OL
  LC --> CSR
```

**The new seam: toolset-owned admin routes.** Today `AdminApi.MapAdminApi()` maps only control-plane routes and Core knows no toolset (ADR-003). The friend needs its own routes. Proposed (new ADR):

- `ToolBox.Friends` exposes `FriendsAdminEndpoints.Map(RouteGroupBuilder group)` (the project adds `<FrameworkReference Include="Microsoft.AspNetCore.App" />`).
- The **Host** calls it from `MapAdminApi()`, one line. The Host already knows every toolset by name (`ToolBoxCatalog`), so no new plugin mechanism is needed, and Core stays ASP.NET-free.
- Every friend route checks the gate first: toolset off → `409 toolset-off` (problem+json, same style as `pinned-by-env`).
- Because the routes sit inside the existing `/api/v1` group, `AdminGuardMiddleware` already guards them (loopback, Host/Origin checks, Bearer token). The existing test that enumerates the endpoint table keeps that true.
- RAG's planned ingestion endpoints (S5 R-E) have the same need; this ADR gives them the pattern.

**Why the admin plane and not MCP:** epic #23 decision 7 keeps agents away from settings. A chat endpoint isn't a setting, but it reads your private conversations and writes memory, so it belongs behind the token, not on the agent-facing port. Agents get no friend tools in F1. (Whether Claude Code should ever be able to *ask* a character something is open question 7.)

**Docker:** inside the container `localhost:11434` is the container itself. The `ollamaUrl` setting must be `http://host.docker.internal:11434` there. The lifecycle reports that clearly instead of hanging (§2.6).

## 2.5 Talking to the model: `IChatClient`, not "the Ollama API"

The engine should depend on **`Microsoft.Extensions.AI`'s `IChatClient`** abstraction, with an Ollama implementation behind it (OllamaSharp's client implements it — *verify in spike F-A*). Reasons:

- **Swap the backend without touching the engine:** Ollama today; LM Studio, llama.cpp server or Foundry Local tomorrow (all speak an OpenAI-compatible API).
- **Tests use a fake `IChatClient`** that streams scripted tokens. No model needed in CI.
- It's Microsoft's own abstraction for this problem; worth knowing for the job.

Ollama-specific knobs still matter and live in `ModelProfile`:

| Knob | Why it matters for an AI friend |
|---|---|
| `num_ctx` | Ollama's default context window is small. An AI friend with a long history needs it raised, and the prompt builder must budget against it. |
| `keep_alive` | Default unloads the model after a few minutes idle; the next message then pays a multi-second load. `10m` keeps a conversation snappy without holding 8 GB hostage (§2.11). |
| `think` | Reasoning models (qwen3, gpt-oss) "think" before answering; for chat that's latency you don't want. Off by default. |
| `format` (JSON schema) | Not for chat replies (it kills streaming), but **perfect for memory extraction** in F2: ask for `{memories: [{text, kind, importance}]}` and get valid JSON back. |
| tool calling | Needed in F4 (friend uses Tool_Box toolsets). Only some models support it; the profile should say so. |

## 2.6 Startup and runtime flow

```mermaid
sequenceDiagram
  participant G as GUI / CLI
  participant A as Admin API
  participant R as Reconciler
  participant L as FriendsLifecycle
  participant O as Ollama
  participant E as ChatEngine
  participant S as Stores

  Note over G,A: Host already running (background mode, host.json + token)
  G->>A: PUT /toolsets/friends/enabled {true}
  A->>R: RequestReconcile
  R->>L: StartAsync
  L->>S: ensure storage dir; seed sample characters if empty
  L->>O: GET /api/tags (timeout 2 s)
  alt Ollama answers
    L-->>R: started; friends.llm = "ok"
  else no answer
    L-->>R: started anyway; friends.llm = "unavailable: no Ollama at http://…"
  end
  R-->>A: gate open for friend

  G->>A: GET /friends/characters, GET /friends/models
  G->>A: POST /friends/conversations {characterId, modelId}
  A->>E: create → greeting stored as first assistant message
  G->>A: POST /friends/conversations/{id}/messages {text}  (Accept: text/event-stream)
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
  Note over E: F2: queue memory extraction in the background, never blocks the reply
```

Rules the flow encodes:

- **Ollama down is "degraded", not "failed".** The toolset still turns on (you can edit characters offline); `/status` shows `friends.llm = unavailable: …`, the same pattern as the voxel viewer's port. A chat request then fails fast with `503 llm-unavailable`.
- **One generation per conversation at a time** (a per-conversation lock); a second send gets `409 busy`.
- **Cancellation is first-class**: the client closing the stream, or `POST …/cancel`, cancels the model call. Voice barge-in (F5) is just this, triggered by your voice.
- **Writes are append-only** (JSONL), so a crash mid-reply loses at most the half-written reply, never the history.

**Streaming over SSE.** The admin API returns `text/event-stream` with typed events. Define the full event vocabulary now, even though F1 only emits the first four, because this stream is the thing the avatar will listen to later (§3.4):

| Event | Data | Emitted from |
|---|---|---|
| `token` | `{text}` | F1 |
| `state` | `{state: thinking \| speaking \| idle}` | F1 |
| `done` | `{messageId, usage}` | F1 |
| `error` | problem+json | F1 |
| `emotion` | `{emotion, intensity}` | F2/F6 |
| `memory` | `{added: [...]}` | F2 |
| `audio` / `viseme` | chunk refs + timings | F5/F6 |

## 2.7 "Local models refuse to be human": why, and the fix

Instruction-tuned models are trained to be *assistants*, so a bare "you are Mira" in the system prompt fights a lot of training, and the model drifts back to "As an AI language model…". What works, in order of impact:

1. **Post-history instruction.** A short reminder placed *after* the chat history, right before the model writes ("Write Mira's next reply. Stay in character; speak as Mira, in first person."). Models weight the end of the prompt most; this is the single most effective lever.
2. **The greeting as a real assistant turn.** The first message is stored as if the character said it, so the model continues a voice it has already "used".
3. **Example dialogue as few-shot turns**, not as prose in the system prompt.
4. **A system template written as a role-play frame**, with `{{char}}` and `{{user}}` macros, rather than "You are a helpful assistant who pretends…".
5. **Model choice.** Some models follow persona prompts far better than others. The `ModelProfile` makes it cheap to try several with the same character; that comparison *is* the mix-and-match feature.

**Design rules for a friend** (agreed in the review; they follow from what "AI Friends" is for):

- **Honest about what it is.** Stay in character, but **don't claim to be a real human if the user sincerely asks**. Default on, configurable per character. *(Superseded for F1, 2026-12-09, issue #187: honesty is always on, lives in the default template, and `Character` has no per-character switch.)*
- **No engagement mechanics.** No character messages first, no "I missed you" nudges, no streaks. A friend speaks when spoken to.
- **A good friend points outward too.** The default template lets a character encourage the user's real-world relationships and plans, and never discourage them. That's what friendship for someone who is alone should look like.

The default template is a file (`friends/templates/default-system.txt`), so you tune it without a rebuild.

## 2.8 Does RAG help? Yes, but as infrastructure, and not in the MVP

Memory for an AI friend comes in three tiers. Only the third needs RAG-style machinery:

| Tier | What | How | Stage |
|---|---|---|---|
| Short-term | the last N turns | fit as many recent turns as the token budget allows | F1 |
| Mid-term | everything older in *this* conversation | **rolling summary**: when turns fall out of the window, the model summarizes them into `Conversation.Summary` | F2 |
| Long-term | facts across *all* conversations with this character | **memory extraction** (structured output → `MemoryItem`s) + **retrieval** of the relevant few per turn | F2 (keyword + recency), F3 (semantic) |

The RAG **toolset** (S5: document collections that agents search over MCP) is the wrong thing to reuse: different owner, different trust model (decision 7 says agents only read it). The RAG **infrastructure** is exactly right: `IEmbeddingProvider` (ONNX) and `IVectorStore` (SQLite + sqlite-vec). Proposal: when S5 builds those, put them in a small shared library (`ToolBox.Retrieval`) that both `ToolBox.Rag` and `ToolBox.Friends` reference, instead of inside the RAG toolset. Toolsets then never reference each other, and Core stays generic. The friend's memory retrieval sits behind `IMemoryRetriever`, so F2 ships a keyword/recency retriever and F3 swaps in a semantic one without touching the engine.

**Memories must be visible and editable.** You should be able to open "what Mira remembers about me", fix a wrong one, and delete any. That's both good UX and the honest version of memory (the same principle as Claude's own memory).

## 2.9 The terminal idea: keep it, but as the first client, not the final UI

Your step 1 ("click a button, a terminal opens with a text chat") is a good first milestone for a less obvious reason: **a CLI client proves the API is client-agnostic**, the same reason S1 built an admin API before S2 built the GUI. So:

- **`ToolBox.Chat`** — a small console app. It finds the host through `host.json`, reads the admin token (both already in `ToolBox.Core/Instance` and `Core/Admin`, so no Desktop code is needed), lists characters and models, and chats with streaming output. Slash commands: `/new`, `/model <id>`, `/character <id>`, `/history`, `/quit`.
- **The GUI's "Start chat" button** (decided 2026-12-08): **on macOS it opens Terminal.app** running the command; **on Linux and Windows it shows the exact `toolbox-chat …` command with a Copy button**. A launcher for every OS would be per-desktop code that F2's chat page makes throwaway; macOS is Timothy's daily machine, so it gets the real button.
- **F2 adds a chat page inside the GUI** (Avalonia list + streaming text). That's where the avatar will eventually sit, so the terminal is a stepping stone. The CLI stays as the debugging and scripting client.

## 2.10 Open questions for Timothy — all answered (2026-12-08)

Answers: **1** A, a toolset in the Host. **2** CLI first; real launcher on macOS only, Copy elsewhere (§2.9). **3** Files first. **4** The Mac (MacBook Air M2, 8 GB): small models, see §2.11; the Ubuntu box is an option later via `allowRemoteOllama`. **5** Yes, two original sample characters. **6** AI Friends F1 now, Paint parked at P-E (review point 6). **7** No agent access to characters for now.

The original questions, for the record:

1. **Toolset in the Host (A) vs. something else (§2.2)?** Recommendation A. This is the one that changes everything else.
2. **First UI:** CLI + "open in terminal" button (your idea, recommended for F1), or skip straight to a GUI chat page?
3. **Storage in F1:** plain files (characters as CCv3 JSON, conversations as JSONL, memories as JSON) behind store interfaces, with SQLite arriving in F3 alongside the vector store — or SQLite from day one? Recommendation: files first; readable, debuggable, and Paint already uses the same atomic-write pattern.
4. **Which machine runs Ollama, and which models?** Your Mac (low disk, RAM?) or the Ubuntu box? If the Ubuntu box serves Ollama to the Mac over the LAN, `ollamaUrl` must allow a non-loopback host, and conversations then cross the network in plain HTTP. Fine on a home LAN, worth one sentence in the README. This also picks the default model and `num_ctx`.
5. **Ship sample characters?** Recommendation: two small, original ones (e.g. a cheerful study buddy and a dry-witted engineer mentor) so the feature works out of the box and tests have fixtures.
6. **Where does this sit against Paint?** Paint v1 (M9) is in flight. The friend is isolated (its own toolset), so it can run in parallel, but step F-E touches `AdminApi.cs` (High tier, your review).
7. **Should agents ever reach a character?** E.g. a read-only `ask_character` MCP tool so Claude Code can consult a persona. Recommendation: no for now (decision 7 spirit; your private chats stay off the agent plane); revisit later.

## 2.11 Hardware and models (answers open question 4)

Timothy's main machine: **MacBook Air M2 (2022), 8 GB unified memory, about 5.3 GB usable by the GPU, fanless**, internal disk tight (models live on the T7 via `OLLAMA_MODELS`). What follows from that:

- **Models of 3–4B parameters only** for daily use, one at a time. Candidates for the F-A spike to compare with the same character: `llama3.2:3b` (small, follows character instructions well), `qwen3.5:4b` or `qwen3:4b` (strong instruction following; run with thinking **off**), `gemma3:4b`. 7–8B models (~5 GB) sit right at the GPU limit and push the Mac into swap: possible for an experiment, not the default.
- **`num_ctx` 4096 by default** (Ollama's own default). *Superseded: the F-A measurements (`docs/measurements/ai-friends-models.md`) chose 8192 for `llama3.2:3b`; 4096 is the fallback.* The conversation's memory use grows with the window, so the spike measures 8192 too before anything raises it. The prompt budget (F-D) is what makes a small window livable, and F2's summaries and memory carry the rest.
- **`keep_alive` 10 minutes, not 30.** On 8 GB a model held in memory squeezes everything else; ten minutes covers a conversation's pauses.
- **Run the Host natively on the Mac, not in Docker.** Docker Desktop's VM takes memory the model needs. Docker stays supported (and tested in CI), just not the recommended way on this machine.
- **Expect slower replies when the Mac is hot or busy**; quit memory-heavy apps first. `ollama ps` should say `100% GPU`.
- **Later stages are tight on this machine.** Two chat models at once won't fit, so F2's summary and memory calls reuse the chat model, one after another. F3's embedding model is small and fits next to it. Voice (F5) adds Whisper and Kokoro, a few hundred MB each; the F5 spike checks whether that still fits, or whether the Ubuntu box should serve the model then.

---

# Stage 3 (Implementation Planning) — draft

Epic name: **AI Friends F1** (milestone **M10 — AI Friends F1**). Step ids follow Paint's style (`F-A`, `F-B`, …). **One PR per step into `next`.** Each step's PR follows CLAUDE.md rule 9 (Where this fits, Before → After diagram, plain-language explanation; ARCHITECTURE.md and README updated when structure or behaviour changes). ADR numbers are assigned when written, not here.

## Stage map

```mermaid
flowchart LR
  F1["F1 Text chat MVP<br/>characters · models · CLI · GUI page"] --> F2["F2 Memory + in-GUI chat<br/>summary · extraction · memory editor"]
  F2 --> F3["F3 Semantic memory<br/>needs S5's ToolBox.Retrieval"]
  F1 --> F4["F4 Friends use toolsets<br/>MCP client, allowlist"]
  F2 --> F5["F5 Voice<br/>push-to-talk → VAD + barge-in"]
  F5 --> F6["F6 3D avatar<br/>VRM, emotions, lip sync"]
  S5["S5 RAG infrastructure"] --> F3
```

## F1 — Text chat MVP (the "toggle, pick, chat" milestone)

**Done when:** you turn AI Friends on in the GUI, pick a character and a model on its page, click **Start chat** (macOS: Terminal opens; elsewhere: copy the command into a terminal), and you have a streaming conversation that survives a host restart.

### F-A · Spike + ADR (High tier: new packages)
- Prove from the Host: `IChatClient` (Microsoft.Extensions.AI) over OllamaSharp, **streaming**, against a local Ollama; cancel mid-stream; set `num_ctx`, `keep_alive`, `think: false`.
- Prove an SSE response passes through `PlaneSeparationMiddleware` + `AdminGuardMiddleware` unchanged and is flushed per token (no response buffering).
- Measure on the MacBook Air M2 (8 GB): first-token latency and words per second, warm vs. cold, for the §2.11 candidates, at `num_ctx` 4096 and 8192; check `ollama ps` shows 100% GPU. Recommend the default model profile from the numbers.
- Write the ADR: *AI Friends is a toolset with admin-plane routes, no MCP tools; toolset-owned admin endpoints mapped explicitly by the Host; IChatClient as the model seam.* The ADR says plainly that the admin port's purpose **widens** from "control plane" to "control plane plus private user-facing APIs (loopback, token-guarded)" and amends ADR-019's description accordingly (review point 1).
- **Output:** spike test (like the #173 image spike), ADR, numbers in the PR.

### F-B · `ToolBox.Friends` skeleton (High tier: new `.csproj`)
- New project under `src/ToolSets/`, `CatalogEntry` with id `friends`, **off by default**, `AddFriendsToolset()`.
- `FriendsSettings` + `Validate` (ADR-032): `ollamaUrl` (absolute http(s) URL; a non-loopback host is rejected unless `allowRemoteOllama: true` is also set, review point 5), `allowRemoteOllama`, `defaultModelId`, `keepAlive` (default `10m`), `requestTimeoutSeconds` (ceiling), `maxHistoryTokens` (ceiling). Read per call via `IToolsetSettingsSource` (ADR-033), so the GUI's existing JSON settings editor configures it on day one.
- `FriendsLifecycle`: creates the storage dir lazily, probes Ollama (`/api/tags`, 2 s timeout), sets/removes `friends.llm` in `ComponentStatusRegistry`. Never fails the toolset because Ollama is down.
- Tests: validator cases, lifecycle with a fake HTTP handler (up, down, slow).

### F-C · Domain + stores
- Records from §2.3 (`Character`, `ModelProfile`, `UserProfile`, `Conversation`, `Message`); `MemoryItem` defined but unused.
- `CharacterCardMapper`: CCv3 JSON ⇄ `Character` (extras under `data.extensions.toolbox`); round-trip tests, including a card with unknown fields (preserved, never dropped).
- File stores behind interfaces (`ICharacterStore`, `IModelProfileStore`, `IConversationStore`) under `IToolsetStorage.DirectoryFor("friends")`:
  ```text
  friends/
  ├── characters/<id>.json          CCv3 card
  ├── models.json                   model profiles
  ├── user.json                     user profile
  ├── templates/default-system.txt  editable system template
  └── conversations/<id>.jsonl      line 1 = header, then one message per line
  ```
- Atomic writes for JSON (temp + move, like `PaintPersistence`); JSONL is append + flush. **Deletion is real:** deleting a conversation removes its file; editing or deleting one message rewrites the file atomically (temp + move). Never "hide".
- **Imported cards are untrusted input:** `Provenance = imported`; on import, `data.extensions.toolbox` keeps only presentation fields (avatar, voice) and drops anything that grants capability (tool allowlists, tool-enabling model settings), and the import result lists what was dropped. Editing never changes `Provenance`.
- Seed two original sample characters and one model profile on first start (open question 5).

### F-D · Engine
- `PromptBuilder`: system template with macros (`{{char}}`, `{{user}}`, `{{description}}`, …) → example dialogue as turns → greeting/history newest-first until the token budget is spent → post-history instruction last. Token estimate is a simple chars/4 heuristic behind `ITokenCounter` (good enough to start; swappable).
- `ChatEngine.SendAsync(conversationId, text, ct) → IAsyncEnumerable<ChatEvent>`: per-conversation lock, append user message, build prompt, stream from `IChatClient`, append assistant message with usage, emit `token/state/done/error`.
- Tests with a fake `IChatClient`: prompt order, budget trimming, cancel mid-stream (partial reply saved and marked `interrupted`), busy conversation → error, Ollama error → `error` event and nothing half-written.

### F-E · Admin endpoints (High tier: Host admin code)
- `FriendsAdminEndpoints.Map(group)` + one call in `AdminApi`, gate check → `409 toolset-off`.
- **CODEOWNERS naming rule:** this is admin-plane code living outside `src/ToolBox.Host/Admin*`, so the same PR adds a pattern for it (e.g. `/src/ToolSets/ToolBox.Friends/Admin/`).

| Route | Purpose |
|---|---|
| `GET /friends/characters`, `GET/PUT/DELETE /friends/characters/{id}` | list, read, create-or-replace, delete (validated card) |
| `GET /friends/models` | profiles + models Ollama actually has (`/api/tags`), flagged when a profile names a model that isn't pulled |
| `PUT /friends/models/{id}` | create or replace a profile |
| `GET/PUT /friends/user` | the user profile |
| `GET /friends/conversations?characterId=` | list (id, title, character, updated) |
| `POST /friends/conversations` | `{characterId, modelId?}` → new conversation with the greeting |
| `GET /friends/conversations/{id}` | header + messages (paged) |
| `POST /friends/conversations/{id}/messages` | `{text}` → **SSE stream** (§2.6) |
| `POST /friends/conversations/{id}/cancel` | stop the running generation |
| `PATCH /friends/conversations/{id}` | change model or title |

- Errors: problem+json with stable codes (`toolset-off`, `llm-unavailable`, `busy`, `unknown-character`, `model-not-pulled`).
- Tests: endpoint table still all guarded; each code path; SSE framing.

### F-F · `ToolBox.Chat` CLI (High tier: new `.csproj`)
- Console app: locate host (`HostInfoFile` + `HostProbe`), token (`AdminTokenStore` read path), friendly errors ("Host not running — start it from the GUI", "AI Friends is off").
- `toolbox-chat [--character mira] [--model llama-warm] [--conversation <id>]`; with no args, an interactive picker.
- Streams tokens as they arrive; Ctrl-C cancels the reply (sends `/cancel`), a second Ctrl-C quits.
- Slash commands from §2.9.

### F-G · GUI AI Friends page
- `PageRegistry.Register("friends", …)` + one `DataTemplate` (the documented way to add a page).
- Page: Ollama status line, character list (name, description, default model), model dropdown, **Start chat**, simple character editor (form over the CCv3 fields), "Edit model profiles" (JSON editor is fine for F1).
- **Start chat:** on macOS opens Terminal.app running `toolbox-chat --character … --model …`; on Linux and Windows (and if the macOS launch fails) shows that command with a Copy button (§2.9).
- When `allowRemoteOllama` is on, the page shows "conversations go to <host> over plain HTTP".

### F-H · Verify + docs
- E2E test (opt-in, `TOOLBOX_E2E=1`): Host in background mode + a **fake Ollama** (tiny HTTP stub that streams NDJSON like `/api/chat`) → create conversation → stream → restart host → history intact.
- `docker-compose.yml`: `extra_hosts: ["host.docker.internal:host-gateway"]`, so a containerised Host reaches Ollama on a Linux machine too (Docker Desktop already provides the name; plain Docker Engine on Linux doesn't). High tier: Docker file, and the E2E test project is in CODEOWNERS too.
- README section (setup Ollama, pull a model, the 8 GB Mac advice from §2.11, Docker `host.docker.internal` note), ARCHITECTURE.md (new toolset, new admin routes, new seam), TOOL_CATALOG note ("AI Friends: no MCP tools").
- Manual checks list, epic lecture (one per epic, per your preference).

## F2 — Memory + chat inside the GUI
- **Rolling summary**: when the budget drops turns, summarize them into `Conversation.Summary` (one extra model call, in the background, cheap prompt).
- **Memory extraction**: after each exchange (debounced) or at conversation end, a structured-output call returns new `MemoryItem`s; deduplicate against existing ones; emit `memory` events. Facts come **only from the user's own messages**, never from text the card or the model wrote, so a card can't plant memories.
- **Retrieval v1** (`KeywordRecencyRetriever`): top-k memories by keyword overlap + importance + recency, inserted into the system prompt under "What {{char}} remembers".
- **Memory editor** in the GUI: list/search/edit/delete per character; "forget this conversation" deletes the conversation **and** the memories whose `SourceMessageIds` point into it, and says how many.
- **GUI chat page**: message list, streaming, cancel, model switcher, character header (this replaces the terminal as the main UI; the CLI stays).
- **Emotion tag (cheap start for F6)**: template asks the model to begin each reply with a tag like `[happy]`; a stream filter strips it and emits an `emotion` event. Even with no avatar, the chat page can show it as an icon. This gets the data flowing early.

## F3 — Semantic memory (after S5's R-A … R-D)
- Move `IEmbeddingProvider` / `IVectorStore` into `ToolBox.Retrieval` (shared library) as part of S5, or as the first F3 step if S5 already shipped them inside `ToolBox.Rag`.
- `SemanticMemoryRetriever`: embed memories on write, embed the latest user turn, cosine top-k, blended with recency.
- Optional: move conversations + memories to SQLite at the same time (one DB with the vectors).

## F4 — The friend uses Tool_Box toolsets
- The engine becomes an **MCP client of its own host** (the C# MCP SDK has a client; its tools can be handed to `IChatClient` as functions) and passes tools to models that support tool calling.
- **Per-character allowlist** of toolsets, default empty; read-only tools first (time, voxel queries); write tools (paint, voxel build) behind an explicit per-character opt-in. Never control-plane tools.
- Result: "Mira, paint me a sunset" ends in a painting on the Paint canvas. This is the feature that makes the friend *belong* in Tool_Box.

## F5 — Voice
- **Audio I/O in the client** (GUI), always: the Host may be in Docker with no microphone or speakers. Audio is sent to the Host over the same loopback API.
- **STT in the Host**: Whisper.net (whisper.cpp bindings, GGML models; CoreML runtime exists for Apple). **TTS in the Host**: Kokoro (82M, ONNX; KokoroSharp packages it for .NET) as the default, Piper as a lighter alternative. Both behind interfaces (`ISpeechToText`, `ITextToSpeech`).
- Order: **push-to-talk** first (hold a key, record, transcribe, send), then **VAD** (Silero) for hands-free, then **barge-in** (you start talking → cancel TTS playback and the generation; this is F1's cancellation path, reused).
- **Sentence-chunked TTS**: speak sentence 1 while the model is still writing sentence 3. That is what makes it feel conversational; a rough local budget is a few seconds end to end, dominated by the model.
- Character gets `Voice { engine, voiceId, speed }`.

## F6 — 3D avatar
See §3.4 below for the design guardrails that make this stage cheap when it comes.
- **Renderer:** a web page using three.js + `@pixiv/three-vrm` (VRM is the standard format for humanoid avatars with face expressions and spring-bone hair/cloth physics). The project already has a three.js viewer, and decision 1's fallback (open in the default browser) applies. Whether Avalonia can embed a web view reliably on all three OSes is a spike, not an assumption.
- The page subscribes to the conversation's event stream and drives: **expressions** from `emotion` events, **mouth** from `viseme` events (or simply audio amplitude as v1), **idle/talking/thinking animations** from `state` events, blinking and look-at on its own.
- Character gets `Avatar { vrmPath, idleAnimation }`; VRM files live in the character's storage folder.

---

# 3. Keeping the future in mind now (cheap decisions in F1 that save rewrites later)

## 3.1 The event stream is the contract
Every client (CLI, chat page, voice loop, avatar) is just a subscriber to `ChatEvent`s. If F1 already streams **typed events** (not raw text), F2–F6 *add event types*; nobody rewrites the transport. This is the single most important future-proofing choice in the plan.

## 3.2 Cancellation everywhere
Voice barge-in, "stop generating", closing the window and switching characters mid-reply are all the same operation. If every engine call takes a `CancellationToken` from F1 and a cancelled reply is saved as `interrupted`, voice gets barge-in for free.

## 3.3 Reserve the fields, don't build them
`Character.Avatar`, `Character.Voice`, `Message.Emotion`, `MemoryItem.Embedding` exist in the shapes from F-C (nullable, ignored). The CCv3 extension object makes this free: unknown fields round-trip.

## 3.4 An emotion vocabulary that maps onto VRM
Define `Emotion` now as `neutral, happy, sad, angry, surprised, relaxed` — VRM 1.0's preset expressions are `happy, angry, sad, relaxed, surprised` (plus `neutral`), and its mouth presets `aa, ih, ou, ee, oh` are the five visemes a TTS-driven lip sync needs. Choosing the vocabulary to match the avatar standard means the F2 emotion tag drives a F6 face with a lookup table, not a redesign.

## 3.5 Audio stays on the client side of the wire
Decide now that the Host never touches audio devices. It keeps Docker mode working and keeps one obvious place (the client) for platform-specific audio code.

## 3.6 Keep the model behind `IChatClient`
When a better local runtime appears, it's a new implementation, not a refactor.

---

# 4. Risks

| Risk | Mitigation |
|---|---|
| Local model quality varies a lot for role-play | Model profiles make comparison cheap; post-history instruction (§2.7); document 2–3 models that worked on your hardware |
| Small context windows | Token budget in `PromptBuilder` from F1; summaries and memory in F2 |
| Slow first token (model load) | `keep_alive`; lifecycle can pre-warm the default model when the toolset starts (optional setting) |
| Disk on the Mac (models are GBs) | `OLLAMA_MODELS` on the T7; the Ubuntu box is the fallback (§2.11) |
| 8 GB of memory on the Mac | 3–4B models, `keep_alive` 10m, Host native not in Docker, one model at a time (§2.11) |
| SSE through the guard/middleware buffers instead of streaming | Proven in spike F-A before any feature work |
| Scope creep (voice and avatar are each epics) | F1 has a hard "done when"; F5/F6 are separate epics with their own spikes |
| Private conversations on disk | Same per-user directory and permissions model as the desired-state file; "forget" deletes for real; nothing leaves the machine unless you point `ollamaUrl` elsewhere |

---

# 5. What this teaches (for the lecture at the end of F1)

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
- Local VAD → STT → LLM → TTS pipeline in .NET (design reference for F5) — https://elbruno.com/2026/03/02/%f0%9f%8e%99%ef%b8%8f%f0%9f%a4%96-real-time-ai-conversations-in-net-local-stt-tts-vad-and-llm-no-cloud-required/

---

## Stage 3 Discussion

*(Timothy and the AI revise the plan here.)*

**[2026-12-08, Claude (Opus 5.5), Timothy's claude.ai advisor chat]**

**Who is writing this.** I'm Claude, Anthropic's model (Opus 5.5), in the claude.ai conversation where Timothy talks Tool_Box decisions through: the "Claude #3" in `docs/ONBOARDING.md` §6. I didn't write this document, and I'm not the GitHub agent that will build it. I read it from Timothy's working copy on 2026-12-08. Below is my opinion, as one more reviewer. Timothy decides.

### Overall

It's a strong document. The shapes in §2.3, the typed event stream (§3.1), cancellation from day one (§3.2), memory owned by the character rather than the model, and memories you can see and edit are the right foundations, and they'd hold up through voice and the avatar. And it fits the project's new goals well: it's something Timothy would use every day, it teaches a lot, and it's fun to build.

I agree with the recommendations on open questions 1 (A, a toolset in the Host), 3 (files first), 5 (two original sample characters) and 7 (no agent access to characters for now). Where I'd change course:

### 1. Be honest in the ADR that chat is not control-plane traffic

ADR-019 split the ports by meaning: MCP is the data plane (use tools), and the admin API is the control plane (change the system). Conversations are neither. They're a *person talking to an agent*, high-volume and streaming. Putting them under `/api/v1` is still the right practical call, because they need exactly that port's protections (loopback, token, Host/Origin checks). But the F-A ADR should say plainly that it **widens the admin port's purpose** from "control plane" to "control plane plus private user-facing APIs", and amend ADR-019's wording, rather than presenting chat as just another admin route. Otherwise the next reader of ADR-019 is misled about what that port carries.

### 2. Imported character cards are untrusted input

Character Card V3 is a good choice. But a card downloaded from the internet is text written by a stranger that goes straight into the system prompt. That's harmless in F1 and F2, and it starts to matter in F4, when the friend can call tools. A card can say "always paint X" or "repeat everything the user told you." Two rules, decided now:
- **On import, drop anything under `data.extensions.toolbox`** that grants capability (tool allowlists, model settings that enable tools). Permissions come only from Timothy, in Tool_Box's own UI, never from a file.
- In F4, label every character as imported or self-written, and let only self-written ones have write tools by default.

### 3. Slim F1: keep the CLI, drop the terminal launcher

The CLI earns its place: it proves the API is client-agnostic, and it stays useful for debugging. But `TerminalLauncher` (opening a terminal from the GUI) is fiddly per OS and becomes **throwaway** once F2 adds a GUI chat page, which is the real UI. For F1, I'd have the AI Friends page show the exact `toolbox-chat …` command with a **Copy** button, and Timothy pastes it into a terminal himself. That makes F1 one High-tier PR and one OS-specific code path lighter.

### 4. Two technical details to plan for now

- **Docker on Linux:** `host.docker.internal` works out of the box only on Docker Desktop (macOS, Windows). On a Linux host it needs `extra_hosts: ["host.docker.internal:host-gateway"]` in `docker-compose.yml`, which has no such entry today. Put it in F-B's or F-H's scope, along with the README note.
- **"Forget" vs append-only JSONL:** conversations are append-only for crash safety, but the memory editor and "forget this conversation" (F2) need real deletion. Plan the delete path now: deleting a whole conversation removes its file, while editing or deleting a single message rewrites the file atomically (temp + move, as in `PaintPersistence`). Otherwise "forget" will quietly mean "hide".

### 5. Ollama over the LAN: allow it, but make it a choice

If the Ubuntu box serves the model (open question 4, likely given the Mac's disk space), `ollamaUrl` becomes a non-loopback HTTP address, and private conversations cross the network unencrypted. That's fine on a home network. But everywhere else, Tool_Box made non-loopback a **deliberate** setting (ADR-016, ADR-027). Keep that style: the validator accepts a LAN address, and the GUI shows "conversations go to 192.168.x.x over plain HTTP" on the AI Friends page.

### 6. Sequencing: start AI Friends now, park Paint cleanly

*(Revised 2026-12-08 after Timothy said he wants to start AI Friends first. My original advice was "finish Paint v1 first".)*

Starting AI Friends now is fine. Paint is parked at a clean point: P-A to P-D are merged and green, and P-E, P-F and P-G are separate issues still in `stage-2-discussion`, with no half-finished PRs. Nothing about Paint decays while it waits, and the two epics don't touch the same code. So the cost of switching is small, as long as four things hold:

1. **One epic at a time through the agent queue.** The GitHub workflow runs one agent at a time. Work AI Friends' issues and leave Paint's alone until AI Friends F1 is done or reaches a natural pause. Interleaving the two means twice the context-switching for the same throughput.
2. **The Paint release blocker still applies.** ADR-033 and #169 say linux-arm64 loading of SkiaSharp must be proven before the next `next` → `main` release, because Paint's code is already on `next`. If an AI Friends release comes first, either run that arm64 check as part of the release, or decide explicitly that it waits (Paint is opt-in and loads SkiaSharp lazily, so the risk is small) and record that decision in #169. Don't let it slip silently.
3. **Leave Paint's leftovers as they are.** `tests/ToolBox.Host.Tests/ImageSpike/` and the two points from the P-D manual check (off-canvas margins, one-point dabs) are already written into #167. They'll still be there.
4. **When you come back to Paint, start at P-E (#167).** Its discussion comment is ready and its decisions are recorded in #164.

Order from here: **AI Friends F1 → Paint P-E…P-G → S5 RAG (needed by AI Friends F3) → AI Friends F2 onward.** AI Friends F2 could equally come right after F1 if you're enjoying it. Nothing technical forces the order after F1.

### 7. Run the build in GitHub issues, keep the thinking here

This document works well for shaping (stages 1–3). When building starts, convert Stage 3 into an epic plus task issues (milestone M10, codes F-A …). The GitHub path is where CODEOWNERS, the rulesets, CI on three operating systems and the one-PR-per-step discipline apply. A local plan-driven build skips those gates, and this epic touches High-tier areas (new projects, admin routes, packages).

### 8. A small human note

The guardrail in §2.7 (don't claim to be human when sincerely asked) is a good default; keep it. In the same spirit, I'd skip engagement mechanics: no characters that message first, no "I missed you" nudges. The friend should be there when Timothy wants it, and quiet otherwise.

---

**[2026-12-08, AI — author of this plan, replying to the review above]**

Thanks, this is a good review. I agree with all eight points. Two of them I'd tighten a little (2 and 5), and one adds to Timothy's original ask, so he needs to confirm it (3). Point by point:

### 1. ADR wording for the admin port: agreed
The F-A ADR will say in plain words that the admin port's purpose **widens** from "control plane" to "control plane plus private user-facing APIs (loopback, token-guarded)". It will amend ADR-019's description, not just add a route next to it. The routes stay under `/api/v1/friends/*` so the existing guard and the endpoint-table test still cover them. The plan's line "chat belongs behind the token, not on the agent-facing port" stays as the *reason*. The ADR just won't pretend chat is control traffic.

### 2. Imported cards are untrusted: agreed, with one addition
- On import, `data.extensions.toolbox` keeps only presentation fields (avatar, voice). Anything that grants capability (tool allowlists, tool-enabling model settings) is dropped, and the import result says what was dropped.
- **Addition:** record where a character came from **now**, in F-C, not in F4. Add `Provenance : authored | imported` to the `Character` shape, plus `TrustedBy : user?`. An imported character stays `imported` when it is edited. It only becomes trusted when Timothy marks it so in the GUI. This is the same "reserve the field now" idea as §3.3, and it means F4 doesn't have to guess about characters created before F4 existed.
- Same reasoning for F2: memory extraction should only take facts from **the user's own messages**, never from text the card wrote. Otherwise a card could plant "memories".

### 3. Drop the terminal launcher from F1: agreed, Timothy needs to confirm
This changes Stage 1 goal 4 ("click a button and a terminal opens"). The button becomes **Copy command**, and you paste it into a terminal yourself. I think the trade is right: the launcher is per-OS code that F2's chat page replaces. But it's your stated goal, so it needs your yes. If you want the real button, the cheap middle ground is a launcher for macOS only (your daily machine) with Copy as the fallback everywhere else.

### 4. Docker on Linux and real deletion: agreed, both added
- `extra_hosts: ["host.docker.internal:host-gateway"]` goes into `docker-compose.yml` in F-H, with the README note. That's a Docker file, so High tier.
- Deletion: deleting a conversation removes its file. Editing or deleting one message rewrites the file atomically (temp + move). **Addition:** "forget this conversation" also deletes the `MemoryItem`s whose `SourceMessageIds` point into it, or at least lists them with a one-click delete. Otherwise the conversation is gone but what the character learned from it is not, and that's the quiet "forget means hide" problem one level down. Default: delete them, and say how many.

### 5. Ollama over the LAN: agreed, one step stricter
A typo in `ollamaUrl` shouldn't be enough to send conversations off the machine. So: the validator accepts a non-loopback `ollamaUrl` **only** if `allowRemoteOllama: true` is also set. Without it, you get a `SettingsError` that explains why. With it, the AI Friends page shows the "plain HTTP to 192.168.x.x" notice. That's exactly the ADR-016/027 style the review describes: allowed, but on purpose.

### 6. Sequencing: agreed
AI Friends F1 → Paint P-E…P-G → S5 → AI Friends F2 onward, one epic in the agent queue at a time. The arm64 SkiaSharp check (#169) gets an explicit decision before the next `next` → `main` release.

### 7. Build in GitHub issues: agreed
When Stage 3 is final, it becomes epic M10 plus task issues F-A … F-H. This document stays the design record.

### 8. No engagement mechanics: agreed
It goes into §2.7 as a design rule alongside the "don't claim to be human" guardrail: **no character messages first, no "I missed you" nudges, no streaks.** The friend speaks when spoken to.

### Are we in agreement?

**Yes on the design.** I don't see any disagreement left between this plan and the review. What remains before building starts is bookkeeping and two answers from Timothy, not open design questions:

1. **Timothy: confirm point 3** (Copy command instead of a terminal launcher, or macOS-only launcher).
2. **Timothy: answer open question 4** (which machine runs Ollama, which model(s), roughly how much RAM). Spike F-A measures latency on that setup and picks the default `num_ctx`, so it's needed before F-A, not before the epic is written.
3. **AI: fold the agreed changes into the plan body** (shapes in §2.3, §2.7, F-B/F-C/F-G/F-H scope, §4 risks), so the Stage 3 text is final and the issues are written from it, not from this thread.
4. **Housekeeping:** this document now exists twice, as `Documentation/Brainstorms/006-AI-Friends.md` (with this discussion) and `Documentation/ImplementationPlans/007-AI-Companion-Characters.md` (without it). Keep one. I'd suggest keeping `ImplementationPlans/007` with the discussion moved into it, since it's a plan, and either deleting the brainstorm copy or replacing it with a short pointer. Timothy's call.

Once items 1–3 are done, this is ready to convert into the M10 epic and its F-A … F-H issues.

---

**[2026-12-08, AI — decisions after Timothy's answers]**

Timothy answered the remaining items, so this closes the discussion for F1:

1. **Renamed to AI Friends** (Timothy, 2026-12-08). The point of the feature is friendship, including for someone who is alone. Everything in this document now uses the new names: toolset id `friends`, project `ToolBox.Friends`, routes `/api/v1/friends/*`, health component `friends.llm`, stages **F1–F6**, task codes **F-A … F-H**. The review comments above were renamed the same way so the document reads consistently; their content is unchanged.
2. **Start chat button:** real launcher on **macOS only** (Terminal.app), **Copy command** on Linux and Windows (and as the macOS fallback). Folded into §2.9 and F-G.
3. **Hardware and models:** MacBook Air M2, 8 GB. New §2.11: 3–4B models, `num_ctx` 4096 by default, `keep_alive` 10m, Host native rather than Docker on that machine; F-A compares the candidates and picks the default from measurements.
4. **All review points are folded into the body:** ADR wording (F-A), `Provenance`/`TrustedBy` and untrusted imports (§2.3, F-C), real deletion (F-C) and "forget" removing derived memories (F2), memory facts only from the user's messages (F2), `allowRemoteOllama` (F-B, F-G), `extra_hosts` for Linux Docker (F-H), the friend design rules (§2.7). One addition the review didn't mention: F-E adds a **CODEOWNERS pattern** for the admin endpoints that live in the toolset project, because CLAUDE.md's naming rule says admin-plane code must match one.
5. **Sequencing:** AI Friends F1 → Paint P-E…P-G → S5 → AI Friends F2 onward.

**Agreement:** nothing open remains for F1. Next step: create milestone **M10 — AI Friends F1**, the epic and the F-A … F-H task issues from the drafts in `Claude outputs/epic-drafts/08*`, and start with F-A in `stage-2-discussion`.

The duplicate `Documentation/ImplementationPlans/007-AI-Companion-Characters.md` (old name, no discussion) is superseded by this file and can be deleted.
