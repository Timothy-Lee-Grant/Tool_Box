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
