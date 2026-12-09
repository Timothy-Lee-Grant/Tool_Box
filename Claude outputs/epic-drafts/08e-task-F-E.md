Part of epic #EPIC_NUMBER (milestone M10 — AI Friends F1). Design: [`Documentation/Brainstorms/006-AI-Friends.md`](https://github.com/Timothy-Lee-Grant/Tool_Box/blob/next/Documentation/Brainstorms/006-AI-Friends.md).

### Goal (Stage 1)

Open AI Friends' front door: token-guarded admin routes for characters, model profiles, the user profile and conversations, with replies streamed as server-sent events. Any client (the terminal client now, a GUI chat page later) uses the same routes.

### Scope

- `FriendsAdminEndpoints.Map(group)` in the toolset, called once from `AdminApi.MapAdminApi()`; every route checks the gate first (`409 toolset-off`).
- Routes from plan F-E: characters (list/get/put/delete, import), models (profiles + what Ollama actually has, flagging unpulled models), user profile, conversations (list/create/get/patch), `POST …/messages` as an **SSE stream**, `POST …/cancel`.
- Errors are problem+json with stable codes (`toolset-off`, `llm-unavailable`, `busy`, `unknown-character`, `model-not-pulled`), ADR-020 style.
- **CODEOWNERS naming rule:** the endpoint code is admin-plane code outside `src/ToolBox.Host/Admin*`, so this PR adds a CODEOWNERS pattern for it (e.g. `/src/ToolSets/ToolBox.Friends/Admin/`).
- `docs/ARCHITECTURE.md` (admin route table) and README updated.

### Risk tier

**High**: admin code in the Host, a new admin surface, and a CODEOWNERS change.

### Depends on / unblocks

**Depends on:** F-D. **Unblocks:** F-F, F-G.

### Acceptance criteria

- [ ] The existing endpoint-table test still shows every `/api/v1` route behind the guard, including the new ones
- [ ] Each route works with the token and gets 401 without it; toolset off gives `409 toolset-off`
- [ ] The messages route streams events per token (test reads several events before `done`); closing the connection cancels the model call
- [ ] CODEOWNERS covers the new endpoint code
- [ ] ARCHITECTURE.md and README updated
- [ ] CI is green

### Context

- Plan: §2.4, §2.6, F-E route table; the F-A ADR
- ADR-019, ADR-020, ADR-021; `AdminApi.cs`, `AdminGuardMiddleware.cs`

### Out of scope

- No changes to guard behaviour or middleware order. No MCP tools. No GUI.

### How far may the agent go without checking in?

Discuss only — no plan, no code

### Learning

- [ ] Write a lecture in Documentation/Learning when this is done

One lecture for the whole epic when #EPIC_NUMBER closes, not per task.
