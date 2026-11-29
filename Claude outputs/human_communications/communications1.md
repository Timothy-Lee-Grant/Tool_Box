Notes: 
- I initially started this project a long time ago, and so a lot of the decisions that I made and the directions which I was taking the project I know about and remember at that time, but I have been extremely busy trying to learn other things at work and also just different types of concepts, and so I have not had much time at all to look at this project. I also have been recently using this project as an example to learn how to better collaborate with AI, and so that means that there has been a ton of progress and it has been extremely quick, but there has been a loss of understanding as things have progressed. So now what I am trying to do is get a handle on this project again and orientate myself so that I can continue to make progress and move this project in the direction that I want to bring it.

1. Can you show me how we use the composition root? I want to understand what is even meant by this idea of a composition root, and so can you show me what we are doing and why we're doing it? Kind of give me a little bit of a walkthrough and explain things from the architectural perspective.

2. I am trying to figure out about how the HTTP will actually be utilized because I understand that when the agent starts up, it can create a child process of this application from the DLL, and then it is able to direct the standard input and standard output of this application to be able to communicate with it, and the purpose will be to be invoking those specific tools. But now I'm trying to get a more holistic understanding of how the HTTP will actually be utilized, and in which situations. It has been a little while since I was working on this project, and if I remember correctly, it was that I wanted to be able to have local agents being able to interact with it, or maybe it was because I was trying to integrate this project into my orchestration project. So, can you go over what the advantages and use cases are of the http and how this will be utilized?

---

# Answers — Round 1

## 1. The composition root

### What the term means

A **composition root** is the one place in an application where the object graph gets assembled: where you decide *which* concrete classes exist and how they're wired together. Everywhere else, classes just say "I need an X" in their constructor and get one. They never build their own dependencies and never decide which implementation they get.

An analogy: think of a theater's stage manager. The actors (your tools, services) don't go find their own props. They walk on stage and expect the prop to be there. The stage manager (the composition root) decides before the show which prop goes where. If you want to swap the real sword for a prop sword in rehearsal (a test fake), you only talk to the stage manager, not to every actor.

