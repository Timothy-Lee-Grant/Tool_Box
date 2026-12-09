Part of epic #EPIC_NUMBER (milestone M10 — AI Friends F1). Design: [`Documentation/Brainstorms/006-AI-Friends.md`](https://github.com/Timothy-Lee-Grant/Tool_Box/blob/next/Documentation/Brainstorms/006-AI-Friends.md).

### Goal (Stage 1)

Answer the risky questions before any AI Friends feature code exists, so the rest of the epic builds on measured facts:

1. Can the Host stream a chat reply from a local Ollama through Microsoft.Extensions.AI's `IChatClient` (with an Ollama implementation such as OllamaSharp), and cancel it mid-stream?
2. Does a server-sent events (SSE) response pass through `PlaneSeparationMiddleware` and `AdminGuardMiddleware` unchanged and arrive token by token, not buffered?
3. Which small model should be the default on Timothy's MacBook Air M2 with 8 GB?

Then write the ADR that the rest of the epic follows.

### Scope

- A spike test (in the style of the #173 image spike, e.g. under `tests/ToolBox.Host.Tests/`) proving streaming + cancel against a fake `IChatClient` / fake Ollama HTTP stub, and an SSE endpoint on a test admin group that flushes per event through both middlewares.
- A manual measurement on the Mac (the agent can't run it; write the commands as a manual check): first-token latency and words per second, warm vs. cold, for `llama3.2:3b`, `qwen3.5:4b` (or `qwen3:4b`, thinking off) and `gemma3:4b`, at `num_ctx` 4096 and 8192, with `ollama ps` showing 100% GPU.
- New ADR covering: AI Friends is a toolset with admin-plane routes and no MCP tools; toolset-owned admin endpoints are mapped explicitly by the Host (Core stays ASP.NET-free); `IChatClient` is the model seam; the admin port's purpose **widens** to "control plane plus private user-facing APIs (loopback, token-guarded)", amending ADR-019's description.
- Discussion first: propose the package choices and versions before adding them.

### Risk tier

**High**: adds package references (and possibly a spike project or test file in a High-tier test area) and appends to `docs/DECISIONS.md`.

### Depends on / unblocks

**Depends on:** S2 (done). **Unblocks:** F-B, F-D, F-E.

### Acceptance criteria

- [ ] A test shows a streamed reply arriving as several events and a cancelled stream stopping the model call
- [ ] A test shows an SSE response through both admin middlewares arrives per event (not buffered) and still requires the token
- [ ] The new ADR is in `docs/DECISIONS.md` and states the admin-port widening and the ADR-019 amendment
- [ ] Manual-check commands for the Mac measurements are written out (zsh copy-paste safe) with what to record
- [ ] CI is green

### Context

- Plan: §2.4 (the new seam), §2.5 (`IChatClient`), §2.6 (SSE event vocabulary), §2.11 (hardware and models), review point 1
- ADR-019 (two planes), ADR-020 (problem+json), ADR-021 (guards), the #173 spike as the pattern

### Out of scope

- No `ToolBox.Friends` project yet (F-B), no real `/api/v1/friends` routes (F-E), no GUI.
- No changes to the guard middlewares themselves. If SSE doesn't pass through unchanged, stop and report: that's a decision for Timothy.

### How far may the agent go without checking in?

Discuss only — no plan, no code

### Learning

- [ ] Write a lecture in Documentation/Learning when this is done

One lecture for the whole epic when #EPIC_NUMBER closes, not per task.
