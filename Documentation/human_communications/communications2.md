Dec 5, 2026

1. I am now trying to find out how I can run this on my linux computer. I now know that there is both the host and the gui and so I want to play around with starting these different applications on my computer because we have so many ways to do this: docker, local, gui, etc. Can you give me the commands to see this actually working and tell me how I am interacting with it? (this should be very brief. just the commands and the description of what is happenging).

2. Now lets dive into the end to end tests again. The communications1.md file was from last week, so I have forgotten diving into the code. Can you get me caught back up to speed on what we were doing and looking at for those tests?

---

# Answers — Dec 5

## 1. Running everything on Linux

Run all of these from the repo root (`~/Desktop/projects/Tool_Box`). Build once first:

```
dotnet build
```

**A. stdio host (what an agent does)**
```
dotnet run --project src/ToolBox.Host
```
It sits silently waiting for JSON-RPC on stdin. Nothing to see by hand: an agent (Claude Code, Inspector) starts it this way and talks through the pipes. Ctrl+C to quit. Easiest way to actually interact with it:
```
npx @modelcontextprotocol/inspector dotnet src/ToolBox.Host/bin/Debug/net10.0/ToolBox.Host.dll
```
Inspector starts the host as its child process and gives you a web page to list and call tools.

**B. HTTP host (in the foreground)**
```
dotnet run --project src/ToolBox.Host -- --transport http
curl http://127.0.0.1:8080/health
```
MCP on 8080, admin API on 8095. Logs print in your terminal. Point Inspector at `http://127.0.0.1:8080/mcp` (choose the Streamable HTTP transport).

**C. Background host (the one the GUI uses)**
```
nohup dotnet run --project src/ToolBox.Host -- --mode background > toolbox.log 2>&1 &
cat ~/.local/share/ToolBox/host.json
curl -H "Authorization: Bearer $(cat ~/.local/share/ToolBox/admin-token)" http://127.0.0.1:8095/api/v1/toolsets
curl -X POST -H "Authorization: Bearer $(cat ~/.local/share/ToolBox/admin-token)" http://127.0.0.1:8095/api/v1/shutdown
```
Same as B, plus the lock and `host.json`. The `curl` calls are you acting as the GUI: read the toolsets, then shut the host down.

**D. The GUI**
```
TOOLBOX_Host__Path=$PWD/src/ToolBox.Host/bin/Debug/net10.0/ToolBox.Host dotnet run --project src/ToolBox.Desktop
```
The GUI finds a running host through `host.json`, or its **Start** button launches one. `TOOLBOX_Host__Path` tells it where the host executable is, because in a source checkout the host isn't built next to the GUI. If you start the host yourself first (C), you can leave that variable off. ⚠️ The README says Linux is **not a supported GUI target** yet (ADR-030, mainly because of the tray icon). Avalonia should still open a window on a normal Ubuntu desktop, but expect rough edges.

**E. Docker**
```
docker compose up --build
curl http://localhost:8081/health
docker compose down
```
The host runs inside a container: MCP is published on 8081 (container port 8080), the viewer on 8090. There's no admin port, because inside the container the admin listener is loopback-only.

**F. Watch it build (works with B, C or E)**
```
cd viewer && python3 -m http.server 5500
```
Open `http://localhost:5500`, then call `place_box` through Inspector connected to that same host. Blocks appear live.

**G. The tests**
```
dotnet test
TOOLBOX_E2E=1 dotnet test tests/ToolBox.E2E.Tests
```
The first runs everything except the E2E tests. The second runs the E2E tests, and needs Docker running.

⚠️ **Don't run B, C and E at the same time.** They all want port 8080 (or the 8090 viewer port). The second one exits with code 3, or runs without a viewer.

---

## 2. Catching back up: where we were with the tests

### What we actually covered last time

Quick correction on the name first: last week's deep dive was on **integration tests**, not end-to-end ones. Here's the trail:

