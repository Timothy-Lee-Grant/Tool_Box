# Onboarding: Tool_Box from zero

**What this is:** one place to read when you join the project, or come back to it after a while. It explains what Tool_Box is, how it's built, how work flows through GitHub and AI agents, and what all the shorthand means (S1, M4, P-E, ADR-031, stage-3-plan, ...).

**What this is not:** a source of truth. Nothing in the project reads or depends on this file, and no agent should follow it as a rule. Every section links to the place that *is* authoritative. If this guide and that place disagree, that place wins and this guide is stale.

**Snapshot:** written 2026-12-08 against `next` at commit `b5e7849` (P-D merged). Update it every so often; see [Keeping this guide fresh](#16-keeping-this-guide-fresh).

---

## Contents

1. [Tool_Box in one minute](#1-tool_box-in-one-minute)
2. [The shorthand decoder](#2-the-shorthand-decoder)
3. [Architecture](#3-architecture)
4. [The toolsets](#4-the-toolsets)
5. [Repository map](#5-repository-map)
6. [Where the rules live](#6-where-the-rules-live-and-which-claude-reads-them)
7. [How work flows: the issue lifecycle](#7-how-work-flows-the-issue-lifecycle)
8. [Risk tiers, CODEOWNERS and the merge gates](#8-risk-tiers-codeowners-and-the-merge-gates)
9. [Reading the issue list](#9-reading-the-issue-list)
10. [Testing](#10-testing)
11. [Branches, releases and Docker](#11-branches-releases-and-docker)
12. [Where the project is heading](#12-where-the-project-is-heading)
13. [The documentation system](#13-the-documentation-system)
14. [Running it yourself](#14-running-it-yourself)
15. [Known gaps and oddities](#15-known-gaps-and-oddities)
16. [Keeping this guide fresh](#16-keeping-this-guide-fresh)

---

## 1. Tool_Box in one minute

Tool_Box is an **MCP server platform** written in C# on .NET 10. MCP (Model Context Protocol) is the standard way AI agents like Claude Code discover and call tools. Tool_Box packages tools into **toolsets** (Basics, Voxel, Embedded, Paint), and agents connect to it to use them.

v2 turns it into something like **"Docker Desktop for MCP tools"**:

```
 you ──▶ ToolBox.Desktop (GUI, tray icon)
              │  admin API (control plane: on/off, settings)
              ▼
         ToolBox.Host (background process) ◀── MCP (data plane) ── Claude Code, Copilot, LLM_Monitor ...
              │
              ├── Basics    ping, server_info, current_time
              ├── Voxel     build in a 3D block world, watched live in a browser
              ├── Embedded  build firmware for a microcontroller (opt-in)
              └── Paint     paint on a canvas (opt-in, in progress)
```

You switch toolsets on and off while everything runs, configure each one, and connected agents see the change.

It's also a **learning project**, built mostly by AI agents working inside GitHub under rules Timothy sets. That's why so much of this guide is about process.

---

## 2. The shorthand decoder

The project names things on four levels. Most of the confusion comes from mixing them up.

```
Roadmap phase   S0 … S6         "what stage of v2 are we in?"           (from Brainstorm 004)
Milestone       M0 … M9         GitHub milestone = a releasable slice     (one per phase, plus extras)
Epic            [Epic] ...      a GitHub issue that groups tasks          (type:epic label)
Task            [Task] X-Y: ... one unit of work, usually one PR          (type:task label)
```

### Phases and milestones

| Phase | Milestone | What it is | Status |
|---|---|---|---|
| (setup) | M0: Workflow & cleanup | The issue-driven workflow; old branches consolidated; v1 archived | done |
| (setup) | M1: v2 direction | Deciding what v2 is (GUI control center + RAG) | done |
| **S0** | M2: Catalog seam | Toolsets come from a catalog + config instead of hard-coded | done, `v1.1.0` |
| **S1** | M3: Background host + control API | Desired-state file, reconciler, admin API, background mode | done, `v1.2.0` |
| **S2** | M4: GUI shell | The Avalonia desktop app | done, `v2.0.0-alpha` |
| **S3** | M5 (not created yet) | Voxel page, "View world", voxel world saved to disk | future |
| **S4** | M6 (not created yet) | Registering Tool_Box with agents (Copilot, Claude); agent panel | future |
| **S5** | M7: RAG toolset | Local document search, epic #161 | planned |
| **S6** | M8 (reserved) | Installers, start with the OS, `v2.0.0` | future |
| (extra) | M9: Paint toolset v1 | Agent painting, epic #162 | **in progress** |

The S-numbers come from the "staged path" in `Documentation/Brainstorms/004-GuiControlCenterAndRag.md` §7.2. The roadmap table lives in `docs/ARCHITECTURE.md` §6.

### Task codes inside an epic

Each epic letters its tasks so they're easy to refer to:

| Prefix | Epic | Example |
|---|---|---|
| `S2-A` … `S2-I` | S2 GUI (inside epic #23) | `S2-E: Start and stop the host from the GUI` |
| `P-A` … `P-G` | Paint v1 (#162) | `P-E: Rendering and read tools` |
| `R-A` … `R-H` | RAG (#161), not written as issues yet | `R-A: Spike: sqlite-vec + ONNX` |

A task code says nothing about size or risk. It's a name.

### Other recurring terms

| Term | Meaning | Where it's defined |
|---|---|---|
| **ADR-NNN** | Architecture Decision Record: one numbered decision with context and consequences. Append-only: superseded, never edited | `docs/DECISIONS.md` (ADR-001 … ADR-034 today) |
| **Plan 001 … 007** | The pre-GitHub way of planning: one long markdown file per feature | `Documentation/ImplementationPlans/` |
| **Brainstorm 001 … 006** | Speculative idea documents | `Documentation/Brainstorms/` |
| **Lecture NNN** | A teaching document (two series, see §13) | `Documentation/Learning/`, `Claude outputs/human_lectures/` |
| **Spike** | A throwaway experiment that answers one risky question before real work (e.g. #163 tried two drawing libraries) | the issue's comments + an ADR |
| **stage-N labels** | Where an issue is in its life (§7); set by the agent as a status display, decided by your comments | `CLAUDE.md` |
| **Low / High tier** | How much autonomy a change gets (§8) | `CLAUDE.md`, `.github/CODEOWNERS` |
| **Session notes** | The comment every agent run ends with: what changed, decisions, next step, "System state now" | `CLAUDE.md` |
| **Timothy summary** | 5 lines inside session notes: what / why / risk / verify / learn | `CLAUDE.md` |
| **Ready to close** | The agent's signal that an issue's work is merged; Timothy closes it | `CLAUDE.md` |
| **Single-flight** | Only one GitHub agent run at a time, repo-wide | `.github/workflows/claude.yml` |
| **Fast-track** | `@claude APPROVED fast-track`: discuss, plan and implement a Low-tier issue in one run | `CLAUDE.md` |
| **Desired / effective / actual** | What you want on, what is allowed on (after env pins), what is really running | `docs/ARCHITECTURE.md` §3 |
| **Control plane / data plane** | The admin API (change the system) vs MCP (use the tools). Separate ports | ADR-019 |
| **RID** | .NET Runtime Identifier (`linux-x64`, `osx-arm64` ...); decides which native binaries ship | ADR-031, ADR-033 |

---

## 3. Architecture

The authoritative version, with more diagrams, is `docs/ARCHITECTURE.md`. Here's the shape.

### Projects and who may reference whom

```
src/ToolBox.Core          shared plumbing; must NEVER reference a toolset            (ADR-003)
   ▲          ▲
   │          └──────────── src/ToolSets/ToolBox.Basics | Voxel | Embedded | Paint
   │                          each registers with one Add<Name>Toolset() call         (ADR-005)
src/ToolBox.Host          the one executable: composes Core + every toolset,
                          serves MCP (stdio or HTTP) and the admin API               (ADR-007, ADR-019)
src/ToolBox.Desktop       the GUI; references ONLY Core, talks to the Host over HTTP (ADR-026)
```

The two "only" rules are enforced by tests, not by trust (layer-0 architecture tests).

### The processes at runtime

```
┌──────────────────────── your user account ────────────────────────┐
│  ToolBox.Desktop (GUI)              ToolBox.Host (background mode)  │
│   home page, toolset pages,  spawns  MCP     :8080 /mcp, /health    │◀── agents
│   tray, single instance   ───────▶  Admin   :8095 /api/v1 (+token) │
│          │  HTTP + bearer token      Viewer  :8090 (Voxel)          │
│          └──────────────────────────▶                               │
│   per-user folder LocalApplicationData/ToolBox/:                    │
│     host.json (where the host is)   instance.lock (one host)        │
│     admin-token                     desired-state.json (your on/off │
│     paint/canvas.json (Paint data)    and settings)                 │
└─────────────────────────────────────────────────────────────────────┘
```

### The ideas that hold it together

| Idea | One sentence | ADR |
|---|---|---|
| Catalog | The one list of every toolset that exists | ADR-015, ADR-018 |
| Desired state | A file holding what you *want* on and each toolset's settings | ADR-017 |
| Reconciler | Makes reality match the desired state, live, no restart | ADR-018 |
| Gate | Hides a switched-off toolset's tools and refuses calls to them | ADR-018, ADR-022 |
| Writes are intents | An admin write returns `202 Accepted` = "recorded", not "done"; the next poll shows reality | ADR-020 |
| Two planes, two ports | MCP and admin on different ports; admin is loopback-only with a token | ADR-019, ADR-021 |
| Background mode | Host runs alone, holds a lock, writes `host.json`, stops via `POST /shutdown` | ADR-024 |
| Settings validation | Each toolset can validate its own settings before they are saved | ADR-032 |
| Live settings | Toolsets read settings per call through `IToolsetSettingsSource` | ADR-033 |
| Toolset storage | Each toolset gets a data folder next to the desired-state file (`IToolsetStorage`) | ADR-034 |

### Ports and exit codes

| Port | Service | Notes |
|---|---|---|
| 8080 | MCP + `/health` | `8081` on your machine when run with `docker compose` |
| 8095 | Admin API | HTTP mode only, loopback only, bearer token |
| 8090 | Voxel viewer feed | degrades visibly if taken |

Exit codes: `2` unknown transport, `3` port taken, `4` another background host is already running.

---

## 4. The toolsets

| Id | What it does | Default | Tools | Notes |
|---|---|---|---|---|
| `basics` | Prove the plumbing | on | `ping`, `server_info`, `current_time` | |
| `voxel` | Build in a 3D voxel world; live browser viewer (`viewer/index.html`) | on | 12 shape/world tools | world is in memory; disk saving is S3 |
| `embedded` | Build firmware for an STM32 Nucleo board (`firmware/nucleo-blink`) | **off** | `build_firmware`, `get_build_log`, `clean_build` | needs `arm-none-eabi-gcc` |
| `paint` | Paint on a 2D canvas | **off** | `canvas_info`, `new_canvas`, `stroke`, `fill_rect`, `fill_ellipse`, `gradient`, `undo` | SkiaSharp chosen for rendering (ADR-031); saves to `paint/canvas.json`; rendering and `view_canvas` come in P-E |

Full parameter tables: `docs/TOOL_CATALOG.md`. Adding a toolset is one project plus one line in `src/ToolBox.Host/ToolBoxCatalog.cs`; the GUI shows it automatically (generic page).

---

## 5. Repository map

| Path | What lives there | Read it when |
|---|---|---|
| `README.md` | Public front page: what it is, quickstart, configuration | first |
| `CLAUDE.md` | **The rules every agent session loads** | you want to know why an agent did something |
| `persona.md` | Who Timothy is and how he likes to learn; agents read it before teaching | writing docs for Timothy |
| `src/` | All product code (see `src/README.md`) | coding |
| `tests/` | One test project per source project, plus E2E (see `tests/README.md`) | coding |
| `viewer/` | The Voxel world's browser viewer (Three.js) | working on Voxel |
| `firmware/` | Sample firmware the Embedded toolset builds | working on Embedded |
| `docs/` | **Current, authoritative docs**: architecture, ADRs, tool catalog, workflow, glossary | facts |
| `Documentation/` | Timothy's learning record: brainstorms, plans, lectures | history and ideas |
| `Claude outputs/` | Documents produced in Timothy's claude.ai chats | learning, communications |
| `.github/` | CI workflows, the agent workflow, CODEOWNERS, issue templates, seed issues | process |
| `.claude/` | Agent configuration: permissions, subagents (planner, reviewer, lecturer), the voxel skill | process |
| `scripts/` | One-time setup script for the GitHub workflow (labels, first milestones) | rarely |
| `Dockerfile`, `docker-compose.yml` | The container image (host only, never the GUI) | deployment |
| `Directory.Build.props`, `global.json`, `ToolBox.slnx` | Build settings: .NET version, version number, warnings-as-errors, solution | build problems |

---

## 6. Where the rules live (and which Claude reads them)

> "The agent keeps telling me about rules, and I don't know where they are."

That happens because there are **three different Claudes** involved, and each one reads different sources.

```
Claude #1  the GitHub agent          runs on GitHub Actions when you write @claude on an issue/PR
Claude #2  Claude Code on a laptop   runs in your terminal, in this repo
Claude #3  the claude.ai chat        the advisor you talk through decisions with; it reads
                                     nothing automatically. It only knows what you paste or what
                                     it opens on your machine, plus its own memory of past chats
```

Claude #1 and #2 read the repo. Claude #3 doesn't, unless it's linked to your computer, and its advice reaches #1 only when you paste it into an issue comment.

### The rule sources, in the order an agent meets them

| # | Source | What it decides | Loaded by |
|---|---|---|---|
| 1 | `.github/workflows/claude.yml` | **When** the agent runs (`@claude` comments, labels), the kill switch, single-flight, `--max-turns 60`, a 45-minute timeout, which shell commands it may run | GitHub, before Claude starts |
| 2 | `.claude/settings.json` | Allow/deny list for commands (e.g. it may never `git push origin main`, `--force`, or call `gh api`) | Claude Code |
| 3 | `CLAUDE.md` | **The rulebook**: branches, stages, approval, fast-track, risk tiers, session notes, "never PR into main" | every session, #1 and #2 |
| 4 | The **issue** body + every comment | The task: goal, decisions, plan, approvals | the session working that issue |
| 5 | `docs/ARCHITECTURE.md`, `docs/DECISIONS.md`, `docs/TOOL_CATALOG.md`, `docs/AI_WORKFLOW.md` | Facts and past decisions the agent must respect | when a task touches that area |
| 6 | `.claude/agents/planner.md`, `reviewer.md`, `lecturer.md` | How each subagent behaves | when delegated to |
| 7 | `Documentation/CONVENTIONS.md`, `persona.md` | How to write in `Documentation/` (file naming, timestamp line) and how Timothy learns | when writing docs |
| 8 | `.github/CODEOWNERS` | Which paths are High tier (GitHub enforces it) | GitHub, at merge time |
| 9 | **Rulesets** `next-gate`, `main-gate` | What GitHub allows to merge (required checks, reviews) | GitHub; they live in **repo Settings → Rules**, not in any file. `docs/AI_WORKFLOW.md` is their only written record |

**Rule of thumb:** if an agent quotes a rule, it's almost always from `CLAUDE.md` or a decision in an earlier issue comment. Search those two first.

---

## 7. How work flows: the issue lifecycle

Every piece of work is a GitHub issue. The issue **is** the task's memory: agents keep no notes elsewhere, so a fresh agent can pick up any issue by reading it.

```
1 design      issue body: Timothy writes the goal    agent: clarifying questions only
      │
2 discussion  @claude lets discuss / your answers    agent: discuss, recommend; no plan, no code
      │
3 plan        @claude write the plan                 agent (planner subagent): plan only
      │       you reply: @claude APPROVED step 1
4 implement   one PR per approved step               agent: implement, open PR into next,
      │                                                     arm auto-merge, stop
5 verify      @claude verify                         agent (reviewer subagent); you run manual checks
      │
   closed     Timothy closes after merge ("Ready to close")
```

**Your comments move the issue; you never touch a stage label.** The agent reads your latest `@claude` comment to decide the stage (anything unclear counts as discussion). At the end of each run it sets the matching `stage-*` label itself, purely so `gh issue list` shows where each issue stands. It never reads that label as an instruction, and a label never counts as approval.

### What starts implementation

Only a comment **from the owner** whose **first line starts with `APPROVED`**, written `@claude APPROVED step 1`. Labels never count, because agents can change labels. A new plan comment cancels earlier approvals. Approval covers only the steps it names.

**Shortcut for small things:** `@claude APPROVED fast-track` discusses, plans and implements a Low-tier issue in one run. If the plan turns out to touch a High-tier path, the agent stops at the plan and waits.

### Comments you'll use most

```
@claude lets discuss                    start stage 2
@claude write the plan                  stage 3: numbered plan, no code
@claude <answers to its questions>      steer the discussion
@claude APPROVED step 1                 start implementation (first line!)
@claude APPROVED steps 2-3              several steps in one PR (if the plan allows)
@claude APPROVED fast-track             small Low-tier fix in one run
@claude continue step 1                 resume after CI finished
@claude verify                          stage 5: evidence and review
```

### Things that trip people up

- **Single-flight.** One agent run at a time, repo-wide. Post on one issue, wait for it to finish, then the next. A third queued comment cancels the older pending one.
- **One PR per run.** The agent can only push the branch it created in this run. A fix "to an earlier PR" therefore often arrives as a new PR.
- **Agents never wait for CI.** They push and stop. Write `@claude continue` when CI is done, or check it yourself.
- **Issues don't auto-close** on `next` (`Closes #N` only works on the default branch). Close them yourself.
- **Placeholders** in manual-check commands (`<number>`, `<path>`) must be replaced before running.

---

## 8. Risk tiers, CODEOWNERS and the merge gates

| Tier | Paths | What happens to the PR |
|---|---|---|
| **Low** | tests, docs, toolsets, ordinary Host/Core code | auto-merges when CI is green |
| **High** | everything listed in `.github/CODEOWNERS`: workflows, `CLAUDE.md`, `.claude/`, `docs/DECISIONS.md`, Docker files, every `*.csproj` and package version, `scripts/`, `Program.cs`, guards, auth and admin code, `Ports/`, the Desktop `Connection/` and `Tray/` folders, and the tests of those | auto-merge is armed, but **GitHub blocks it until Timothy approves** as code owner (`gh pr review <n> --approve`) |

**Why it works:** the rule is enforced by GitHub (CODEOWNERS + the `next-gate` ruleset), not by the agent's good behaviour. A GitHub quirk: Timothy's **own** PRs on High paths are never blocked, because nobody can review their own PR.

**Gates** (ruleset settings, recorded in `docs/AI_WORKFLOW.md`):

| | `next` (`next-gate`) | `main` (`main-gate`) |
|---|---|---|
| Direct pushes | blocked; PRs only | blocked; PRs only |
| Required checks | `build-and-test`, `docker` | `build-and-test`, `docker` |
| Advisory checks | `e2e`, `cross-platform (macos-latest)`, `cross-platform (windows-latest)` (planned to become required) | same |
| Code-owner review | required | no |
| Branch up to date | required | required |
| Merge style | squash (agent PRs) | merge commit (releases, syncs) |

**Workflow files are edited by hand.** The agent's GitHub token can't change `.github/workflows/`, so CI changes are always Timothy's own PRs.

---

## 9. Reading the issue list

Run `gh issue list` to see what's open. The list mixes four kinds of issue; the label tells you which:

| Label | Kind | How to treat it |
|---|---|---|
| `type:epic` | A goal made of tasks; its body has a checklist of task issues | Read for direction; don't work on it directly |
| `type:task` | One unit of work | The thing you move through the stages |
| `type:bug` | Something broken | Usually fast-track if Low tier |
| no type label | Usually a quick note or follow-up somebody filed | Give it a type when you pick it up |

### What's open (snapshot 2026-12-08)

| # | Title (short) | Kind | Milestone | What it is |
|---|---|---|---|---|
| #23 | [Epic] v2 control center | epic | none | The umbrella for S0–S6 |
| #161 | [Epic] S5 RAG toolset | epic | M7 | Planned; tasks R-A … R-H written when it starts |
| #162 | [Epic] Paint toolset v1 | epic | M9 | **Active.** A–D done |
| #167 | P-E: Rendering and `view_canvas` | task | M9 | **Next up.** The agent sees its painting |
| #168 | P-F: Browser viewer | task | M9 | after P-E |
| #169 | P-G: End-to-end check, README, release prep | task | M9 | includes the arm64 release blocker |
| #141 | S4: Agent panel with Claude registrar | task | none | S4 work; moved out of S2 |
| #154 | Single-instance pipe name too long on macOS | follow-up | none | Small bug from S2-F |
| #142 | Migrate tests to xUnit v3 | task | none | Removes duplicated test helpers |
| #98 | Workflow v2 Phase 2: reviewer agent | task | none | Parked process idea |
| #77 | Evaluate MCP C# SDK 2.0 | task | none | Parked until the SDK is ready |
| #42 | Reproducible README media | task | M4 | Left over from S2; keeps M4 "88%" open |

Issues without a milestone are the **backlog**: real, but nobody's working on them yet.

---

## 10. Testing

### The levels

```
layer 0  architecture tests      "Desktop references only Core", "Core never references a toolset"
layer 1  unit tests              one class, fakes for time and I/O (FakeTimeProvider, stub handlers)
layer 2  integration tests       a real in-process host, real HTTP/stdio, no Docker
layer 3  E2E (black box)         real child processes and a real Docker container
layer 4  headless GUI            real Avalonia windows with no screen; Skia renders screenshots
manual   checks a human runs     "- [ ] command · expected · proves" lines in session notes
```

### Test projects

| Project | Covers |
|---|---|
| `ToolBox.Core.Tests` | Core: desired-state store, instance lock, ports, admin token |
| `ToolBox.Host.Tests` | The host: admin API, guards, reconciler, transports (biggest project) |
| `ToolBox.Basics.Tests`, `Voxel.Tests`, `Embedded.Tests`, `Paint.Tests` | One per toolset |
| `ToolBox.Desktop.Tests` | GUI: view models, connection layer, tray, headless windows (xunit **v3**; the rest are v2, see #142) |
| `ToolBox.E2E.Tests` | Black box: a background host and the Docker image |

### Switches you need to know

| Switch | Effect |
|---|---|
| `[Trait("Category","E2E")]` + `TOOLBOX_E2E=1` | E2E tests are **skipped** unless the variable is set. A skip is not a pass: read the counts |
| `TOOLBOX_REQUIRE_ARM_GCC=1` | Embedded build tests **fail** instead of skipping when the ARM compiler is missing (set in CI) |
| `TOOLBOX_SCREENSHOT_DIR=<dir>` | Headless GUI and render tests write PNGs there; CI uploads them as artifacts |

### CI jobs (`.github/workflows/ci.yml`)

| Job | Runs | Required? |
|---|---|---|
| `build-and-test` | Ubuntu: build with warnings as errors, every non-E2E test, uploads `desktop-screenshots` | yes |
| `docker` | Builds the image and boots it against `/health` | yes |
| `e2e` | `Category=E2E` across the solution, with Docker | advisory (planned: required) |
| `cross-platform (macos-latest / windows-latest)` | non-E2E tests + Desktop E2E on each OS, uploads `screenshots-<os>` | advisory (planned: required) |

---

## 11. Branches, releases and Docker

### Branches

```
main                    released, always working; every push publishes the image's :latest
next                    integration; every PR goes here
claude/issue-<n>-<time> one short-lived branch per agent run
ci/..., docs/...        Timothy's own small branches
```

Agents never push to or open PRs into `main`.

### How a release happens

```
1  have something worth shipping       a finished epic or task on next, CI green (release often)
2  run the manual-check digest         the agent collects every "- [ ]" line (template: docs/MILESTONE_DIGEST_TEMPLATE.md)
3  PR next → main, merge COMMIT        main-gate checks must pass
     └─ this push to main publishes the Docker image :latest
4  tag it:  git tag -a vX.Y.Z  →  git push origin vX.Y.Z
     └─ the tag publishes the Docker image :X.Y.Z (amd64 + arm64, with attestations)
5  gh release create vX.Y.Z  (add --prerelease for -alpha etc.)
6  PR main → next, merge COMMIT        so next contains the release merge (or the next release PR is blocked)
```

The publishing workflow is `.github/workflows/docker_image_release.yml`. The image goes to `ghcr.io/timothy-lee-grant/tool_box`. It contains **only the host**, never the GUI, and it has **no volume**, so settings and paintings inside a container disappear with it.

### Release history

| Tag | What |
|---|---|
| `v1.0.0` … `v1.0.2` | v1: Basics + Voxel, HTTP + Docker (Plan 005). `v1.0.2` is the v1 archive (ADR-014) |
| `v1.1.0` | S0: catalog |
| `v1.2.0` | S1: background host, admin API |
| `v2.0.0-alpha` | S2: the GUI (pre-release) |
| *(next?)* | Paint v1 or S3. Not decided yet; a prerelease like `v2.0.0-alpha.2` fits the SemVer scheme |

### Why `main` has been treated so carefully

Every push to `main` republishes `:latest`, which anyone pulling the image gets, so `main` must always work and changes reach it only through a checked release. Earlier, `main` was also linked from a résumé and releases waited for whole milestones. Since 2026-12-08 the project releases **whenever something worth shipping is ready** (`docs/AI_WORKFLOW.md`, Releases): smaller releases, more often, with the same care.

---

## 12. Where the project is heading

### Committed direction

```
now     Paint v1 (M9)   P-E view_canvas → P-F browser viewer → P-G end-to-end + release
next    S5 RAG (M7)     local document search: ONNX embeddings + SQLite/sqlite-vec, GUI page
later   S3 Voxel page   "View world", world saved to disk (shares IToolsetStorage with Paint)
later   S4 agents       register Tool_Box with Copilot / Claude from the GUI (#141)
last    S6 packaging    installers, start with the OS → v2.0.0
```

### Ideas captured but not committed

| Idea | Where it's written | State |
|---|---|---|
| Paint v2 (textured brushes), v3 (wet paint), 3D painting | Brainstorm 005 §4 | promoted to epics after Paint v1 ships |
| AI companion characters on local models | Brainstorm 006, Implementation Plan 007 | being shaped (local plan-driven workflow); not yet committed to the repo |
| SPICE circuit designer toolset | Implementation Plan 004, Lecture 008 | paused, waiting on an `ngspice` spike |
| More toolsets (Git, Docker, diagnostics) | Brainstorms 002, 003; `docs/LLM_MONITOR_INTEGRATION.md` | ideas |
| pgvector as a second RAG store | epic #23 decision 5 | after S5 |

### Decisions that constrain the future

Epic #23 holds twelve numbered decisions for v2 (copied into `docs/ARCHITECTURE.md` §7). Three to remember: **agents may not change their own settings** (prompt-injection risk, decision 7), **RAG is fully local** (no cloud embeddings), and **Tool_Box never edits other tools' config files**. It runs their CLI or shows a snippet instead (decision 8).

---

## 13. The documentation system

There are three documentation trees with different jobs:

```
docs/                     CURRENT FACTS. Kept true by every PR. Agents rely on it.
  ARCHITECTURE.md           how the system is built now + roadmap
  DECISIONS.md              every ADR, append-only
  TOOL_CATALOG.md           every tool and setting
  AI_WORKFLOW.md            the process, for humans (CLAUDE.md is the agent version)
  GLOSSARY.md               workflow terms
  MILESTONE_DIGEST_TEMPLATE.md, LLM_MONITOR_INTEGRATION.md, images/
  ONBOARDING.md             this guide (not a source of truth)

Documentation/            THE LEARNING RECORD. Historical; not kept up to date.
  CONVENTIONS.md            naming (NNN-Title.md) and the timestamp first line
  Brainstorms/              ideas, 001–006
  ImplementationPlans/      pre-GitHub plans, 001–007 (007 is current: the local workflow)
  Learning/                 lectures written by the repo's lecturer agent, 001–020
  ProjectCaptures/          one append-only snapshot file for other AIs (first written for interview prep)
  SkillGapAnalysis/         empty so far

Claude outputs/           FROM TIMOTHY'S CLAUDE.AI CHATS.
  human_lectures/           lectures written in the advisor chat (001–009; 009 = the S2 epic)
  human_communications/     Q&A rounds (communications1.md)
  detailed_descriptions/    exhaustive context documents to paste into other AIs
  epic-drafts/              the original drafts of epics #161 and #162 (the issues are now the truth)
```

Two lecture series exist because two different Claudes write them: the repo's `lecturer` subagent (in `Documentation/Learning/`) and the claude.ai advisor (in `Claude outputs/human_lectures/`). From S2 on, the plan is **one lecture per epic**, not per task.

---

## 14. Running it yourself

**Prerequisites:** .NET 10 SDK (the exact version comes from `global.json`), Docker Desktop (for the container and the E2E tests), and optionally `arm-none-eabi-gcc` for Embedded.

```
dotnet build --configuration Release -warnaserror
dotnet test --configuration Release
TOOLBOX_E2E=1 dotnet test --configuration Release --filter "Category=E2E"
```

| Run | Command |
|---|---|
| Host, stdio (what Claude Code launches) | `dotnet run --project src/ToolBox.Host` |
| Host, background (what the GUI connects to) | `dotnet run --project src/ToolBox.Host -- --mode background` |
| The GUI | `dotnet run --project src/ToolBox.Desktop` (plus `TOOLBOX_Host__Path` pointing at a built `ToolBox.Host.dll` to use the Start button) |
| Container (HTTP + viewer) | `docker compose up`, then MCP at `http://localhost:8081/mcp` |

**Test safely:** prefix manual runs with `TOOLBOX_Desired__Path=/tmp/tb/desired-state.json`. Settings **and** toolset data (e.g. paintings) then go to `/tmp/tb/` instead of your real per-user folder (ADR-034).

**Turn a toolset on for one run:** `TOOLBOX_TOOLSETS=basics,paint`.

**Register with Claude Code:** `claude mcp add <name> -- dotnet "$PWD/src/ToolBox.Host/bin/Release/net10.0/ToolBox.Host.dll"`. Claude Code runs whatever is in `bin/`, so **rebuild after switching branches**.

**`dotnet run --project src/ToolBox.Desktop` doesn't rebuild the host.** Run `dotnet build` first, or the GUI may start a stale host (bug #174 came from exactly this).

---

## 15. Known gaps and oddities

Honest list, as of this snapshot. Each one is worth an issue or a small fix.

- **Paint is missing from `docs/TOOL_CATALOG.md`'s "Enabling toolsets" table**, and **Embedded has no tool section** there.
- **`README.md` "Status" is stale.** It still describes plans 001–005, "2 toolsets, 15 tools", and the SPICE spike as next.
- **#42 is still in milestone M4**, so M4 shows 88% instead of closed. Move it to a later milestone or close it.
- **No `LICENSE` file.** A public repo without one is "all rights reserved" by default. Deliberately deferred.
- **Older documents still talk about job hunting.** On 2026-12-08 the project's purpose became learning, everyday use, sharing and enjoyment; the living documents were updated. Historical ones (lectures, plans, `Documentation/ProjectCaptures/`) still read the old way, on purpose.
- **Two planning workflows exist**: GitHub issues (the main one) and local plan files (Plan 007). Know which one a piece of work uses.
- **Advisory checks.** `e2e` and `cross-platform` were planned to become required around 2026-12-06. Check the rulesets to see if that happened.
- **`firmware/nucleo-blink/build/`** is a build output folder inside the repo.

---

## 16. Keeping this guide fresh

- Update it after each milestone, or whenever something here surprises you.
- Change the **Snapshot** line at the top.
- Prefer linking to the authoritative file over copying details here. Facts that change often (open issues, ADR count) are deliberately marked as snapshots.
- Nothing may start depending on this file. If a rule only lives here, move it to `CLAUDE.md` or `docs/` where it belongs.
