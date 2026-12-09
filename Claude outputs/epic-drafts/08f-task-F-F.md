Part of epic #EPIC_NUMBER (milestone M10 — AI Friends F1). Design: [`Documentation/Brainstorms/006-AI-Friends.md`](https://github.com/Timothy-Lee-Grant/Tool_Box/blob/next/Documentation/Brainstorms/006-AI-Friends.md).

### Goal (Stage 1)

A small terminal app to chat with an AI friend. It's the first client of the new routes, which proves they work for any client, and it stays useful for debugging later.

### Scope

- New console project `src/ToolBox.Chat` (command `toolbox-chat`), referencing `ToolBox.Core` only: finds the host through `host.json` + `HostProbe`, reads the admin token, gives friendly errors ("host not running: start it from the GUI", "AI Friends is off").
- `toolbox-chat [--character <id>] [--model <id>] [--conversation <id>]`; with no arguments, an interactive picker.
- Streams the reply as it arrives. Ctrl-C cancels the reply (calls `/cancel`); a second Ctrl-C quits.
- Slash commands: `/new`, `/model <id>`, `/character <id>`, `/history`, `/quit`.
- README section on running it.

### Risk tier

**High**: adds a `.csproj`.

### Depends on / unblocks

**Depends on:** F-E. **Unblocks:** F-G (the button runs it), F-H.

### Acceptance criteria

- [ ] Tests for argument parsing and the event-stream reader (against a fake server)
- [ ] Manual check written out: start the host, turn AI Friends on, run `toolbox-chat`, chat, cancel with Ctrl-C, restart the host, see the history
- [ ] A layer test keeps `ToolBox.Chat` free of references to Host, Desktop and toolsets
- [ ] README updated
- [ ] CI is green

### Context

- Plan: §2.9; `ToolBox.Core/Instance` (`HostInfoFile`, `HostProbe`), `ToolBox.Core/Admin` (`AdminTokenStore`)

### Out of scope

- No GUI. No packaging or installers. No voice.

### How far may the agent go without checking in?

Discuss only — no plan, no code

### Learning

- [ ] Write a lecture in Documentation/Learning when this is done

One lecture for the whole epic when #EPIC_NUMBER closes, not per task.