1. **The Windows CI race** (communications1, the second "Round 5"). The new Windows CI leg failed `ReconcileNotificationTests` sometimes. The cause: the test thread wrote `desired-state.json` while the reconciler's background loop was reading it, and Windows blocks a writer while a reader has the file open (macOS/Linux don't). Takeaway: **tests that touch real files, on more than one OS, find bugs that fakes hide.**
2. **How CI runs** (Round 6 Q1, Round 7). `uses:` runs a published action. A matrix copies one job per OS. A run ID is a permanent record, and `gh run rerun` adds an *attempt* to the same run, which is how you tell flaky from broken.
3. **`ReconcileNotificationTests`** (Round 6 Q2–Q3): a *narrow* integration test. The real reconciler service, gate, store, file and background thread, with fakes only at the edges (`CountingNotifier`, `FakeLifecycle`, `ManualClock`). Key tools: a fresh test instance per `[Fact]`, `MakeRig` as a hand-built composition root, `Eventually` to wait on another thread, and a *sentinel* change to prove something did **not** happen.
4. **`ToolListChangedStdioTests`** (Round 6 Q4): a *wide* integration test. The production DI composition, a real MCP SDK server and client, and real JSON-RPC, with only stdin/stdout swapped for two in-memory pipes. It waits on a semaphore instead of polling.
5. **The concepts underneath** (Round 6 Q5–Q6): async state machines, blocked vs. suspended, and stack vs. heap, all using those tests as the example.

The map we built:

```
unit                     narrow integration             wide integration              end-to-end
ToolsetReconcilerTests → ReconcileNotificationTests  → ToolListChangedStdioTests  → ToolBox.E2E.Tests
(one class)              (service + real file)          (real DI + SDK, pipes)        (real process / real container)
```

### The real E2E tests: the next step on that map

`tests/ToolBox.E2E.Tests` (ADR-025, added since we looked) is the far right of that map. These tests **don't create any Tool_Box object in memory**. They treat the program as a black box, from outside its process:

| Test | What it starts | What it checks |
|---|---|---|
| `BackgroundHostContractTests` | The **built host executable** as a child process in `--mode background` (`HostProcess.cs`) | The whole contract the GUI relies on, in order: `host.json` appears with real ports → `/health` answers → the token file exists → the admin API refuses a call without the token → toggling a toolset over the admin API changes what a real MCP client sees in `tools/list` → a second launch exits with code 4 → `POST /shutdown` gives exit code 0 and `host.json` is deleted |
| `DockerSmokeTests` | The **real Docker image** (`docker-compose.e2e.yml`) | Healthy, reports the right version, the DNS-rebinding guard holds (forged `Host` → 421, foreign `Origin` → 403), and a real MCP client lists tools through the published port |

Three details worth noticing before the deep dive:
- **`[E2EFact]`** is a custom version of `[Fact]` that marks itself *skipped* unless `TOOLBOX_E2E=1`. That keeps plain `dotnet test` fast and Docker-free. CI's separate `e2e` job sets the variable.
- **`HostProcess`** isolates the host completely: a temp folder for the lock, `host.json`, token and desired-state file (through `TOOLBOX_Instance__Dir` and related variables), and **port 0 for every door**. So the tests can't collide with a dev host you have running. Disposing it kills the whole process tree, so a failed test never leaves an orphan holding ports.
- They do exactly what you did by hand with `cat host.json` and `curl` in Q1, just automated. That's the clearest way to think about E2E: **a script of a real user's steps, with assertions.**

If you want, the next round can walk through `BackgroundHostContractTests` and `HostProcess.cs` line by line, the same way we did `ReconcileNotificationTests`.



1. I'm now trying to make sure that my understanding is correct about this project. So the host is going to be the server. Now that means that it is going to start up a server that is listening for requests. And now we are going to either have one of two separate things that we can have this server doing. The first one is that we are going to have it be communicating through standard input-output pipes. The second one is going to be communicating with it through HTTP. So let me go and investigate the input-output methodology first.

I know that this is going to be the one which the agent is going to start up as a child process, and that is how the agent is going to be able to communicate with it through the standard input-output. And so what I'm imagining is that we are going to need to edit the file, which is inside of the agent configurations, and tell it to point to a specific DLL, which is this host. And now that is how the host is going to be started up. And so the host is going to be a child process of the parent process, which is the terminal Claude process. And so now what is going to happen is that because we are going and communicating with it through standard input and output, Claude executable knows that this is an MCP server, and that means that it knows how to communicate with it. So it is going to start up and ask this MCP server through the input-output pipe for the tools that are provided by this MCP server. And my host, which was just started, is going to respond back with all of the tools and the descriptions. So in this case, there are no sockets and there are no ports or anything to do with that because we are using pipes. 

