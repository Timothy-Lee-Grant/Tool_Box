Part of epic #EPIC_NUMBER (milestone M10 — AI Friends F1). Design: [`Documentation/Brainstorms/006-AI-Friends.md`](https://github.com/Timothy-Lee-Grant/Tool_Box/blob/next/Documentation/Brainstorms/006-AI-Friends.md).

### Goal (Stage 1)

Give AI Friends a page in the desktop app: see whether Ollama is up, pick a character and a model, edit characters, and start a chat with one click.

### Scope

- `PageRegistry.Register("friends", …)` + one `DataTemplate` (the documented way to add a page).
- The page: Ollama status line; character list (name, description, default model); model dropdown; a simple character editor (form over the Character Card fields, showing `Provenance`); model profiles via a JSON editor.
- **Start chat:** on **macOS** opens Terminal.app running `toolbox-chat --character … --model …`; on **Linux and Windows**, and if the macOS launch fails, shows the exact command with a **Copy** button.
- When `allowRemoteOllama` is on, the page shows "conversations go to <host> over plain HTTP".

### Risk tier

**High**: by path this is Low (Desktop code), but it launches an external process, which CLAUDE.md says to flag. Treat it as High so Timothy reviews the launcher.

### Depends on / unblocks

**Depends on:** F-E, F-F. **Unblocks:** F-H.

### Acceptance criteria

- [ ] Headless UI tests: the page lists characters from a fake admin client, and the editor saves through it
- [ ] The macOS launcher builds a command with no shell interpolation of user data (character and model ids are validated)
- [ ] Linux/Windows show the command with a working Copy button
- [ ] Manual check written out for the macOS button
- [ ] CI is green

### Context

- Plan: §2.9 (launcher decision), F-G section, review points 3 and 5
- `src/ToolBox.Desktop/Pages/PageRegistry.cs`, `GenericToolsetPageViewModel`

### Out of scope

- No chat page inside the GUI (that's F2). No launchers for Linux or Windows terminals.

### How far may the agent go without checking in?

Discuss only — no plan, no code

### Learning

- [ ] Write a lecture in Documentation/Learning when this is done

One lecture for the whole epic when #EPIC_NUMBER closes, not per task.
