Part of epic #EPIC_NUMBER (milestone M10 — AI Friends F1). Design: [`Documentation/Brainstorms/006-AI-Friends.md`](https://github.com/Timothy-Lee-Grant/Tool_Box/blob/next/Documentation/Brainstorms/006-AI-Friends.md).

### Goal (Stage 1)

Prove AI Friends works end to end the way a person uses it, make the Docker setup reach Ollama on Linux too, and finish the docs, so F1 can be released.

### Scope

- Opt-in E2E test (`TOOLBOX_E2E=1`): Host in background mode + a **fake Ollama** (a tiny HTTP stub that streams NDJSON like `/api/chat`) → turn AI Friends on → create a conversation → stream a reply → restart the host → history intact.
- `docker-compose.yml`: `extra_hosts: ["host.docker.internal:host-gateway"]` so a containerised Host reaches Ollama on plain Docker Engine on Linux.
- README: setting up Ollama, pulling a model, `OLLAMA_MODELS` on an external drive, the 8 GB Mac advice (plan §2.11), the Docker note. `docs/ARCHITECTURE.md` and `docs/TOOL_CATALOG.md` ("AI Friends: no MCP tools") updated.
- Manual checks list for the release digest.

### Risk tier

**High**: E2E test project and `docker-compose.yml` are in CODEOWNERS.

### Depends on / unblocks

**Depends on:** F-A … F-G. **Unblocks:** the F1 release; F2.

### Acceptance criteria

- [ ] The E2E test passes locally with `TOOLBOX_E2E=1` and is skipped otherwise
- [ ] The Docker smoke test still passes with the `extra_hosts` entry
- [ ] README, ARCHITECTURE.md and TOOL_CATALOG.md updated
- [ ] Manual checks written out (zsh copy-paste safe)
- [ ] CI is green

### Context

- Plan: F-H section, §2.11, review point 4; `tests/ToolBox.E2E.Tests` (#113 pattern), ADR-025

### Out of scope

- No new features. The epic lecture is written when the epic closes, through its own request.

### How far may the agent go without checking in?

Discuss only — no plan, no code

### Learning

- [ ] Write a lecture in Documentation/Learning when this is done

One lecture for the whole epic when #EPIC_NUMBER closes, not per task.