Now for the HTTP, this is going to be a normal server. And now I'm realizing that I know how we do servers for HTTP because we can just use Kestrel. But for the input-output method, we are still going to be a server. And so now we need to be a server for the specific input-output methodology. And I think that's what's going on when we are doing the with stdio server transport, registering that to the services. And so we're just using a pre-built-in library that will cause our application to act as a server for the input-output. But anyways, so the HTTP method is going to be a normal Kestrel service, and we're still going to need to do all of the more complex things for the HTTP, because that's what I'm seeing with all of this lock and all of these other configuration things like background mode and all of that. I think the reason why we didn't need to do that with the input output was because it is going to be started by the agent application process. And so we didn't need to worry about synchronization and all of this. But now, for the HTTP, this is going to be fundamentally different. So let me think about how and why it is going to be different.

The HTTP seems to be able to take in background or not background. And I know that that is a flag that I can set. And I'm trying to figure out what the advantage to having background on or off is and why we need that. And because we're using locks, I am obviously guessing that this is going to be something to do with synchronization. Now, I don't know if we are doing a in-process synchronization or if we are trying to do synchronization across multiple different processes, like trying to be able to make sure that we don't edit that same file. But anyways, I know that this means, and I know from the development as I was going along, that we are able to have multiple different hosts start up. And I guess that also makes sense if we have agents that start the host up. And so now we can have multiple different hosts, and all of those are their own application process. And so essentially I am just having multiple different servers all running on my computer. Now, I guess that is fine if I'm using pipes, but now let me think about the case that I am using HTTP, because that is going to use the sockets, and I know that I am going to need to not have any conflicts.

So if I am listening on a specific IP address and port, and then I am going to accept as things send me HTTP requests, that does indicate that there should only be one host application alive at a single time running on my machine. That is using the HTTP. Because otherwise I think it would be a conflict. But it's okay because we can have one single host, and then as all of the requests come in, it just dynamically assigns a ephemeral port to process that particular request that is coming in. But I want to make sure that I am thinking about this correct, that there's only going to be one HTTP host application running at a time. And how do we enforce that? And what does the background mean? 

And I also know that I am publishing within Docker as well. So there seems to be 3 separate methodologies by which I am able to interact with this project. I want to verify that it is 3 separate ways, and only 3 separate ways, so there's not another one that I'm missing. So the first way is just by giving the DLL to the agent configuration so that it starts it up and communicates with it through standard input and output, and that is able to be started up as many times as needed. And so I can have multiple instances of those. The second method is that I start the host on my own machine and it's running. Then my agent is going to communicate with it through HTTP, and I'm realizing that I don't really know how we register it at that point. But then the third way is that we are going to have Docker, and so I am going to have a container running on my local machine, and this container is going to be running my program, but if it is inside of the Docker, it needs to know that it's inside of Docker and bind to all of the ports and not loop back, because Docker will reject anything that's coming from outside from loopback. So it needs to have some way to determine and know that it's in Docker and choose that configuration. But I have no idea how it's knowing or choosing. I'm going to guess that it's environment variables. So if I have my Docker running and it's listening on all ports, then I need to register my MCP server host application to Claude in a different way, but it's also going to be using HTTP. So I need to tell it that information, and then it can communicate with it.

I am seeing that the viewer is a folder which is not even in my source folder. And so I am now thinking about how this is invoked, because I know that my tools are going to be instantiated by registering the service, and then the framework is going to start it. And so we have the host application that starts up, registers the tools, and that's how those are going to be instantiated. And one of those tools is Voxel World. So I'm guessing that all of that is going to be automatically created and instantiated when we enable that tool. But then the viewer is just going to be the user's way of being able to tap into that world which is already there and view it. So it is not creating the world itself, it's just a way to look at it. But now that I actually see this HTML file, I do see that it is going to have things such as clear world, but maybe that just means that it's going to be doing the rendering, so maybe it is completely passive. But then also that brings up a question of how the user is even going to be able to go into and utilize this index.html file, because they're probably not going to go into the code, right click it, and then open with a live server. So I'm trying to figure out how that would even be accomplished and how the user would interact with it.

Now, this thing which is called the core, that is just a library that exposes common functionality which is going to want to be used throughout all of the different applications or services. I'm not exactly sure why we separated and need the core as something separate and what that's exactly doing. 