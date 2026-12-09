Part of epic #EPIC_NUMBER (milestone M10 — AI Friends F1). Design: [`Documentation/Brainstorms/006-AI-Friends.md`](https://github.com/Timothy-Lee-Grant/Tool_Box/blob/next/Documentation/Brainstorms/006-AI-Friends.md).

### Goal (Stage 1)

Give AI Friends its data: the shapes from the plan (§2.3) and file-based stores under the toolset's storage folder, so characters, model profiles and conversations persist. Characters use the Character Card V3 format so they can be shared with other tools.

### Scope

- Records: `Character` (incl. `Provenance : authored | imported`, `TrustedBy`), `ModelProfile`, `UserProfile`, `Conversation`, `Message` (records which model wrote it). `MemoryItem` and the reserved fields (`Avatar`, `Voice`, `Emotion`, `Embedding`) defined but unused.
- `CharacterCardMapper`: Character Card V3 JSON ⇄ `Character`; Tool_Box fields under `data.extensions.toolbox`; unknown fields round-trip.
- **Imported cards are untrusted:** import sets `Provenance = imported`, keeps only presentation fields under `data.extensions.toolbox` and drops anything that grants capability, and reports what was dropped. Editing never changes `Provenance`.
- Stores behind interfaces (`ICharacterStore`, `IModelProfileStore`, `IConversationStore`, user profile) in `IToolsetStorage.DirectoryFor("friends")`: `characters/<id>.json`, `models.json`, `user.json`, `templates/default-system.txt`, `conversations/<id>.jsonl`.
- JSON writes are atomic (temp + move, like `PaintPersistence`); JSONL is append + flush. **Deletion is real:** deleting a conversation removes its file; editing or deleting one message rewrites the file atomically.
- Seed two **original** sample characters and model profiles for the plan's §2.11 models on first start. The default system template includes the friend design rules (plan §2.7).

### Risk tier

**Low**: toolset code and tests only. (If it ends up touching a `.csproj`, that makes it High.)

### Depends on / unblocks

**Depends on:** F-B. **Unblocks:** F-D, F-E.

### Acceptance criteria

- [ ] Round-trip tests: a Character Card V3 file with unknown fields comes back unchanged
- [ ] Import test: capability-granting fields are dropped and reported; `Provenance` stays `imported` after an edit
- [ ] A conversation survives a restart of the store; deleting it removes the file; deleting one message leaves a valid file
- [ ] A crash mid-append loses at most the last line (test with a truncated file)
- [ ] Sample characters and profiles appear on first start and not again after being deleted
- [ ] CI is green

### Context

- Plan: §2.3 (shapes), §2.7 (design rules), F-C section, review points 2 and 4
- Character Card V3 spec: https://github.com/kwaroran/character-card-spec-v3 ; ADR-034

### Out of scope

- No prompt building or model calls (F-D), no routes (F-E), no memory extraction (F2), no SQLite (F3).

### How far may the agent go without checking in?

Discuss only — no plan, no code

### Learning

- [ ] Write a lecture in Documentation/Learning when this is done

One lecture for the whole epic when #EPIC_NUMBER closes, not per task.
