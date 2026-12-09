Part of epic #EPIC_NUMBER (milestone M10 — AI Friends F1). Design: [`Documentation/Brainstorms/006-AI-Friends.md`](https://github.com/Timothy-Lee-Grant/Tool_Box/blob/next/Documentation/Brainstorms/006-AI-Friends.md).

### Goal (Stage 1)

Create the AI Friends toolset as a normal catalog entry, so it shows up in the GUI with a working on/off switch and validated settings, and reports whether Ollama is reachable. No chat yet.

### Scope

- New project `src/ToolSets/ToolBox.Friends` + test project, added to the solution; one `AddFriendsToolset()` registration and one line in `ToolBoxCatalog`. Id `friends`, name "AI Friends", **off by default**.
- `FriendsSettings` + `Validate` (ADR-032), read per call through `IToolsetSettingsSource` (ADR-033): `ollamaUrl` (absolute http(s); a non-loopback host is an error unless `allowRemoteOllama: true`), `allowRemoteOllama`, `defaultModelId`, `keepAlive` (default `10m`), `requestTimeoutSeconds` and `maxHistoryTokens` with code ceilings.
- `FriendsLifecycle` (`IToolsetLifecycle`): creates nothing eagerly (storage dir lazily, ADR-034); probes Ollama (`GET /api/tags`, 2 s timeout) and sets `friends.llm` in `ComponentStatusRegistry` to `ok` or `unavailable: …`; removes it on stop. Ollama being down never fails the toolset.
- `docs/ARCHITECTURE.md` updated (new toolset).

### Risk tier

**High**: adds a `.csproj` and package references.

### Depends on / unblocks

**Depends on:** F-A (packages and ADR). **Unblocks:** F-C, F-E.

### Acceptance criteria

- [ ] "AI Friends" appears in `GET /api/v1/toolsets` and the GUI home page, and toggles at runtime
- [ ] Invalid settings are rejected with a clear message, including a LAN `ollamaUrl` without `allowRemoteOllama`
- [ ] With Ollama stopped, the toolset turns on and `/status` shows `friends.llm` as `unavailable: …`; with Ollama running it shows `ok`
- [ ] Layer-0 architecture tests still pass (Core references no toolset)
- [ ] `docs/ARCHITECTURE.md` updated
- [ ] CI is green

### Context

- Plan: §2.2, §2.4, §2.6 ("Ollama down is degraded"), §2.11, review point 5
- ADR-005, ADR-018, ADR-032, ADR-033, ADR-034; `ToolBox.Paint` skeleton (#165) as the pattern

### Out of scope

- No characters, conversations or chat (F-C, F-D), no admin routes (F-E), no MCP tools at all.

### How far may the agent go without checking in?

Discuss only — no plan, no code

### Learning

- [ ] Write a lecture in Documentation/Learning when this is done

One lecture for the whole epic when #EPIC_NUMBER closes, not per task.