In .NET that "stage manager" is the code that fills the `IServiceCollection` (the DI container's registration list) before `Build()` is called.

### What Tool_Box does: three layers, from the outside in

```mermaid
flowchart TD
  P["Program.cs<br/>WHICH WIRE? stdio | http"] --> S["RunStdioAsync()<br/>.AddToolBoxServer().WithStdioServerTransport()"]
  P --> H["ToolBoxHttpApp.Build()<br/>.AddToolBoxServer().WithHttpTransport()"]
  S --> C["ToolBoxServerComposition.AddToolBoxServer()<br/>WHAT THE SERVER IS"]
  H --> C
  C --> K["ToolBoxCatalog.Create()<br/>WHICH TOOLSETS EXIST (the only place they're named)"]
  K --> B["Basics.CatalogEntry → AddBasicsToolset()"]
  K --> V["Voxel.CatalogEntry → AddVoxelToolset()"]
  K --> E["Embedded.CatalogEntry → AddEmbeddedToolset()"]
```

**Layer 1: `Program.cs`, "which wire?"** Its own header comment calls it a *thin composition root*. It reads config (flag > env var > appsettings), picks `stdio` or `http`, handles background mode and exit codes, and that's it. It knows nothing about tools.

**Layer 2: `ToolBoxServerComposition.AddToolBoxServer()`, "what is this server?"** This is the heart of it. Both transport paths call this *same* method, then bolt on their wire. In order it:
1. Registers Core's shared services (`AddToolBoxCore()`: `TimeProvider`, `ToolsetGate`, `ServerInfoProvider`, the health registry).
2. Loads the desired-state file and works out which toolsets the user wants enabled.
3. Asks the catalog to register **every** toolset (`catalog.ComposeAll`). Registration is cheap and side-effect-free; nothing starts yet (ADR-018).
4. Wires the runtime machinery: the `ToolsetReconciler` (starts/stops toolsets and opens the gate), the file watcher, the admin write service.
5. Returns `AddMcpServer().WithToolsetGateFilters()` so the caller can attach a transport.

**Layer 3: `ToolBoxCatalog` and each toolset's doorway, "which capabilities exist?"** `ToolBoxCatalog.Create()` is the *only* place in the whole codebase where Basics, Voxel and Embedded are named. Each toolset exposes one `CatalogEntry` plus one `Add<Name>Toolset()` extension method, and the host learns nothing about the tool classes inside.

### Why we do it this way

- **Core stays ignorant of toolsets (ADR-003).** Because all the naming happens in the Host, `ToolBox.Core` can never accidentally depend on Voxel. Dependencies point inward only.
- **The transport is swappable (ADR-007).** Since "what the server is" lives in one method and "which wire" lives in another, adding HTTP needed **zero changes** to Core or any toolset. The ADR records that this was measured, not assumed. That's the payoff of the pattern in one sentence.
- **Tests boot the real thing.** `ToolBoxHttpApp.Build()` was pulled out of `Program.cs` so integration tests run the exact same composition production runs. As its comment puts it, "If tests built their own copy of this, they'd be testing the copy."
- **Substitution happens in one spot.** Two concrete examples in this code:
  - `AddToolBoxCore()` uses `TryAdd...`, so a test can register a fake `TimeProvider` *first* and Core won't overwrite it.
  - `AddToolBoxServer()` registers a do-nothing `IToolListChangedNotifier` by default, and the stdio path in `Program.cs` then **replaces** it with the real stdio notifier (stdio has a live session to push to; stateless HTTP doesn't). Nobody who *uses* the notifier knows or cares which one they got. That's dependency inversion, decided at the root.
- **Adding a toolset is one project reference plus one line** in `ToolBoxCatalog.Create()`. No hunting through the code.

**Rule of thumb to keep:** if you ever see a `new SomeService(...)` for a dependency deep inside a tool class, or Core mentioning a toolset by name, that's wiring leaking out of the composition root.

---

## 2. Why HTTP, and when it's used

You remembered correctly: **the original reason was your orchestration project, LLM_Monitor.** ADR-002 literally says "Streamable HTTP (for LLM_Monitor's compose network) is plan 002." Since then a second, bigger reason has grown out of the v2 desktop plan: **one long-lived host that many local agents share.**

### The core difference

| | **stdio** | **HTTP** |
|---|---|---|
| Who starts the server? | The agent spawns it as a child process | It's already running on its own; clients connect by URL |
| How many clients? | Exactly one, the parent | Any number |
| Lifetime | Dies when the agent session ends | Lives as long as you want (all day, in Docker, as a background service) |
| Where can the client be? | Same machine, and it must be able to launch a .NET process | Anywhere that can reach the URL (another container, another program) |
| State (e.g. the voxel world) | Private to that one session | Shared by everyone connected |

stdio is perfect when one agent wants a private toolbox. HTTP is for when the server must exist **independently of any single agent.**

### Use case 1: LLM_Monitor (the original reason)

```
langchain_service (Python, in Docker) ──HTTP POST──► toolbox:8080/mcp (in Docker)
```

The LangGraph agent lives in a Python container. It can't spawn a .NET DLL as a child process from inside its container, and you wouldn't want it to anyway. Instead Tool_Box runs as its own compose service, and `langchain-mcp-adapters` connects to `http://toolbox:8080/mcp`, discovers the tools, and hands them to the agent's tool loop. The stated payoff in `docs/LLM_MONITOR_INTEGRATION.md`: **add a toolset to Tool_Box and the LLM_Monitor agent gains that capability with zero LLM_Monitor code changes.** Note that in that compose the MCP port is deliberately *not* published. Only containers on the internal network can reach it (ADR-008/011), because the MCP port has no authentication.

### Use case 2: one shared host for your local agents (the v2 direction)

This is `--mode background` (ADR-024), which is HTTP plus a single-instance lock plus a `host.json` discovery file. Picture it like this:

```mermaid
flowchart LR
  CC["Claude Code"] -- "MCP :8080" --> H
  CP["Copilot"] -- "MCP :8080" --> H
  GUI["ToolBox.Desktop GUI"] -- "admin API :8095 + token" --> H
  H["ONE background ToolBox.Host<br/>one voxel world · one roster of toolsets"]
```

Why this beats every agent spawning its own stdio copy:
- **One shared state.** With stdio, three agents mean three processes, three separate voxel worlds, and three viewers fighting over port 8090 (ADR-024 calls this overlap out). With one HTTP host, everyone builds in the same world.
- **One control point.** Flip a toolset off in the GUI and it's off for *every* agent. The admin API (control plane) only exists in HTTP mode, because several stdio copies would fight over its port.
- **It outlives any one session.** You can close Claude Code and the host (and its state) is still there.

### Use case 3: other machines (later)

ADR-007 notes the same binary could run on, say, a Raspberry Pi with a different toolset roster. HTTP is what makes "the tools live over there" possible. The caveat is that this is only safe on a trusted network until MCP-port authentication exists.

### What HTTP costs you

- **Security surface.** Anything that can reach the port can run tools. That's why it binds to `127.0.0.1` by default (ADR-016), has a Host/Origin guard against DNS-rebinding attacks from web pages (ADR-021), and must never be exposed beyond a trusted network.
- **No push notifications.** HTTP runs *stateless* (ADR-007), so when a toolset is switched on or off, HTTP clients find out on their next `tools/list` call. stdio clients get a `list_changed` push (ADR-022).
- **Shared state cuts both ways.** Two agents in the same voxel world can step on each other. This is a known, accepted limitation (ADR-009).

**Short version:** stdio = "my agent's private toolbox." HTTP = "a toolbox service that other things connect to": first LLM_Monitor's containers, and next your whole set of local agents plus the GUI, all sharing one running host.





1. I have heard a lot about this idea of seams, and I know that there was a full lecture document which was generated, but honestly I have not had enough time to be able to dedicate to going and reading that lecture document in full. So instead, could you give me a high-level understanding of what seams are and show me examples in this project of what they are and how they are used and why they are important? 

2. I'm also seeing a lot of things with this idea of planes, like data plane and control plane and all of that, so I'm trying to understand what it's meaning by those planes and also about all of the different doors which are located in this project.

3. Can you explain this thing I see of MCP SKD JSON RPC?

4. I am still struggling with the ideas in networking because networking has been my least competent skill set within engineering. And so in this project, it actually does provide a lot of really nice things that I can dig into to try to improve my skills in this regard. And one of the things that I am looking at right now is that there is a lot of things with ports, and so now I am trying to go and understand what they mean and how I am able to take advantage of them in this project. So what I'm thinking is going on is that ports are associated with specific network interfaces, and network interfaces are software abstractions that allow the operating system to expose certain networking components, but it's not actually the physical device or the driver of that device, but rather it's just some kind of abstraction. Anyways, there is some kind of protocol that occurs, and the operating system is going to assign an IP address to that specific interface. Once again, not the actual device or the actual driver, but the IP address is going to be only for the application abstraction interface. And now my application is going to attempt to open up a handle with that particular interface, and so the operating system is going to go in and because the single application is associated with a single process, that means that the address space is actually shared, and that process has a component which is called the handle table, where the operating system is able to associate the actual kernel object with the integer handle for that application process. So the network interface is the real kernel object, and so this is how I am able to have in my application the connection to a network interface. So now I am also considering what binding the port actually means, and so I'm thinking that with this software abstraction, which is called the network interface, that is the thing that is going to also, in addition, The kernel object of the network interface will also have this port, and so IP address and port are just two fields within the kernel object, and then it gets associated to a process. But now that I'm saying this out loud, I am starting to realize that I think that the port is going to be a thing which is specific to the application. Or actually, no, I do think that it is a global variable. Or maybe I have actually no idea what's going on. So, the more I'm talking, the more I am realizing that I really have no idea what this idea of a port is, where and how it is used, and what the actual connection to my operating system and application really is. Then there is this term which is called binding that I don't know what that means. Another point is that recently I have been studying the operating system of Windows, and so if you're able to try to put things into the context of Windows, that would be helpful.

(also notice that anything I just said here is my best attempt at explaining what I think is correct, but if you notice something which I said that is wrong, please tell me about those things as well.)

5. I am seeing things such as `Host on first HTTP start; /token/rotate` And so this brings up a couple questions because I'm trying to figure out what this token actually is, how it is being used, what tokens even are, and how it is used in the context of HTTP. And can you walk me through the steps of what it means that is written by the host on first HTTP start? And then also tell me what the rotation is and what that's doing.

6. For the host.json, it says that it allows the `GUI/CLI to find the host`. Can you walk me through the steps which will occur?

7. So, while I am reading through the lecture document that is talking about the overall architecture for this project, I am coming into the four different files that are located in my project, and that is the desiredstate.json, the admin token, the host.json, and the instance.lock. And now I'm trying to make sure that I kind of understand what is actually going on with these, and it seems like what is happening is that these are going to be actual files that are living in my computer. So, this means that it is going to be persistent memory that persists even when the application is turned off and even when my computer is restarted. And so essentially when I start the application, or I should say when something starts the application, this application is going to go and either check to see if those files exist, and if they don't exist at a specific and predefined location path on the computer based off of the operating system, then it will create a new file and create four of these specific files. So now that is how we are going to be able to kind of organize some of these things. And is the reason that we're doing this because we need persistent memory, or is it because we are needing to have communication between different processes and therefore we need certain files which are going to be kind of the way that we do inter-process communication? And do I have the general idea of what we're doing correct? Is there any extra information that you would like to give me?

8. When it is talking about One host per user. The host means the Program.cs entry point, right? So it is meaning one process (application) per agent that is trying to connect and use the tools? For example, if I have two terminals and I start Claude cli in both terminals, each of those two claude sessions will start up a new and completely seperate application for my host ToolBox.Host. So I will actually have two seperate PIDs for this same .dll?

9. And now that I'm thinking about this more, I also am wondering what the advantage of having the Docker is and how this will be used by agents. And so how is the user going to be actually utilizing this? I remember very vaguely when I was first starting this project that I wanted Docker, but I can't remember the reason why.

10. Now that I am starting to investigate this more, I am remembering more and more about the initial ideas that I had when I was creating this project and how I wanted to integrate this into the LLM monitor project. I remember at that time I was trying to figure out how to actually integrate it in. And I also know that at that time I wasn't quite really familiar with a lot of processes in Docker and also within dependency injection for services. So I'm wondering if we can look over this and see how the toolbox project is able to be integrated into other .NET projects, or as a microservice.

---

# Answers — Round 2

## 1. Seams, the short version

A **seam** is a place where you can change what the program does **without editing the code at that place**. Every seam has an **enabling point**: the spot where you choose which behaviour plugs in (a config value, a DI registration, a constructor argument). The term comes from Michael Feathers' *Working Effectively with Legacy Code*.

Picture a USB port. The laptop doesn't care whether you plug in a mouse or a drive. The port is the seam, and your hand choosing what to plug in is the enabling point.

**Seams in Tool_Box:**

| Seam | What can change without editing code | Enabling point |
|---|---|---|
| **Transport** | stdio or HTTP | `--transport` flag / `TOOLBOX_Transport` env var |
| **Toolset catalog** | Which toolsets exist and are on | `ToolBoxCatalog.Create()` plus `TOOLBOX_TOOLSETS` / desired-state file |
| **Clock** (`TimeProvider`) | Real time or a frozen fake time | DI registration; tests register a fake first, and `TryAdd` keeps it |
| **`IToolListChangedNotifier`** | Push `list_changed` (stdio) or do nothing (HTTP) | `Program.cs` replaces the default for stdio |
| **`IToolsetLifecycle`** | How each toolset starts and stops (Voxel starts its viewer, Basics does nothing) | Each toolset registers its own implementation |
| **Ports / bind addresses** | 8080 or 8081, loopback or all interfaces | `TOOLBOX_Ports__Mcp__Port`, etc. |
| **File paths** (`Desired:Path`, `Admin:TokenPath`) | Where the state files live | Config; tests point them at temp folders so they never touch your real home folder |
| **MCP itself** | Which agent talks to you (Claude, Copilot, LangGraph) | The protocol is the contract; any client that speaks it works |

**Why they matter:**
1. **Testing.** You can swap the real clock, real files or a real port for controlled ones. Most of your test suite depends on this.
2. **Evolving without rewriting.** HTTP was added through the transport seam with zero changes to Core or the toolsets. v2 is mostly moving enabling points: the roster went from hard-coded, to config, to a file, to a GUI.
3. **Dependency direction.** The stable side (Core) defines the seam (`IToolsetLifecycle`), and the changing side (toolsets) plugs into it. That's dependency inversion.

**Don't add one "just in case."** A seam costs indirection. Add it when there's a second real implementation, or a test that needs it. ADR-003 calls this "abstract from evidence, not imagination."

---

## 2. Planes and doors

**"Plane" is borrowed from network routers.** A router has a **data plane** (the fast path that actually forwards packets) and a **control plane** (the slower part that decides *how* packets should be forwarded: routes, configuration). Doing the work vs. deciding how the work is done.

**In Tool_Box:**
- **Data plane** = agents doing work: `tools/list`, `tools/call`. High volume, comes from AI agents.
- **Control plane** = changing how the server is set up: turning toolsets on/off, rotating the token, shutting down. Comes from you, curl, or the future GUI.

**Why keep them apart?** Agents are only partly trusted: their input can be steered by whatever text they read (prompt injection). If an agent could reach the control plane, a malicious web page could tell it "enable the Embedded toolset and flash this firmware." So the control plane is a **different socket the agent's door can't reach** (v2 decision 7). It also needs a token.

Think of a restaurant: the dining room (data plane) is where customers order, and the manager's office (control plane) is where the menu gets decided. Customers can't wander into the office, and the office door is locked (the token).

**The doors in a running host:**

| Door | Port (default) | Who uses it | What's behind it | Protection |
|---|---|---|---|---|
| **stdio** | none (stdin/stdout pipes) | The one agent that spawned the process | MCP | Only the parent process holds the pipes |
| **MCP** | 8080 | Agents over HTTP | `/mcp`, `/health` | Loopback bind, Host/Origin guard (ADR-021), no login |
| **Admin** | 8095 | You, curl, the GUI | `/api/v1/health`, `/status`, `/toolsets`, `PUT /toolsets/{id}/enabled`, `/reconcile`, `/token/rotate`, `/shutdown` | Always loopback, Host/Origin guard, **bearer token** |
| **Viewer** | 8090 | Your browser | WebSocket `/voxel/`: a stream of world changes | Receive-only: it shows things, it can't run tools |

MCP and Admin are **two listeners inside one ASP.NET app**. `PlaneSeparationMiddleware` runs first and checks which **local port** the connection actually arrived on. A request for `/api/v1` on 8080 gets a 404, and so does anything other than `/api/v1` on 8095. It checks the real socket port rather than the `Host` header, because the client writes the `Host` header and can lie in it.

---

## 3. "MCP SDK JSON-RPC"

These are three separate layers, stacked:

```
Your C# tool method       ← you write this   (e.g. Ping(string message))
MCP SDK                   ← the library      (ModelContextProtocol 1.4.1)
MCP                       ← the protocol     (which messages exist and what they mean)
JSON-RPC 2.0              ← the message format
Transport                 ← the pipe         (stdin/stdout, or HTTP POST /mcp)
```

- **JSON-RPC 2.0** is a tiny standard for "call a function on another program using JSON." A request has `jsonrpc`, `id`, `method` and `params`. The reply has the same `id` and either `result` or `error`. A message with no `id` is a *notification*: no reply expected.
- **MCP (Model Context Protocol)** defines *which* methods exist for AI tools: `initialize` (handshake), `tools/list` (what can you do?), `tools/call` (do it), `notifications/tools/list_changed`, and more.
- **The SDK** is the official C# library that implements all of this so you don't have to. It reads your `[McpServerTool]` attributes, builds the tool list with JSON schemas, parses incoming JSON-RPC, calls your method, and serializes the result. It also provides both transports.

A real exchange:

```json
→ {"jsonrpc":"2.0","id":7,"method":"tools/call","params":{"name":"ping","arguments":{"message":"hi"}}}
← {"jsonrpc":"2.0","id":7,"result":{"content":[{"type":"text","text":"pong: hi"}]}}
```

Over stdio those lines go through stdin/stdout. That's why stdout is reserved for protocol and all logs go to stderr (ADR-004): one stray `Console.WriteLine` would corrupt the stream. Over HTTP the same JSON is the body of a `POST /mcp`.

---

## 4. Ports, binding, and your mental model

You're closer than you think. A few corrections first, then the correct picture.

**Corrections:**
- ✅ **A network interface is an OS abstraction, and IP addresses are assigned to interfaces.** Correct. On Windows, a physical NIC's driver (an NDIS miniport) sits under an interface that has an index/LUID. One interface can have several IPs. Loopback (`127.0.0.1`) is a purely software interface with no hardware at all.
- ✅ **The process handle table maps integer handles to kernel objects.** Correct, and that's exactly how your app holds its network resource.
- ❌ **The app doesn't open a handle to the *interface*.** It opens a **socket**, and *that* is the kernel object in your handle table. On Windows, a `SOCKET` is a real handle to an object managed by the AFD driver (`\Device\Afd`), which talks to the TCP/IP stack (`tcpip.sys`). The interface is just how bytes physically leave and arrive.
- ❌ **A port is not a field of the interface.** A port is a 16-bit number (0–65535) carried in every TCP/UDP packet header. It identifies **which socket** on the machine should receive the packet. The IP gets the packet to the machine; the port gets it to the right program on that machine.
- ❌/✅ **"Is a port global or per-application?"** Your second guess was right: **ports are machine-wide** (per protocol, per local IP). The TCP/IP stack keeps one table of "(local IP, local port) → which socket." That's why two programs can't both listen on 8080, and why Tool_Box has exit code 3 for "port taken." One process can own many ports, though. A running Tool_Box owns 8080, 8095 and 8090.
- (Side note: "one application = one process with one shared address space" is true, but it isn't really involved here. The handle table is the part that matters.)

**What actually happens when Tool_Box starts its MCP door (Kestrel does this for you):**

1. **`socket()`**: "Kernel, give me a TCP socket." You get a handle back in your handle table. It isn't attached to any address yet.
2. **`bind(127.0.0.1, 8080)`**: **this is binding.** "Attach this socket to local IP 127.0.0.1, port 8080." The stack checks its table: if someone already holds that pair, it fails with "address in use" (`WSAEADDRINUSE` on Windows). That's what Tool_Box turns into exit 3.
3. **`listen()`**: "Start queueing incoming connection requests on this socket."
4. **`accept()`**: for each client that connects, the kernel creates a **new** socket (a new handle) just for that conversation. The listening socket keeps listening.

A live connection is identified by four values: (client IP, client port, server IP, server port). That's how 50 clients can all talk to port 8080 at once: their client ports differ. The client's port is a random high "ephemeral" port the OS picks for it.

**The IP you bind to decides who can reach you.** This is the single most useful networking fact in this project:

| Bind address | Who can connect | Where Tool_Box uses it |
|---|---|---|
| `127.0.0.1` (loopback) | Only programs on this same machine | Desktop default for all doors (ADR-016) |
| `0.0.0.0` (all interfaces) | Anything that can route to any of this machine's IPs | Inside Docker; needed because the published port arrives on the container's real interface, not its loopback |

**Windows bonus: the viewer works differently.** The voxel viewer uses .NET's `HttpListener`, which on Windows doesn't open its own socket. It registers a *URL prefix* (`http://+:8090/voxel/`) with **HTTP.sys**, a kernel-mode driver that owns the port and hands matching requests to your process. That's why its config looks like a URL with `+` (the "strong wildcard"), and why ADR-012/016 talk about prefixes rather than addresses.

**Try it yourself:** start Tool_Box in HTTP mode, then run
- macOS: `lsof -nP -iTCP -sTCP:LISTEN | grep dotnet`
- Windows: `netstat -ano | findstr LISTENING`, or in PowerShell `Get-NetTCPConnection -State Listen`

You'll see 8080, 8095 and 8090 with your process's PID next to each. That's the stack's bind table made visible.

---

## 5. The admin token

**What a token is:** a random secret string. Whoever presents it is allowed in. This kind is called a **bearer token** ("whoever *bears* it"), the same idea as a hotel key card: the door doesn't check who you are, only that the card is valid.

**How it travels over HTTP:** in a request header.

```
POST /api/v1/token/rotate HTTP/1.1
Host: 127.0.0.1:8095
Authorization: Bearer 3kq9-ExampleOnly-xY7...
```

It goes only in that header: never in the URL (URLs end up in logs and browser history), never in a log line, never in an error message.

**"Written by the host on first HTTP start," step by step** (`AdminTokenStore.EnsureExists()`, called in `ToolBoxHttpApp` *before* the admin listener opens):
1. Does `…/ToolBox/admin-token` exist? If yes, keep it. **It is never replaced on startup**, so the token survives restarts and the GUI can keep using it.
2. If not, generate 32 bytes from a cryptographic random generator and encode them as base64url text.
3. Write them to a **temp file**, then **move it into place without overwriting**. If two hosts start at the same instant, one wins, and the other's move fails harmlessly; both then use the winner's token. Nobody ever reads a half-written file.
4. Tighten permissions to `0600` (only your user can read it) on macOS/Linux. On Windows, the per-user `%LOCALAPPDATA%` folder's ACL already does this job.

Only HTTP modes do this. stdio has no admin door, so it needs no token.

**On every admin request:** the guard reads the header, hashes both the presented token and the file's token with SHA-256, and compares them in **constant time**. A normal string compare stops at the first wrong character, and an attacker could time that to guess the token one character at a time. The host caches the hash and re-reads the file only when its modification time or length changes.

**Rotation** means replacing the token with a new random one, so the old one **stops working immediately**. You'd do it if you think the token leaked (pasted into a chat, committed by accident). Two ways:
- `POST /api/v1/token/rotate` (authorized with the *current* token) → `204 No Content`. The new token is deliberately **not** returned in the response; anyone who needs it reads the file.
- Or just replace the file by hand. The host notices the change, no restart needed.

**Security model in one line:** anyone who can read files as *your* OS user is already trusted. The token keeps out everyone else: other users, web pages, and agents.

---

## 6. How the GUI/CLI finds the host via `host.json`

**When a background host starts:**
1. `Program.cs` takes `instance.lock`. If another process already holds it, this one prints where the running host is and exits with code 4.
2. Kestrel binds the ports. With port `0` the OS picks one, which is why the file is written only *after* binding: only then are the real ports known.
3. On `ApplicationStarted`, it writes `host.json` to `…/ToolBox/`:
   ```json
   { "pid": 41234, "startedAt": "…", "version": "1.1.0",
     "mcpUrl": "http://127.0.0.1:8080/mcp", "adminUrl": "http://127.0.0.1:8095" }
   ```

**When the GUI (or a second launch) wants to connect:**
1. Read `host.json` from the known per-user folder. **Missing** → no host running (the GUI could start one).
2. **Verify, don't trust:** `GET <mcp host>/health`, with a 2-second timeout and no auth (`HostProbe`). The file is only a *hint*: if the host crashed, the file is still there but nothing answers.
3. Healthy → read the `admin-token` file, then call `adminUrl/api/v1/...` with `Authorization: Bearer …`.
4. Not healthy → treat the file as stale and the host as not running.

**When the host stops** (Ctrl+C, or `POST /api/v1/shutdown`): the reconciler stops every toolset (Voxel saves its world), then `host.json` is deleted, then the lock is released last. The token is never put in `host.json`; the two files are kept separate on purpose (ADR-019/024).

---

## 7. The four files: is your model right?

Mostly yes. Here are the corrections, then the "why."

**They are not all created on every startup.** Each has its own writer and its own trigger:

| File | Created when | By whom |
|---|---|---|
| `desired-state.json` | Only when **you change something** through the admin API (the future GUI) | `AdminWriteService`. The host only *reads* it at startup and when it changes, and never creates it. A missing file just means "use the defaults." |
| `admin-token` | First start in **HTTP or background** mode | `AdminTokenStore.EnsureExists()` |
| `host.json` | Each start in **background** mode only | Deleted again on clean exit |
| `instance.lock` | **Background** mode only | The file may stay on disk; what matters is the open handle |

**Location:** .NET's `LocalApplicationData` + `ToolBox`, which resolves per OS:
- Windows: `C:\Users\Timothy\AppData\Local\ToolBox\`
- macOS: `~/Library/Application Support/ToolBox/`
- Linux: `~/.local/share/ToolBox/`

Every path can be overridden in config. Tests and Docker use this.

**Persistence or inter-process communication? Both, and it differs per file:**

| File | Main job |
|---|---|
| `desired-state.json` | **Persistence**: your intent ("Voxel on, Embedded off") survives restarts |
| `admin-token` | **Shared secret between processes** (host ↔ GUI, same user), and it persists so the GUI keeps working after restarts |
| `host.json` | **Discovery** (IPC): "here's where I am" |
| `instance.lock` | **Mutual exclusion** (coordination): "only one of me" |

**One refinement to "files as IPC":** the files only *bootstrap* the communication: where is the host, and what's the secret. The actual conversation happens over **HTTP**. Files are good at "leave a note that survives until someone reads it"; sockets are good at "talk right now."

**The lock is the interesting one, especially on Windows.** It isn't "the file exists → locked." The host opens the file with `FileShare.None`, which becomes `CreateFile` with share mode `0` on Windows: "nobody else may open this file while my handle is open." A second host's open fails, and that failure *is* the "already running" signal. When the process dies in any way, even `kill -9` or a crash, the kernel closes all of its handles, so the lock is released automatically. A plain "pid file" would go stale after a crash, which is why ADR-024 rejected it.

---

## 8. "One host per user"

Two separate things are getting mixed here.

**What "host" means:** a running **ToolBox.Host process**: `dotnet ToolBox.Host.dll`, with `Program.cs` as its entry point.

**What actually happens today with stdio:** yes, exactly as you described. Two terminals running Claude CLI, each configured with the stdio command, give you **two separate processes with two PIDs**, both running the same DLL. The DLL is just code on disk; each process loads its own copy into its own address space. They share nothing: two voxel worlds, two toolset states, and both trying to grab viewer port 8090. stdio hosts don't take the lock, so nothing stops this.

**What "one host per user" means:** that's the **background-mode goal**, the *opposite* of one-per-agent. **One** long-lived process for your whole user account, and every agent connects to it over HTTP instead of spawning its own:

```
stdio today:        Claude #1 → Host (pid 101)      Claude #2 → Host (pid 102)
background goal:    Claude #1 ─┐
                    Claude #2 ─┼─ HTTP → ONE Host (pid 300) ← GUI (admin)
                    Copilot  ──┘
```

`instance.lock` is what *enforces* "one" (a second background launch exits with code 4). For your Claude sessions to share it, you'd register Tool_Box with Claude Code as an **HTTP server** (`http://127.0.0.1:8080/mcp`) instead of as a command to launch.

---

## 9. Why Docker, and how it gets used

**Why you added it** (plan 002), in priority order:
1. **LLM_Monitor runs entirely in Docker Compose.** To be a service there, Tool_Box had to be a container on the same network (`toolbox:8080`). That was the main reason.
2. **Reproducible and portable.** The image contains the .NET runtime and everything else, so nobody needs the .NET SDK. Your CI publishes it to GHCR for Intel and ARM, and consumers pin a version tag (`:1.0.1`).
3. **Isolation.** Tools execute inside a container as a non-root user. If a tool misbehaved, it would be stuck inside the container's filesystem and network.
4. **Learning value.** Multi-stage builds, layer caching, healthchecks, port publishing and non-root images are everyday Microsoft/cloud skills.

**How it's used:**
- **Standalone dev:** `docker compose up` → MCP at `http://localhost:8081/mcp` (host port 8081 forwards to container port 8080), viewer at `localhost:8090`. Point MCP Inspector, or an agent configured for HTTP, at it.
- **Inside another compose (LLM_Monitor):** other containers call `http://toolbox:8080/mcp` by service name, and the MCP port is deliberately **not** published to your machine at all.

**What Docker is *not* for:** the desktop experience. The GUI and your local agents will use **background mode** directly on your machine. The Embedded toolset (USB hardware) also fits poorly in a container. So: **Docker = Tool_Box as a service for other systems; background mode = Tool_Box for you.**

---

## 10. Integrating Tool_Box into other .NET projects

There are two shapes. The first is the one you have, and it's the right default.

**A. As a microservice (talk to it over MCP).** The consumer doesn't reference any Tool_Box code. It knows a **URL** and speaks MCP. In a .NET consumer, using the same SDK's client side (these exact calls appear in your `SdkListChangedSpikeTests`):

```csharp
using ModelContextProtocol.Client;

var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
{
    Endpoint = new Uri(builder.Configuration["ToolBox:Url"]!)   // e.g. http://toolbox:8080/mcp
}));

var tools = await client.ListToolsAsync();          // each McpClientTool is also an AIFunction
var result = await client.CallToolAsync("ping", new Dictionary<string, object?> { ["message"] = "hi" });
```

Because `McpClientTool` is a `Microsoft.Extensions.AI` `AIFunction`, you can hand `tools` straight to an `IChatClient` and the model will call them. That's the .NET equivalent of what `langchain-mcp-adapters` does on the Python side.

**The key DI insight, since you mentioned feeling shaky there:** a DI container lives **inside one process**. You can't "inject" a service that lives in another container. Across a process boundary, DI is replaced by a **network contract**: the URL in config plays the role a registration plays in-process. Inside the consumer you can still put the client into *its* DI, e.g. register it as a singleton behind your own `IToolBoxClient` interface. That's a seam, which also lets tests swap in a fake.

**B. As a library (in-process).** The toolsets are ordinary class libraries with a doorway (`services.AddMcpServer().AddVoxelToolset()`), so in principle another .NET app hosting its own MCP server could reference `ToolBox.Voxel` and get its tools. Today that would be awkward: the projects aren't published as NuGet packages, and the toolsets now expect Tool_Box's host to start their lifecycles through the reconciler and to gate them. Doable later, but not designed for yet.

**Recommendation:** stay with **A**. It works from any language (Python LangGraph already uses it), each side deploys and versions independently, and tool execution stays isolated. That's why MCP over HTTP is the boundary, and why adding a toolset gives every consumer new abilities with zero changes on their side.



1. When we do this line: `return builder.WithTools<VoxelTools>();`, why is it the case that we invoke the WithTools method with `<VoxelTools>`? Why not pass it in as a parameter? 

---

# Answers — Round 3

## 1. Why `WithTools<VoxelTools>()` and not a parameter?

Because you're not handing over an **object**, you're handing over a **type**: a description of a class.

When that line runs (at startup, during registration), no `VoxelTools` object exists yet, and none *should* exist. Look at its constructor:

```csharp
public VoxelTools(VoxelWorld world)
```

A `VoxelTools` needs a `VoxelWorld`, and only the DI container knows where the one shared `VoxelWorld` is. So instead of building one yourself, you tell the SDK *"this class contains tools"*, and the SDK does two things with that type:

1. **At startup, it reads the class.** It uses **reflection** to find every method marked `[McpServerTool]`, and reads their names, descriptions and parameter types. That's what becomes the `tools/list` answer (each tool's JSON schema).
2. **When a tool is called, it builds an instance.** On `tools/call`, it asks DI to create a `VoxelTools` (injecting the `VoxelWorld`), calls the method, and lets the instance go.

**Analogy:** passing an object is handing someone a finished cake. Passing a type is handing them the **recipe**, so the kitchen (DI) can bake one with the right ingredients whenever it's needed.

**Why a generic `<VoxelTools>` rather than `WithTools(typeof(VoxelTools))`?** The SDK does also have overloads that take `Type` objects or scan a whole assembly, but the generic form is the usual .NET style, for good reasons:

- **The compiler checks it.** `<VoxelTols>` won't compile. A `Type` parameter would accept any type at all, and you'd only find the mistake at runtime.
- **It survives trimming.** When an app is published "trimmed" (unused code removed, for smaller files or native AOT), reflection-only code can vanish. A generic type parameter can carry an annotation telling the trimmer "keep this class's public methods", so the tools aren't removed.
- **It reads as configuration.** You've seen the same pattern all over .NET: `services.AddSingleton<VoxelWorld>()`, `AddHostedService<T>()`. In every case, the `<T>` means "here's *what kind* of thing; you (the container) create it when needed".

---

## 2. How all the ".NET" pieces fit together

> *Your question, summarised:* I have three .NETs installed, something about .NET on an external drive, a `global.json` that "controls something", a target framework, an SDK, and VS Code all interacting. How do these pieces actually work together?

### "Your three .NETs" are really five different kinds of thing

| # | Thing | What it is | Where it lives on your Mac |
|---|---|---|---|
| 1 | The **`dotnet` command** | A small dispatcher (called the *muxer*). It does almost nothing itself; it picks which SDK or runtime should do the work. | `/usr/local/share/dotnet/dotnet` (one copy) |
| 2 | **SDKs** | The **build toolkit**: the C# compiler, MSBuild, NuGet restore, `dotnet test`, templates. Used when you *build*. | `/usr/local/share/dotnet/sdk/` (your 9.0.303, 10.0.302, 11.0.100-preview, side by side) |
| 3 | **Runtimes** | What **executes** a compiled program: the CLR plus the base libraries (and ASP.NET's libraries). Used when you *run*. Each SDK installs a matching one. | `/usr/local/share/dotnet/shared/` |
| 4 | **Target framework** | `net10.0` in `Directory.Build.props`. Not something installed: it's the project's **promise** of which API set it uses and which runtime major version it needs. | In the repo |
| 5 | **NuGet packages** | Downloaded libraries (the MCP SDK, xUnit…), cached so every project can share them. | The *global packages folder* (default `~/.nuget/packages`, possibly your external drive, see below) |

So: you don't have "three .NETs". You have **one dispatcher, three SDKs, their runtimes, and a package cache**, and your project declares one target.

### What happens when you type `dotnet build` in the repo

```mermaid
flowchart TD
    M["dotnet (muxer)"] --> G{"global.json in this folder<br/>or any parent?"}
    G -->|"no"| N["use the NEWEST SDK<br/>(previews included): 11.0.100-preview"]
    G -->|"yes: 10.0.100 + latestFeature"| P["use the newest 10.0.x SDK: 10.0.302"]
    N --> S["SDK reads the .csproj<br/>TargetFramework = net10.0"]
    P --> S
    S --> R["restore: fetch packages into the NuGet cache,<br/>write obj/project.assets.json"]
    R --> C["compile → bin/ToolBox.Host.dll<br/>+ runtimeconfig.json: 'needs .NET 10 runtime'"]
    C --> RUN["dotnet ToolBox.Host.dll → muxer picks a 10.x RUNTIME"]
```

Two independent choices are happening:

- **`global.json` chooses the SDK**: *which toolkit builds the code.*
- **`TargetFramework` chooses the runtime**: *what the built program needs to run.*

They're separate. A newer SDK can build an older target: SDK 11 built your `net10.0` project fine, which is why everything still worked. It just printed `NETSDK1057` ("you're using a preview") every time, and used a newer compiler and analyzers than CI. That's the drift `global.json` removes.

### Your own output proves it

```
dotnet --version          → 11.0.100-preview…   (no global.json on that branch: newest wins)
gh pr checkout 117
dotnet --version          → 10.0.302             (global.json found: newest 10.0.x)
```

The muxer looks for `global.json` **in the current folder and its parents**. So inside the repo you now get 10.0.302, and in any other folder on your Mac you still get the 11 preview. Both are correct: the pin belongs to the project, not to your machine.

### Where VS Code fits

VS Code doesn't compile your code itself. The C# extension runs a **language server** (Roslyn, the same compiler engine), which:

1. finds an SDK using the **same muxer rules** from your workspace folder, so it now also picks 10.0.302;
2. loads the projects and reads **`obj/project.assets.json`** (written by restore) to learn which libraries exist, including the most basic one, `System.Runtime`.

Your fake errors happened because step 2 failed: clearing caches removed restore output, so the language server couldn't load the project and fell back to reading files on their own, with **no references at all**. That's why even `System` and `object` "didn't exist". `dotnet restore` recreated the files, and **Reload Window** made the language server load them again.

### The external drive

I can't see your shell settings from here, so this is the likely explanation, plus how to confirm it.

**Your SDKs aren't on the external drive.** `dotnet --list-sdks` shows them in `/usr/local/share/dotnet`, on the internal disk. The thing people usually move to an external drive is the **NuGet packages cache** (item 5), because it grows to several gigabytes. You do that by setting the `NUGET_PACKAGES` environment variable (usually in `~/.zshrc`) or `globalPackagesFolder` in your NuGet config. Earlier in this project, a restore failed with a permission error under `/Volumes/T7`, which fits exactly that.

Check with:

```
echo $NUGET_PACKAGES
dotnet nuget locals global-packages --list
grep -n "T7\|NUGET\|DOTNET" ~/.zshrc ~/.zprofile ~/.zshenv
```

- If the cache **is** on `/Volumes/T7`: every restore needs the drive plugged in, or it fails (or the language server breaks the same way it just did). Clearing caches on that drive means restore re-downloads everything.
- If nothing points at `T7`: your packages live in `~/.nuget/packages`, and the drive isn't involved in .NET at all any more.

### Everything in one picture

```mermaid
flowchart LR
    subgraph Mac["Your Mac"]
        GJ["global.json (repo)"] --> MUX["dotnet muxer"]
        MUX --> SDK10["SDK 10.0.302"]
        VS["VS Code language server"] --> MUX
        SDK10 --> NU[("NuGet cache<br/>~/.nuget or /Volumes/T7?")]
        SDK10 --> OUT["bin/ (net10.0)"] --> RT[".NET 10 runtime"]
    end
    subgraph CI["GitHub CI runner"]
        SD["setup-dotnet 10.0.x<br/>(+ global.json now)"] --> CISDK["newest 10.0 SDK"]
    end
    subgraph Docker["Docker build"]
        IMG["sdk:10.0 image<br/>(its own SDK inside)"] --> RTIMG["aspnet:10.0 runtime image"]
    end
```

Every place that builds Tool_Box (your Mac, VS Code, the agent's runner, CI, Docker) has **its own SDK**. Before `global.json`, your Mac was the odd one out on an 11 preview. Now everything uses a .NET 10 SDK. (CI and Docker already did; making CI read `global.json` directly is the small hand edit planned with #104.)

**The one-line mental model:** *`global.json` picks the toolkit, `TargetFramework` picks the runtime the program needs, the NuGet cache holds the parts, and VS Code borrows the same toolkit to understand your code.*


---

# Answers — Round 4

## 1. Moving Docker onto the T7

> *Your question, summarised:* My Mac has little storage. How do I move Docker and everything Docker-related onto my T7 external SSD?

### First, understand where Docker's space actually goes

On a Mac, containers need a Linux kernel, so Docker Desktop runs a small **Linux virtual machine**. **Everything Docker stores lives inside one big file: that VM's virtual disk** (`Docker.raw`). That includes images (like `tool_box-toolbox` and the .NET SDK image it's built from), containers, volumes and the build cache. It's typically under:

```
~/Library/Containers/com.docker.docker/Data/vms/0/data/Docker.raw
```

So "moving Docker" really means **moving that one disk file**. The Docker Desktop app itself (in `/Applications`) is small by comparison and stays where it is.

The file is *sparse*: Finder may show a huge size (its maximum), but it only uses the space actually filled. To see the real numbers:

```
docker system df
du -h ~/Library/Containers/com.docker.docker/Data/vms/0/data/Docker.raw
```

(If the `du` path doesn't exist, your Docker version keeps it elsewhere. Step 4 below shows the current location in Settings.)

### Step 1: reclaim space before moving anything

You may not need to move at all. Multi-architecture builds and repeated `docker compose up --build` runs leave a lot behind:

```
docker system df
docker builder prune
docker image prune -a
```

- `docker builder prune` removes the **build cache** (often the biggest item).
- `docker image prune -a` removes images **no container is using**. They're re-downloaded or rebuilt when needed.
- `docker system df` again shows what you got back.

You can also lower the maximum disk size: **Docker Desktop → Settings → Resources → Advanced → Disk usage limit**.

### Step 2: check how the T7 is formatted

This matters. Docker's disk image relies on macOS file-system features (sparse files), so the target drive should be **APFS** (or Mac OS Extended). Samsung T7 drives ship as **exFAT**, which is made for sharing between Mac and Windows and lacks those features.

```
diskutil info /Volumes/T7 | grep "File System Personality"
```

- **APFS:** go to step 3.
- **ExFAT:** you'd need to reformat the T7 to APFS in **Disk Utility**, which **erases everything on it**. Copy off anything you want to keep first. (Your `nuget-packages` folder doesn't need saving; it re-downloads automatically.) Only do this if you don't need the T7 for Windows machines too.

### Step 3: stop everything

```
cd ~/Desktop/projects/Tool_Box
docker compose down
```

### Step 4: move the disk image (the supported way)

1. Open **Docker Desktop → Settings (gear icon) → Resources → Advanced**.
2. Find **Disk image location**. It shows the current path.
3. Click **Browse**, create and choose a folder such as `/Volumes/T7/docker`.
4. Click **Apply & restart**. Docker Desktop copies the disk image to the T7 and restarts. This can take a few minutes, depending on its size.

Don't move `~/Library/Containers/com.docker.docker` by hand or with symlinks; the Settings option is the safe route.

### Step 5: verify

```
docker images
ls -lh /Volumes/T7/docker
df -h /
```

- `docker images` should list the same images as before. Nothing was lost.
- The T7 folder now holds the disk image.
- `df -h /` shows more free space on your Mac's internal disk. (If the old file wasn't removed, check the old path from the start of this answer.)

Then run the usual check to be sure Docker still works end to end:

```
docker compose up -d --build
sleep 8
curl -s http://localhost:8081/health
docker compose down
```

### The new rules once Docker lives on the T7

- **Plug in the T7 before starting Docker Desktop.** If the drive is missing, Docker can't find its disk and won't start properly.
- **Quit Docker Desktop before ejecting the T7.** Pulling the drive while the VM is running can corrupt its disk image.
- If the T7 isn't always connected, turn off **Settings → General → Start Docker Desktop when you sign in**, so it doesn't start without its drive.

### The trade-off to be aware of

Combined with `NUGET_PACKAGES="/Volumes/T7/nuget-packages"` in your `.zshrc`, **the T7 becomes required for all Tool_Box development**: .NET restores, VS Code's C# extension *and* Docker all depend on it. That's fine if the drive basically lives plugged into your Mac. If you carry it around, expect the "random" failures you saw in VS Code to show up in Docker too whenever it's missing.

**To undo it**, use the same **Disk image location** setting: choose a folder on the internal disk and **Apply & restart**.



1. I am trying to make sure that I understand how the sockets are working, and so first off, I will try to describe my understanding, and can you also show me in the actual toolbox project how these things are working? So, I think what's going on is I first ask for a socket, and that means that I am going to be able to ask the operating system that I want something that is able to do TCP communication, but at this point, it is not assigned to any kind of IP or port. So now, the next thing that I do is I'm going to bind, and I only bind on two things. I bind on the IP address and the port. But this does not make a full socket, I'm guessing, because I know that an actual socket needs four numbers. But at this point, we have nothing that connected, and so it makes sense that we would only have two numbers at this point. Now, this is something that I'm thinking is where I might have been having some points of confusion because I know that the sockets are the four numbers, and I was getting confused as to why we were getting that error of the ports being in use, but I'm thinking that the operating system is going to block the bind command even though it's just two parameters. And so this is why we are not able to bind to a combination of those two things. And now, when I am on my computer and I use my browser and I send a command that I want to do an HTTP request, I will give the destination that I want, and that destination is going to have the specific port for HTTP or HTTPS. And that means that I'm going to hit the server at that location, and then I have the server's IP address. But when I do this request, my web browser application is actually going to ask for a port which is ephemeral and just for that specific transaction. And so on my local machine, I am never having two applications that are having local conflicts with the same IP and port number. And then on the server side, they only have the single application which is listening on their IP address and port 80 and 443. So that is okay because it is a single application listening, and so it's a single socket, or actually two separate sockets for each of those combinations.

So now, once I have done the bind command, that means that I am acting as the server, and I am saying that I want to look at anything that comes into my computer at that specific IP address, networking interface, and that specific port. And if something comes and tries to reach me at that specific location, then I want to be able to interact with this. So that is what the binding does. Now when I am listening, that means that I want to be able to interact with that specific socket. The next thing that I do is that I perform an accept method on that socket, and that is telling the operating system that whenever there is a request that comes in that meets those parameters which I did the bind command on, I want the operating system to create a new socket, and that socket is going to be having a ephemeral port number for that specific request. But actually, this comes out to a couple of strange things because I'm thinking that probably the client is going to have their ephemeral port and their IP address, and I'm guessing that that is not going to change. And they have reached me at the specified hard-coded values which we did the bind on. And now I am saying for this particular request, actually I want to change the port number. And so now I have changed my port number from the universally hard-coded value to some random ephemeral value. And I'm going to say that this is for this specific connection, so that seems a little bit strange, but I guess it does make sense about how it would not form a conflict. And I'm also guessing that this is how it would allow the C# .NET application to track the lifetime of a scoped service for a particular request.

2. So with that context, I should be able to reach the viewer by doing this on my local machine, right? (but I don't see anything)

```
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ dotnet run --project src/ToolBox.Host -- --transport http
info: ToolBox.Voxel.VoxelViewerBroadcastService[0]
      Voxel viewer listening on 127.0.0.1:8090 (path /voxel/)
info: ToolBox.Host.ToolsetReconcilerService[0]
      Enabled toolsets: basics, voxel
info: Microsoft.Hosting.Lifetime[14]
      Now listening on: http://127.0.0.1:8080
info: Microsoft.Hosting.Lifetime[14]
      Now listening on: http://127.0.0.1:8095
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Production
info: Microsoft.Hosting.Lifetime[0]
      Content root path: /home/timothy/Desktop/projects/Tool_Box
```

http://127.0.0.1:8090/voxel/

I do see that it is open and listening:
```
timothy@timothy-System-Product-Name:~$ lsof -nP -iTCP -sTCP:LISTEN 
COMMAND     PID    USER   FD   TYPE DEVICE SIZE/OFF NODE NAME
openclaw-  2507 timothy   25u  IPv4  24553      0t0  TCP 127.0.0.1:18789 (LISTEN)
openclaw-  2507 timothy   26u  IPv6  24554      0t0  TCP [::1]:18789 (LISTEN)
openclaw-  2507 timothy   27u  IPv4  27813      0t0  TCP 127.0.0.1:18791 (LISTEN)
code       8417 timothy   39u  IPv4  48565      0t0  TCP 127.0.0.1:45775 (LISTEN)
code       8516 timothy   53u  IPv4  48408      0t0  TCP 127.0.0.1:51906 (LISTEN)
code       8516 timothy   85u  IPv4  46724      0t0  TCP 127.0.0.1:35595 (LISTEN)
ToolBox.H 38616 timothy  213u  IPv4 134868      0t0  TCP 127.0.0.1:8090 (LISTEN)
ToolBox.H 38616 timothy  221u  IPv4 135583      0t0  TCP 127.0.0.1:8080 (LISTEN)
ToolBox.H 38616 timothy  222u  IPv4 135584      0t0  TCP 127.0.0.1:8095 (LISTEN)
timothy@timothy-System-Product-Name:~$ 

```


3. When you say `Security model in one line: anyone who can read files as your OS user is already trusted. The token keeps out everyone else: other users, web pages, and agents.` I am wondering about how processes on my computer will take permissions based on who starts them. If I launch claude in my terminal, because I am the user who launched the child process of claude, then claude agent now should inherit my permissions (right?) so it can read all my files (including the ones which are 600?). And what is this in Windows where I keep seeing the % sign `%LOCALAPPDATA%`?

4. My application is running, but when I do these commands, I don't see my host.json

```
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ dotnet run --project src/ToolBox.Host -- --transport http
info: ToolBox.Voxel.VoxelViewerBroadcastService[0]
      Voxel viewer listening on 127.0.0.1:8090 (path /voxel/)
info: ToolBox.Host.ToolsetReconcilerService[0]
      Enabled toolsets: basics, voxel
info: Microsoft.Hosting.Lifetime[14]
      Now listening on: http://127.0.0.1:8080
info: Microsoft.Hosting.Lifetime[14]
      Now listening on: http://127.0.0.1:8095
info: Microsoft.Hosting.Lifetime[0]
      Application started. Press Ctrl+C to shut down.
info: Microsoft.Hosting.Lifetime[0]
      Hosting environment: Production
info: Microsoft.Hosting.Lifetime[0]
      Content root path: /home/timothy/Desktop/projects/Tool_Box

```

```
timothy@timothy-System-Product-Name:~$ ls ~/.local/share/ToolBox/
admin-token
timothy@timothy-System-Product-Name:~$ 

```

I think I figured it out. I was not in background mode (I was only on http mode). Although I am noticing that it appears that the PID 53054 is not matching up with the PID which is listening on the toolbox ports.

```
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ nohup dotnet run --project src/ToolBox.Host -- --mode background > toolbox.log 2>&1 &
[1] 53054
timothy@timothy-System-Product-Name:~$ ls ~/.local/share/ToolBox/
admin-token  host.json  instance.lock
timothy@timothy-System-Product-Name:~$ lsof -nP -iTCP -sTCP:LISTEN 
COMMAND     PID    USER   FD   TYPE DEVICE SIZE/OFF NODE NAME
openclaw-  2507 timothy   25u  IPv4  24553      0t0  TCP 127.0.0.1:18789 (LISTEN)
openclaw-  2507 timothy   26u  IPv6  24554      0t0  TCP [::1]:18789 (LISTEN)
openclaw-  2507 timothy   27u  IPv4  27813      0t0  TCP 127.0.0.1:18791 (LISTEN)
code       8417 timothy   39u  IPv4  48565      0t0  TCP 127.0.0.1:45775 (LISTEN)
code       8516 timothy   53u  IPv4  48408      0t0  TCP 127.0.0.1:51906 (LISTEN)
code       8516 timothy   85u  IPv4  46724      0t0  TCP 127.0.0.1:35595 (LISTEN)
ToolBox.H 53174 timothy  214u  IPv4 314629      0t0  TCP 127.0.0.1:8090 (LISTEN)
ToolBox.H 53174 timothy  222u  IPv4 314636      0t0  TCP 127.0.0.1:8080 (LISTEN)
ToolBox.H 53174 timothy  223u  IPv4 314637      0t0  TCP 127.0.0.1:8095 (LISTEN)
```

So now I am trying to understand how those paths are actually agreed upon because it seems like software applications will have their persistent data or files that are stored at specific locations. And so now I'm trying to figure out if we are hard coding this or if the operating system just defaults to putting an application's data in a specific location. And then this also has ramifications and implications for how I interact with other software that other people create. And so when I'm running software which other people created, where do they put their data on my system? And from my understanding, I am running this application from the actual DLL which I compiled myself and is on my computer because I cloned my GitHub repository and am doing development. But I don't think that that is the way that a user is going to interact with my application. And so can you go into how the user is going to interact with my application, where they are going to be launching it, what that is going to mean for the different paths which are being invoked, and how my application is going to keep track of those?

---

# Answers — Round 5

## 1. Sockets: checking your model

Most of it is right. There's **one important correction**, about `accept()`.

**✅ Correct:**
- `socket()` gives you a TCP endpoint with no IP or port yet.
- `bind()` claims just **two** values: local IP + local port.
- The "address in use" error happens at `bind()`, on that 2-value pair. A listening socket isn't a connection yet, so the 4-value rule doesn't apply. The OS refuses a second claim on the same (IP, port).
- The browser gets an **ephemeral** local port for each connection it opens, so clients on your machine never collide.
- A server has one listening socket per (IP, port) it binds: one for 80, one for 443.

**❌ The correction: `accept()` does not give the new socket a new port.**
The accepted socket **keeps the server's port**. Every connection to Tool_Box's MCP door has local port **8080**. What makes each connection unique is the **client's** side of the 4-tuple:

```
listening socket:   127.0.0.1:8080   ←→  *:*                (accepts only)
connection A:       127.0.0.1:8080   ←→  127.0.0.1:51234    (browser tab / agent 1)
connection B:       127.0.0.1:8080   ←→  127.0.0.1:51240    (agent 2)
```

All three share `127.0.0.1:8080`, and there's no conflict because no two of them have the same **4-tuple**. Only the *client* ever picks an ephemeral port. You can see it yourself while an agent is connected:

```
ss -tnp | grep 8080
```

Every line shows `127.0.0.1:8080` on the local side and a different high port on the peer side.

**Small refinements to the rest:**
- `bind()` only claims the address. `listen()` is what makes the socket *passive* ("I accept connections, I don't start them") and gives it a queue. The kernel does the TCP 3-way handshake **by itself** and puts finished connections in that queue. `accept()` just takes the next one off the queue as a new socket.
- **DI scopes are per HTTP *request*, not per TCP connection.** One connection usually carries many requests (HTTP keep-alive). With HTTP/2, many requests travel over one connection *at the same time*. ASP.NET Core creates a DI scope for each request. The socket and the scope are two different layers.

**Where this lives in Tool_Box:**

| Code | What it does with sockets |
|---|---|
| **Kestrel** (via `builder.WebHost.UseUrls(...)` in `ToolBoxHttpApp`) | `socket` → `bind 127.0.0.1:8080` and `:8095` → `listen` → `accept` loop. You never see the calls, but this is what runs. |
| **`PortProbe`** (`src/ToolBox.Core/Ports/PortProbe.cs`) | Creates a throwaway `TcpListener` and calls `Start()` (= bind + listen) then `Stop()`. That's how Tool_Box *asks* "is 8080 free?" before starting: if the bind fails, it reports the conflict by name and exits with code 3. |
| **`PlaneSeparationMiddleware`** | Reads `HttpContext.Connection.LocalPort`, the **local half** of the accepted socket's 4-tuple. That's how it knows whether a request came in on 8080 or 8095. |
| **`VoxelViewerBroadcastService`** | Uses `HttpListener` (on Linux this is .NET's managed listener) with the prefix `http://127.0.0.1:8090/voxel/`, then upgrades each accepted connection to a WebSocket. |

---

## 2. Why the viewer shows nothing at `http://127.0.0.1:8090/voxel/`

Port 8090 isn't a web page. It's the **WebSocket** the viewer page connects *to*. When you type the URL into the address bar, the browser sends a normal `GET`, and the service answers: `if (context.Request.IsWebSocketRequest) … else 400 Bad Request` with an empty body. That's the blank page you see. Everything is actually working.

**The page itself is `viewer/index.html`, served separately** (as the README says, "a plain static page — no Tool_Box code serves it"):

```
cd viewer
python3 -m http.server 5500
```

Then open `http://localhost:5500`. The page runs `new WebSocket('ws://127.0.0.1:8090/voxel/')` and connects to your running host.

**You'll still see an empty world** until something builds in it. Call a voxel tool through an agent connected to that same host, for example over HTTP at `http://127.0.0.1:8080/mcp`, or with MCP Inspector. A stdio agent starts its *own* host process, with its own world and no access to this viewer (see Round 2, Q8).

---

## 3. Process permissions, and `%LOCALAPPDATA%`

**Yes, your understanding is right.** A process runs **as a user**, and a child process inherits its parent's identity. You run `claude` in your terminal, so Claude runs as `timothy`, and so does any shell command it runs. `0600` means "**owner** can read and write," and you're the owner, so **Claude can read the `admin-token` file.**

**That means I need to correct something I wrote in Round 2.** I said the token "keeps out everyone else: other users, web pages, and agents." Only half of that was true for agents:
- An agent that only has **MCP access** (it can call Tool_Box tools, nothing else) can't get the token. The MCP door has no route to the admin API, and no tool hands out the token.
- An agent with **a shell or file access as your user** (Claude Code, Copilot in agent mode) **can** read the file and call the admin API itself. The token can't stop it, because to the OS it *is* you.

So the accurate version is: **the token keeps out other OS users, web pages, other machines, and MCP-only clients. It does not stop software running as you.** That's a general limit of any per-user secret file; SSH keys and cloud credentials work the same way. The defences for that case are elsewhere: permission prompts in the agent itself, and running untrusted agents as a different user, in a container, or in a sandbox. This is worth writing down as an open question for the v2 epic, since decision 7 ("agents don't change their own settings") is currently enforced only against MCP-only agents.

**Windows equivalents:**
- When you log in, Windows gives you an **access token** containing your user **SID** (security identifier) and your group SIDs. Every process you start gets a copy of it, and so do *their* child processes. When a process opens a file, the kernel checks that token against the file's **ACL** (access control list). It's the same idea as UID + `rwx` bits on Linux, just more detailed.
- **`%LOCALAPPDATA%`** is **environment-variable syntax in `cmd.exe`**: `%NAME%` means "substitute the value of the variable NAME." It's the same as `$HOME` in bash. In PowerShell you write `$env:LOCALAPPDATA`. Windows sets this variable at login to `C:\Users\Timothy\AppData\Local`.

---

## 4. The PID mismatch, and where application data lives

### Why the PIDs don't match

`dotnet run` is **not** your app. It's the .NET CLI, which builds the project and then **launches your app as a child process**:

```
bash
 └─ dotnet run   (PID 53054: what `&` reported; builds, then waits)
     └─ ToolBox.Host   (PID 53174: the real host; owns the ports, written into host.json)
```

`ToolBox.H` in `lsof` is the **apphost**: a small native launcher executable (`bin/Debug/net10.0/ToolBox.Host`) that the build creates next to your DLL. `cat ~/.local/share/ToolBox/host.json` will show `"pid": 53174`.

Two practical consequences:
- To get a single process, run the built output directly: `dotnet src/ToolBox.Host/bin/Debug/net10.0/ToolBox.Host.dll --mode background`, or `./src/ToolBox.Host/bin/Debug/net10.0/ToolBox.Host --mode background`.
- To stop it cleanly, use the graceful path rather than killing 53054:
  `curl -X POST -H "Authorization: Bearer $(cat ~/.local/share/ToolBox/admin-token)" http://127.0.0.1:8095/api/v1/shutdown`
  (or `kill 53174`). That way toolsets stop properly and `host.json` gets deleted.

### Is the path hard-coded?

**Half of it.** The code does:

```csharp
Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "ToolBox", ...)
```

- **`ToolBox`** is hard-coded. That's your app's folder name.
- **The base folder comes from the OS's convention.** .NET asks each platform where per-user app data goes:
  - **Linux:** the **XDG Base Directory spec** → `$XDG_DATA_HOME`, or `~/.local/share` if that's unset (which is what you saw)
  - **Windows:** the Known Folders API (`FOLDERID_LocalAppData`) → `C:\Users\Timothy\AppData\Local`
  - **macOS:** `~/Library/Application Support`

These are **conventions, not enforcement**. The OS doesn't force apps to use them; any program can write anywhere your user can. Well-behaved software follows them so that backups, uninstallers and users know where to look.

### Where other people's software puts things

Almost everyone separates **four kinds of files**:

| Kind | Windows | Linux | macOS |
|---|---|---|---|
| **The program itself** (read-only, shared by all users) | `C:\Program Files\App\` (installing needs admin) | `/usr/bin`, `/usr/lib`, `/opt/app` | `/Applications/App.app` |
| **Per-user data** (state, databases) | `%LOCALAPPDATA%\App` (stays on this machine), `%APPDATA%\App` (Roaming, follows you between domain PCs) | `~/.local/share/app` | `~/Library/Application Support/App` |
| **Per-user config** | Usually AppData too, sometimes the registry (`HKCU\Software\…`) | `~/.config/app` | `~/Library/Preferences` |
| **Cache** (safe to delete) | `%LOCALAPPDATA%\App\Cache` | `~/.cache/app` | `~/Library/Caches/App` |
| **Machine-wide data** | `C:\ProgramData\App` | `/etc/app` (config), `/var/lib/app` (data) | `/Library/Application Support/App` |

Tool_Box already follows this split: **`appsettings.json` ships next to the binary** (read via `AppContext.BaseDirectory`: defaults that come with the program), while **your state lives in per-user data** (the four files). The key benefit: **the data location doesn't depend on where the program lives.** Today the binary is in your git clone; after an install it would live somewhere else, and `~/.local/share/ToolBox/` stays exactly the same.

### How a real user would run Tool_Box

This is the roadmap's S6 ("installers, start with the OS"). The likely shapes:

1. **Install a published binary**, with no repo and no SDK:
   - a `dotnet tool` (`dotnet tool install -g ToolBox` → a `toolbox` command on PATH, with the binary under `~/.dotnet/tools`)
   - or a self-contained single-file build (no .NET install needed), distributed as an MSI/MSIX on Windows, a `.deb` on Linux, or Homebrew on macOS.
2. **Register it with an agent**, either way:
   - stdio: `claude mcp add toolbox -- toolbox` (Claude starts its own copy each session)
   - HTTP: point the agent at `http://127.0.0.1:8080/mcp` (connects to the shared background host).
3. **Have the background host start automatically** (S6):
   - Linux: a **systemd *user*** unit (`~/.config/systemd/user/toolbox.service`)
   - Windows: a per-user startup entry or a Task Scheduler "at logon" task
   - macOS: a LaunchAgent.
4. **The GUI** (S2) reads `~/.local/share/ToolBox/host.json` to find that host and `admin-token` to control it.

**One trap to plan for:** if you made it a **Windows Service** or a **system-wide** systemd service, it would run as a *service account*, not as you. `LocalApplicationData` would then resolve to *that account's* folder (e.g. `C:\Windows\System32\config\systemprofile\AppData\Local`), and your GUI, looking in *your* AppData, would never find `host.json` or the token. That's why "one host **per user**" points toward a **per-user** startup mechanism (systemd *user* unit, logon task, LaunchAgent), not a machine-wide service. It's worth an ADR when S6 comes up.


---

# Answers — Round 5

## 1. What the Windows CI leg caught, traced step by step

> *Your question, summarised:* What happened when the new Windows check failed? What kind of test caught it, how did it catch it, and what exactly is the failing path?

### What happened, in one paragraph

PR #125 added `cross-platform` CI legs. On its first runs, two tests failed **only on Windows**, and only some of the time, with `IOException: The process cannot access the file 'desired-state.json' because it is being used by another process`. Nothing in the code changed. The same tests had passed hundreds of times on macOS and Linux. **Windows treats a file that's open for reading differently**, and the tests happened to hit that difference.

### What kind of test caught it

The failing tests (`ReconcileNotificationTests` and `ToolListChangedStdioTests`) are **integration tests**: they run the **real** `ToolsetReconcilerService` (with its real background loop on another thread) against a **real file** in a temp folder, with only the notifier faked.

That's the important part. **No test was written to look for this bug.** What caught it was the combination of:

1. tests that use the **real file system** instead of a fake one (a fake file system would behave the same on every OS and hide the difference), and
2. running those same tests on a **different operating system**.

So the new check didn't add a test; it added a new *environment* for the existing tests. That's why the matrix was worth building.

### The failing scenario, traced

Take `ReconcileWithNoChange_DoesNotNotify`. Its job is to prove that a reconcile where nothing changed sends **no** `tools/list_changed` notification. Here's the test, with the line that crashed marked:

```csharp
await rig.Service.StartAsync(default);              // starts the reconciler's background loop

rig.Service.RequestReconcile();                     // A: "reconcile now" (nothing changed)
File.WriteAllText(FilePath, File_(voxel: true));    // B: line 100, CRASHED HERE on Windows
rig.Service.RequestReconcile();                     // C: sentinel: a real change
```

The key detail: `RequestReconcile()` **doesn't do the work itself**. It just signals the background loop and returns immediately. So step A and step B overlap in time:

```mermaid
sequenceDiagram
    participant T as Test thread
    participant L as Reconciler loop (background thread)
    participant F as desired-state.json
    T->>L: A: RequestReconcile() (returns at once)
    L->>F: Load(): File.ReadAllText opens the file to READ
    T->>F: B: File.WriteAllText tries to open the same file to WRITE
    Note over F: macOS/Linux: allowed, both proceed
    Note over F: Windows: the reader's handle forbids writers → IOException
    L->>F: reader closes the file (microseconds later, too late)
```

Step by step:

1. **A.** The test asks for a reconcile. The background loop wakes up and calls `DesiredStateStore.Load()`, which runs `File.ReadAllText(Path)`.
2. `ReadAllText` **opens the file** for a few microseconds while it reads it.
3. **B.** Meanwhile the test thread has already moved on and calls `File.WriteAllText` on the **same file**.
4. **On macOS/Linux**, opening a file for writing while someone else is reading it is allowed. Both continue, and the test passes.
5. **On Windows**, a file opened the default way (`ReadAllText` shares **read** access only) **blocks other programs from writing to it** until it's closed. Step 3's write is refused, and the test crashes at line 100.

### Why it only failed sometimes

The reader holds the file open for **microseconds**. The crash only happens if the test's write lands **inside that tiny window**. Your check list proves it: `cross-platform (windows-latest) (push)` passed, and `(pull_request)` failed, on **the same code**. That's the signature of a **race condition**: the result depends on which thread gets there first, not on the code.

### Does it matter for real users?

Probably yes, which makes this more than a test problem. In real use:

- the **admin API** saves the file by writing a temp file and then renaming it over `desired-state.json` (`File.Move(..., overwrite: true)` in `DesiredStateStore.Save`);
- at the same moment, the **file watcher** (or a manual reconcile) can make the reconciler `Load()` the file.

On Windows, replacing a file that another handle has open for reading can fail the same way. So a GUI user on Windows could occasionally see a settings save fail for no visible reason. That's exactly the kind of "random" bug that's miserable to diagnose from a user report, and cheap to fix now.

### How it's usually fixed (for the issue you opened)

- **Readers** open the file with `FileShare.ReadWrite | FileShare.Delete`, meaning "I'm reading, but others may write, replace or delete it". That's the Windows equivalent of the Unix default.
- **Writers** retry briefly (a few attempts, a few milliseconds apart) when Windows reports the file is busy.
- **Tests** write the file the same way production does (temp file + rename), so they exercise the real path.

### The lesson

| Without the Windows leg | With it |
|---|---|
| The bug ships in v2 | Caught on the first CI run |
| A Windows user reports "settings sometimes don't save" | The exact file, line and exception are in a CI log |
| Hard to reproduce on a Mac | Reproduced automatically on every PR |

Three ideas worth keeping:

1. **Tests that touch real resources** (files, sockets, processes) are what reveal platform differences. Fakes hide them.
2. **A flaky test is a signal, not noise.** "Passed on push, failed on PR" pointed straight at a race.
3. **"Fire and forget" calls** (like `RequestReconcile()`) mean two threads can touch the same thing at once, even when the code reads as if it runs in order.



Questions:

1. When you do this:
```
     steps:
      - uses: actions/checkout@v4

      - name: Setup .NET
        uses: actions/setup-dotnet@v4
        with:
          global-json-file: global.json
```

The `uses: actions/checkout@v4` is going to be a predefined script from github right? What is that matrix that I am seeing, and how are we using it?

2. I noticed that you called `ReconcileNotificationTests` and `ToolListChangedStdioTests` integration tests. But then when I went to `ReconcileNotificationTests`, I see that it has a bunch of [Fact] items which I associate with Unit Tests. So how is this an integration test, and what is the 'lifecycle' and how do these two tests, get started up, ran, what are they testing, etc? It says that things are mocked, but I don't even know what is or is not mocked, or how that is being used.

3. I am realizing that I am actually really weak on these Integration Tests idea. Can you do a full walk through and investigation of the ReconcileNotificationTests file, show me the actual objects, how we are running things, what is getting ran, how it is doing the testing. Here I am looking for more of a walk through while using the ReconcileNotificationTests as a real example that can teach me about integration testing, and also teach me about dotnet testing, because right now I am looking at the file, and I don't even know how to read it, there is so many seemingly random things such as this `Eventually` and many subclasses, etc

4. Can we do the same thing now with ToolListChangedStdioTests?

5. One of the things that I have realized that I'm not very strong on is the asynchronous idea. I know that there is a thread pool that the runtime uses, and I also know that this is going to mean that the runtime has created a whole bunch of real threads on the operating system, and then it essentially allocates virtual threads to run, and then when we hit this thing which is called await, that means that we are giving back to the runtime the virtual thread that we are operating on. But I am always really confused about how asynchronous functions are actually working and why they are advantageous and how this allows me to be able to service tens of thousands of requests and how it is different than if we just stalled at those locations. Then also just how and when we're creating a new thread and how we need to dispose of things. Can you give me some actual shapes so that I can see what these different things look like and how we're going to be able to turn the function into a state machine and how that helps us with asynchronous operations?

I get the individual .NET primitives—async/await, Task, the ThreadPool, locks, and channels—but I struggle to keep a clear mental map of where execution actually runs, when a thread is truly blocked versus just suspended, and how high-level tasks map onto underlying threads and shared state.

6. I am also trying to be able to understand operating systems much better, and yesterday I was learning about how the threads are having a stack for both user space and kernel space. But then each of those threads are running in the same process, and the process is where the heap data lives. And so, from my understanding, the heap is going to be shared between all of the different threads. And the idea of the heap is that whenever we use the new operator in C#, that is when we are going to be creating these items, which are going to be stored in the heap location, wherever that actually is, and then accessed because I think we have a pointer to those. And so I'm looking at the testing and I see that we have a whole bunch of new operators, and I also know that when we are doing things like fakes and mocks and all of this, we are kind of playing with this idea of what and where different variables are allocated memory. And so can you show me some examples using this integration test to illustrate how different variables are either being stored in the heap or being stored in the stack of a particular thread? And use this as an example to teach me about this concept and how the different types of faking might impact this, or if it doesn't impact it at all. This is a little bit more open-ended because I'm trying to learn the concepts and make connections to other things, which in this case is trying to connect testing, operating systems, fakes/mocks, etc