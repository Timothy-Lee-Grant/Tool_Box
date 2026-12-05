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



1. Possible concern on my Linux computer:
```

timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ TOOLBOX_Host__Path=$PWD/src/ToolBox.Host/bin/Debug/net10.0/ToolBox.Host dotnet run --project src/ToolBox.Desktop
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
info: Microsoft.AspNetCore.Hosting.Diagnostics[1]
      Request starting HTTP/1.1 GET http://127.0.0.1:8080/health - - -
info: Microsoft.AspNetCore.Hosting.Diagnostics[1]
      Request starting HTTP/1.1 GET http://127.0.0.1:8080/health - - -
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[0]
      Executing endpoint 'HTTP: GET /health'
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[0]
      Executing endpoint 'HTTP: GET /health'
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[1]
      Setting HTTP status code 200.
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[1]
      Setting HTTP status code 200.
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[3]
      Writing value of type '<>f__AnonymousType7`6' as Json.
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[3]
      Writing value of type '<>f__AnonymousType7`6' as Json.
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[1]
      Executed endpoint 'HTTP: GET /health'
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[1]
      Executed endpoint 'HTTP: GET /health'
info: Microsoft.AspNetCore.Hosting.Diagnostics[2]
      Request finished HTTP/1.1 GET http://127.0.0.1:8080/health - 200 - application/json;+charset=utf-8 269.6177ms
info: Microsoft.AspNetCore.Hosting.Diagnostics[2]
      Request finished HTTP/1.1 GET http://127.0.0.1:8080/health - 200 - application/json;+charset=utf-8 271.1727ms
info: Microsoft.AspNetCore.Hosting.Diagnostics[1]
      Request starting HTTP/1.1 GET http://127.0.0.1:8095/api/v1/status - - -
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[0]
      Executing endpoint 'HTTP: GET /api/v1/status'
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[1]
      Setting HTTP status code 200.
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[3]
      Writing value of type '<>f__AnonymousType1`6' as Json.
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[1]
      Executed endpoint 'HTTP: GET /api/v1/status'
info: Microsoft.AspNetCore.Hosting.Diagnostics[2]
      Request finished HTTP/1.1 GET http://127.0.0.1:8095/api/v1/status - 200 - application/json;+charset=utf-8 38.5605ms
info: Microsoft.AspNetCore.Hosting.Diagnostics[1]
      Request starting HTTP/1.1 GET http://127.0.0.1:8080/health - - -
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[0]
      Executing endpoint 'HTTP: GET /health'
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[1]
      Setting HTTP status code 200.
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[3]
      Writing value of type '<>f__AnonymousType7`6' as Json.
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[1]
      Executed endpoint 'HTTP: GET /health'
info: Microsoft.AspNetCore.Hosting.Diagnostics[2]
      Request finished HTTP/1.1 GET http://127.0.0.1:8080/health - 200 - application/json;+charset=utf-8 11.9084ms
info: Microsoft.AspNetCore.Hosting.Diagnostics[1]
      Request starting HTTP/1.1 GET http://127.0.0.1:8095/api/v1/status - - -
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[0]
      Executing endpoint 'HTTP: GET /api/v1/status'
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[1]
      Setting HTTP status code 200.
info: Microsoft.AspNetCore.Http.Result.OkObjectResult[3]
      Writing value of type '<>f__AnonymousType1`6' as Json.
info: Microsoft.AspNetCore.Routing.EndpointMiddleware[1]
      Executed endpoint 'HTTP: GET /api/v1/status'
info: Microsoft.AspNetCore.Hosting.Diagnostics[2]
      Request finished HTTP/1.1 GET http://127.0.0.1:8095/api/v1/status - 200 - application/json;+charset=utf-8 2.2820ms
Unhandled exception. System.ArgumentOutOfRangeException: Index must be within the bounds of the List. (Parameter 'index')
   at System.Collections.Generic.List`1.Insert(Int32 index, T item)
   at System.Collections.ObjectModel.ObservableCollection`1.MoveItem(Int32 oldIndex, Int32 newIndex)
   at ToolBox.Desktop.Home.HomeViewModel.SyncRows(StatusDto status, DateTimeOffset now) in /home/timothy/Desktop/projects/Tool_Box/src/ToolBox.Desktop/Home/HomeViewModel.cs:line 282
   at ToolBox.Desktop.Home.HomeViewModel.ApplyPoll(HostConnectionResult conn, AdminResult status, CancellationToken ct, AdminResult failure) in /home/timothy/Desktop/projects/Tool_Box/src/ToolBox.Desktop/Home/HomeViewModel.cs:line 214
   at ToolBox.Desktop.Home.HomeViewModel.<>c__DisplayClass65_0.<PollOnceAsync>b__0() in /home/timothy/Desktop/projects/Tool_Box/src/ToolBox.Desktop/Home/HomeViewModel.cs:line 202
   at Avalonia.Threading.DispatcherOperation.InvokeCore()
   at Avalonia.Threading.CulturePreservingExecutionContext.CallbackWrapper(Object obj)
   at System.Threading.ExecutionContext.RunInternal(ExecutionContext executionContext, ContextCallback callback, Object state)
--- End of stack trace from previous location ---
   at System.Threading.ExecutionContext.RunInternal(ExecutionContext executionContext, ContextCallback callback, Object state)
   at Avalonia.Threading.DispatcherOperation.Execute()
   at Avalonia.Threading.Dispatcher.ExecuteJobsCore(Boolean fromExplicitBackgroundProcessingCallback)
   at Avalonia.X11.X11PlatformThreading.RunLoop(CancellationToken cancellationToken)
   at Avalonia.Threading.DispatcherFrame.Run(IControlledDispatcherImpl impl)
   at Avalonia.Threading.Dispatcher.PushFrame(DispatcherFrame frame)
   at Avalonia.Threading.Dispatcher.MainLoop(CancellationToken cancellationToken)
   at Avalonia.Controls.ApplicationLifetimes.ClassicDesktopStyleApplicationLifetime.StartCore(String[] args)
   at Avalonia.Controls.ApplicationLifetimes.ClassicDesktopStyleApplicationLifetime.Start(String[] args)
   at Avalonia.ClassicDesktopStyleApplicationLifetimeExtensions.StartWithClassicDesktopLifetime(AppBuilder builder, String[] args, Action`1 lifetimeBuilder)
   at ToolBox.Desktop.Program.Main(String[] args) in /home/timothy/Desktop/projects/Tool_Box/src/ToolBox.Desktop/Program.cs:line 32
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ 
```