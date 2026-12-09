Part of epic #EPIC_NUMBER (milestone M10 — AI Friends F1). Design: [`Documentation/Brainstorms/006-AI-Friends.md`](https://github.com/Timothy-Lee-Grant/Tool_Box/blob/next/Documentation/Brainstorms/006-AI-Friends.md).

### Goal (Stage 1)

The heart of AI Friends: turn a character, a model profile and a conversation into a streamed reply, saved safely, and cancellable at any moment.

### Scope

- `PromptBuilder`: system template with macros (`{{char}}`, `{{user}}`, …) → example dialogue as turns → greeting and history, newest first, until the token budget is spent → post-history instruction last. Token counting behind `ITokenCounter` (a chars/4 estimate is fine).
- `ChatEngine.SendAsync(conversationId, text, ct)` → `IAsyncEnumerable<ChatEvent>`: per-conversation lock, append the user message, build the prompt, stream through `IChatClient` with the profile's options (`num_ctx`, `keep_alive`, thinking off), append the reply with usage, emit `token` / `state` / `done` / `error`.
- Event types are defined for the whole vocabulary in plan §2.6, even though F1 emits only the first four.

### Risk tier

**Low**: toolset code and tests.

### Depends on / unblocks

**Depends on:** F-C (and F-A's client choice). **Unblocks:** F-E.

### Acceptance criteria

- [ ] Tests with a fake `IChatClient`: prompt order (system, examples, history, post-history last) and budget trimming drop the oldest turns first
- [ ] Cancelling mid-stream saves the partial reply marked `interrupted` and stops the model call
- [ ] A second send on a busy conversation fails with a clear error; a model error emits `error` and leaves nothing half-written
- [ ] Switching the conversation's model is reflected in each message's `ModelId`
- [ ] CI is green

### Context

- Plan: §2.6 (flow, rules, event table), §2.7 (why the post-history instruction matters), §3.1–3.2

### Out of scope

- No HTTP routes (F-E), no summaries or memory (F2), no tool calling (F4).

### How far may the agent go without checking in?

Discuss only — no plan, no code

### Learning

- [ ] Write a lecture in Documentation/Learning when this is done

One lecture for the whole epic when #EPIC_NUMBER closes, not per task.
