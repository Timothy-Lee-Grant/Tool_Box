### Outcome

You can talk with **AI Friends**: characters with their own personality, running on a **local model** through Ollama, with no time or message limits. A new **AI Friends** toolset (`src/ToolSets/ToolBox.Friends`, id `friends`, off by default) holds characters, model profiles and conversations on your machine. You switch it on in the GUI, pick a character and a model on its page, click **Start chat** (macOS opens Terminal; Linux and Windows show the command to copy), and chat in a terminal with streaming replies. Conversations survive a host restart. The same character can run on different models.

This is stage **F1** (text chat). It exposes **no MCP tools**: its front door is new token-guarded routes on the admin API (`/api/v1/friends/*`), used by a new terminal client, `ToolBox.Chat`.

Full design, the reviewed decisions and the later stages: [`Documentation/Brainstorms/006-AI-Friends.md`](https://github.com/Timothy-Lee-Grant/Tool_Box/blob/next/Documentation/Brainstorms/006-AI-Friends.md). Later stages stay there as future epics, not created yet: **F2** memory and a chat page in the GUI, **F3** semantic memory (needs S5's retrieval pieces), **F4** friends that can use Tool_Box toolsets, **F5** voice, **F6** a 3D avatar.

### Tasks

- [ ] #185 F-A: Spike + ADR: streaming chat from the Host to Ollama through `IChatClient`, SSE through the admin guard, model measurements on the 8 GB Mac
- [ ] #186 F-B: `ToolBox.Friends` skeleton: project, catalog entry, settings with validation, lifecycle that reports Ollama's health
- [ ] #187 F-C: Domain and file stores: characters (Character Card V3), model profiles, user profile, conversations; untrusted imports; real deletion
- [ ] #188 F-D: Chat engine: prompt builder with a token budget, streaming turn loop, cancellation
- [ ] #189 F-E: Admin API routes `/api/v1/friends/*` with SSE streaming
- [ ] #190 F-F: `ToolBox.Chat` terminal client
- [ ] #191 F-G: GUI AI Friends page with Start chat (macOS launcher, Copy elsewhere)
- [ ] #192 F-H: End-to-end check with a fake Ollama, Docker `extra_hosts`, README and docs

### Constraints / decisions that apply to every task in this epic

- **Fully local.** The model runs in Ollama on your machine. A non-loopback `ollamaUrl` is refused unless `allowRemoteOllama: true` is set, and the GUI then says conversations go over plain HTTP.
- **AI Friends is a toolset in the Host** (plan §2.2): catalog entry, toggle, settings (ADR-032/033), storage (ADR-034), lifecycle. Off by default.
- **No MCP tools in F1.** Agents can't reach characters or conversations (epic #23 decision 7 spirit). The front door is `/api/v1/friends/*`, mapped by the Host from the toolset, behind the existing admin guard. The F-A ADR says plainly that this **widens** the admin port from "control plane" to "control plane plus private user-facing APIs" and amends ADR-019's wording.
- **The model sits behind `IChatClient`** (Microsoft.Extensions.AI). Tests use a fake client; CI never needs a model.
- **The chat stream is typed events** (`token`, `state`, `done`, `error`; later `emotion`, `memory`, `audio`, `viseme`), not raw text (plan §2.6, §3.1).
- **Cancellation everywhere.** Every engine call takes a `CancellationToken`; a cancelled reply is saved as `interrupted`.
- **Memory belongs to the character, not the model.** Each message records which model wrote it.
- **Characters are Character Card V3 JSON.** Imported cards are untrusted: `Provenance = imported`, capability-granting fields under `data.extensions.toolbox` are dropped on import. Reserved fields (`Avatar`, `Voice`, `Emotion`, `Embedding`) exist but are unused.
- **Deletion is real.** Deleting a conversation removes its file; editing a message rewrites it atomically.
- **Friend design rules** (plan §2.7): honest about being an AI when sincerely asked; no engagement mechanics (no first messages, nudges or streaks); encourages the user's real-world relationships.
- **Target machine: MacBook Air M2, 8 GB** (plan §2.11): 3–4B models, `num_ctx` 4096 by default, `keep_alive` 10m, Host native rather than in Docker on that machine.
- **Sequencing:** Paint v1 (#162) is parked at P-E; work this epic's issues one at a time. The linux-arm64 SkiaSharp check (#169) still needs an explicit decision before the next `next` → `main` release.
- New `.csproj` and package references, admin code, Docker files and E2E tests are High tier (CODEOWNERS): Timothy reviews.
- One lecture for the whole epic when it closes, not per task.
