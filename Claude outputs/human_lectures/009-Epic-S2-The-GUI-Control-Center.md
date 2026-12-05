2026_12_04_23_10-(Epic S2: The GUI Control Center)

# Epic S2: The GUI Control Center

**Epic #23 → milestone M4 (S2), issues A–I, PRs #143 through #156. Released as v2.0.0-alpha.**

This lecture covers the whole epic in one place, so you don't have to read eight separate ones. It has four parts:

1. **What changed:** the system before and after, and which issue did what.
2. **The concepts:** eleven ideas this epic used, each with the real code from your repo.
3. **What went wrong and what you caught:** the stories worth keeping.
4. **Check yourself:** questions to see whether it stuck.

Every code excerpt is copied from `next` as of commit `cb053ae`. The file path is above each one, so you can open the real thing.

---

## Part 1: What changed

### 1.1 Before and after

At v1.2.0 (end of S1), Tool_Box was a **headless host**. You controlled it with `curl` and a bearer token:

```
BEFORE (v1.2.0)

  you ──curl + token──▶ ToolBox.Host ──MCP──▶ AI clients
                         (background mode, host.json, admin API)
```

At v2.0.0-alpha, there's a **second program**, the desktop GUI. It does everything you used `curl` for, plus starting and stopping the host:

```
AFTER (v2.0.0-alpha)

  ┌──────────────────────── your user account ────────────────────────┐
  │                                                                    │
  │  ToolBox.Desktop (GUI)                  ToolBox.Host (background)  │
  │  ┌──────────────────────┐   spawns     ┌────────────────────────┐ │
  │  │ Home page (rows)     │ ───────────▶ │ MCP port  (/mcp,/health)│◀── AI clients
  │  │ Toolset pages        │              │ Admin port (/api/v1/*)  │ │
  │  │ Tray icon            │ ──HTTP+token▶│                        │ │
  │  │ Single-instance pipe │   (loopback) └────────────────────────┘ │
  │  └──────────────────────┘                   │ writes              │
  │         │ reads                             ▼                     │
  │         └──────────────▶  LocalApplicationData/ToolBox/           │
  │                             host.json      (where the host is)    │
  │                             instance.lock  (one host per user)    │
  │                             admin-token    (the bearer token)     │
  │                             desired-state.json (on/off intents)   │
  │                             ToolBox.Desktop.<user>.lock (one GUI) │
  └────────────────────────────────────────────────────────────────────┘
```

The most important fact in that picture: **the GUI and the host are two separate processes, and they only talk over HTTP.** The GUI has no back door into the host. That one rule (ADR-026) shaped almost every other decision in the epic.

### 1.2 The issue map

| Issue | What it built | PR(s) | ADR |
|---|---|---|---|
| **A** #133 | Avalonia 12 skeleton, empty window, architecture test | #143 | 026 |
| **B** #134 | Host side: admin API returns `id`, `name`, `description` | #145 | none |
| **C** #135 | GUI connection layer: find the host, read the token, call the API | #146, #147 (CI) | 027 |
| **D** #136 | Home page: rows, switches, live polling, banner | #149 | 028 |
| **E** #137 | Start and stop the host from the GUI | #151, #150 (CI) | 029 |
| **F** #138 | Tray icon, close-to-tray, single instance | #152 | 030 |
| **G** #139 | Per-toolset pages, settings editor, RAG stub | #153 | none |
| **I** #140 | v2.0.0-alpha prep: version, README, screenshot | #155, #156 (CI) | none |
| *(H moved to S4: the agent panel)* | | | |

Plus one CI fix along the way: #148 (timeout and a lighter ARM toolchain install).

### 1.3 The layers inside the GUI

`src/ToolBox.Desktop` is about 2,200 lines. Here's how it's organised, from the bottom (talks to the host) to the top (talks to you):

```
ToolBox.Desktop
│
├── Connection/        ◀── "how do I reach the host?"        (CODEOWNERS: reads the token)
│   ├── HostLocator        read host.json → check loopback → probe /health
│   ├── LoopbackUrl        the security check on URLs
│   ├── AdminClient        typed HTTP calls, token per request, 401 retry
│   ├── AdminResult        the result type (Ok / Accepted / Conflict / Problem / ...)
│   └── HostLauncher       spawn ToolBox.Host --mode background
│
├── Home/              ◀── "what's the state right now?"
│   ├── IHostConnection    seam: "give me a client, or tell me why not"
│   ├── HomeViewModel      the poll loop, the banner, the toggle flow
│   ├── ToolsetRowViewModel  one row: state, pending, pinned, stale
│   └── ObservableObject   INotifyPropertyChanged + RelayCommand (hand-written MVVM)
│
├── Pages/             ◀── "show me one toolset"
│   ├── PageRegistry       id → page factory, generic page as fallback
│   ├── GenericToolsetPageViewModel  settings editor (dirty/clean, Reload)
│   └── RagComingSoonPageViewModel   static stub
│
├── Tray/              ◀── "live in the background"            (CODEOWNERS: opens a pipe)
│   ├── SingleInstance     lock file + named pipe
│   └── TrayController     Open / Stop host / Quit
│
├── MainWindow(.axaml.cs)  close-vs-hide, visibility → polling
├── MainWindowViewModel    CurrentPage navigation, StopHostAsync
├── App.axaml.cs           wires everything together at startup
└── Program.cs             single-instance claim BEFORE Avalonia starts
```

Notice the direction: lower layers know nothing about higher ones. `Connection/` has no Avalonia types at all, and `HomeViewModel` has no window. That's what made most of this testable without a screen.

---

## Part 2: The concepts

### Concept 1: The GUI is just another client

**ADR-026: Desktop references `ToolBox.Core` only. Never Host, never a toolset.**

It would have been easy to let the GUI call the host's C# classes directly. Same solution, same language. But then:
- the GUI could only control a host running **inside the same process**, and
- every internal change in Host could break the GUI silently.

Instead, the GUI talks to the host exactly the way `curl` did: HTTP to the admin API. The boundary is **enforced by a test**, not by good intentions. `ArchitectureTests` (layer 0) fails the build if `ToolBox.Desktop` references any `ToolBox.*` assembly other than Core. It checks both the compiled assembly and the `.csproj`, because the compiler drops unused references, so reflection alone would miss them.

**The cost:** Desktop can't reuse Host's `AdminToolsetView` type (it's `internal` to Host anyway), so it declares its own copy:

```
Host side                              Desktop side
AdminToolsetView (internal record)     AdminToolsetDto (public record)
  Id, Name, Description,                 Id, Name, Description,
  Desired, Effective, Actual,            Desired, Effective, Actual,
  Reason, PinnedBy, Settings             Reason, PinnedBy, Settings
          │                                       ▲
          └──── JSON over HTTP ───────────────────┘
                 nothing in the compiler keeps these in sync
```

**What keeps them in sync, then?** The **real-Host contract test** in `Desktop.Tests` (from C). It starts the actual host as a child process, calls the API through the actual `AdminClient`, and asserts the fields the GUI reads. If someone renames a field in Host, the contract test fails. This is the standard trade in distributed systems: **you give up compile-time safety at a boundary, and you buy it back with a contract test.**

**Issue B (#134) was the host side of this.** The GUI needed display names, so the admin API had to return them. The interesting part was **where the names come from**:

```csharp
// src/ToolBox.Host/DesiredRosterSource.cs  (Describe)
// Name and description come from the catalog: it is the registry of what exists, and holds
// Id + Name + Description together (ToolsetDescriptor has no id to join on).
```

Claude first argued for the catalog with a **wrong reason**: "descriptors are only registered for enabled toolsets." You caught it. ADR-018 replaced that rule, and every toolset is registered. The conclusion was still right, for a better reason: the catalog is *the list of what exists*. Keep this habit: **when an agent's reasoning contradicts an ADR, the ADR wins until someone changes it on purpose.**

---

### Concept 2: Trust the hint, verify the hint

How does the GUI find the host? The host picks its ports when it starts (they aren't fixed), so the GUI can't hard-code them. ADR-024 (from S1) answered this with `host.json`, a small file the host writes saying "I'm at these URLs."

But a file is just a file. **Anything running as you can rewrite it.** So the GUI treats `host.json` as a **hint** and verifies it in three steps:

```csharp
// src/ToolBox.Desktop/Connection/HostLocator.cs
public async Task<HostState> LocateAsync()
{
    HostInfo? info = HostInfoFile.TryRead(_directory);
    if (info is null)
        return new HostNotRunning($"No {HostInfoFile.FileName} in {_directory}.");

    // Validate BEFORE any request: a tampered file must not make us connect (or send a token) anywhere else.
    if (!LoopbackUrl.TryParse(info.McpUrl, out Uri? mcp) || !LoopbackUrl.TryParse(info.AdminUrl, out Uri? admin))
        return new HostNotRunning($"{HostInfoFile.FileName} lists a URL that is not a loopback address; ignored.");

    if (!await _probe(info))
        return new HostNotRunning($"{HostInfoFile.FileName} exists but the host did not answer /health (stale file or still starting).");

    return new HostRunning(info, mcp, admin);
}
```

As a shape:

```
host.json ──▶ [1] does it exist?        no  → NotRunning
              [2] are both URLs loopback? no → NotRunning   (security)
              [3] does /health answer?   no  → NotRunning   (stale file: host crashed)
              yes to all              → HostRunning(info, mcpUrl, adminUrl)
```

**Why step 2 matters (ADR-027):** the GUI sends the admin **bearer token** to the admin URL. If malware rewrote `host.json` to say `"adminUrl": "http://evil.example:80"`, a naive GUI would send your token there. `LoopbackUrl` stops that:

```csharp
// src/ToolBox.Desktop/Connection/LoopbackUrl.cs
if (parsed.Scheme != Uri.UriSchemeHttp) return false;
if (parsed.UserInfo.Length > 0) return false;
if (parsed.Host is not ("127.0.0.1" or "[::1]")) return false;
if (parsed.IsDefaultPort || parsed.Port <= 0) return false;
```

Two details worth understanding:
- **`localhost` is rejected.** That surprises people. `localhost` is a *name*, and names are resolved (hosts file, DNS settings). `127.0.0.1` is an *address* and can't be redirected. The host only ever writes the address forms, so the GUI accepts only those. And the real-Host contract test proves the host really does write them: if it ever wrote `localhost`, the test would fail with `NotRunning`.
- **It's the mirror image of ADR-021.** In S1 you protected the **server** from foreign `Host` and `Origin` headers (DNS rebinding). ADR-027 protects the **client** from being pointed at a foreign server. Same threat, both ends covered.

`AdminClient` checks the URL **again** in its constructor and turns off redirects (`AllowAutoRedirect = false`), so a loopback server can't bounce the token elsewhere either. That's **defence in depth**: no single check is trusted to be the only one.

---

### Concept 3: Result types instead of exceptions

Every admin call can end in many ways. Some are **expected** (the toolset is pinned: 409; the host is restarting: unreachable). Some are **bugs** (a 500, a body that won't parse). C# gives you two ways to report them: throw an exception, or return a value.

ADR-027 chose **values** for everything expected:

```csharp
// src/ToolBox.Desktop/Connection/AdminResult.cs  (condensed)
public abstract record AdminResult;
public sealed record AdminOk<T>(T Value)               : AdminResult;  // 200, body parsed
public sealed record AdminAccepted                     : AdminResult;  // 202: intent recorded
public sealed record AdminNoContent                    : AdminResult;  // 204: token rotated
public sealed record AdminConflict(ProblemInfo Problem): AdminResult;  // 409: e.g. pinned
public sealed record AdminProblem(ProblemInfo Problem) : AdminResult;  // anything else, or unparseable
public sealed record AdminUnauthorized                 : AdminResult;  // 401 twice
public sealed record AdminUnreachable(string Reason)   : AdminResult;  // refused, reset, timeout
public sealed record AdminTokenUnavailable(string TokenPath) : AdminResult;  // can't read the token
```

As a shape, this is a **closed set of outcomes**, and the caller handles each with a `switch`:

```
AdminResult
├── success:  Ok<T> | Accepted | NoContent
├── expected: Conflict | Unauthorized | Unreachable | TokenUnavailable
└── surprise: Problem    ← never silently treated as success
```

**Why not exceptions?** Exceptions are for things the caller *can't reasonably plan for*. A pinned toolset is a normal day. With exceptions, every view model would wrap every call in `try/catch`, and forgetting one would crash the GUI. With a result type, the compiler steers you toward the `switch`, and the UI renders each case. You can see this in `HomeViewModel.ApplyPoll`, which maps outcomes to banner text with pattern matching:

```csharp
// src/ToolBox.Desktop/Home/HomeViewModel.cs
switch (conn, status ?? failure)
{
    case (HostUnavailable u, _):     SetBanner(BannerKind.NotRunning, "Tool_Box is not running", u.Reason); break;
    case (_, AdminTokenUnavailable t): SetBanner(BannerKind.TokenUnavailable, "Can't read the admin token", t.Message); break;
    case (_, AdminUnauthorized):     SetBanner(BannerKind.Unauthorized, "The host refused the admin token", ...); break;
    case (_, AdminUnreachable r):    SetBanner(BannerKind.Unreachable, "Can't reach Tool_Box", r.Reason); break;
    ...
}
```

That's a **tuple pattern**: it matches on two values at once (the connection state and the API result).

**Now the heart of the client.** `SendAsync` in `AdminClient` is 40 lines, and nearly every line is a decision you made in the discussions:

```csharp
// src/ToolBox.Desktop/Connection/AdminClient.cs
for (int attempt = 0; ; attempt++)
{
    string? token = _tokens.Read();                                   // [a] read every time, never cached
    if (token is null) return new AdminTokenUnavailable(_tokens.Path); //     path only, never contents

    using var request = new HttpRequestMessage(method, path);
    request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
    ...
    try
    {
        using HttpResponseMessage response = await _http.SendAsync(request, ct);

        if (response.StatusCode == HttpStatusCode.Unauthorized)
        {
            if (attempt == 0) continue;     // [b] maybe the token was rotated: re-read, try once more
            return new AdminUnauthorized();
        }
        ...
    }
    catch (HttpRequestException ex)
    {
        return new AdminUnreachable(ex.GetType().Name); // [c] not ex.Message: keep URLs and headers out
    }
    catch (OperationCanceledException) when (!ct.IsCancellationRequested)
    {
        return new AdminUnreachable("The request timed out.");   // [d] timeout ≠ cancel
    }
}
```

- **[a] The token is read on every request.** It's a tiny file read. In exchange, rotating the token (`POST /token/rotate`, which kills the old token instantly) can never leave the GUI holding a stale copy.
- **[b] One retry on 401, never a loop.** A 401 means "nothing ran", so retrying is safe. A second 401 is a real answer.
- **[c] No exception messages in the result.** An `HttpRequestException` message can include the URL. The reason text ends up in tooltips, so it carries only the exception's *type name*.
- **[d] Telling cancellation apart from timeout.** This is the subtle one. In .NET, an `HttpClient` timeout and a caller's cancellation **both** throw `TaskCanceledException` (a subclass of `OperationCanceledException`). The `when` clause is an **exception filter**: the `catch` only runs if the condition is true. So:

```
OperationCanceledException thrown
├── ct.IsCancellationRequested == true   → filter false → exception propagates
│     (the caller cancelled: e.g. the window closed. Don't pretend the host is down.)
└── ct.IsCancellationRequested == false  → filter true  → AdminUnreachable("timed out")
      (nobody cancelled, so it must be HttpClient's own timeout)
```

You asked for this test in C's discussion, and it's one of the most common bugs in .NET HTTP code.

Last detail: **one shared `HttpClient` with a 5-second timeout.** The default timeout is 100 seconds, which is useless for a GUI polling a process on your own machine. And creating a new `HttpClient` per call is a classic .NET mistake: each one opens new connections, and on Windows the closed sockets linger in `TIME_WAIT` until the system runs out of ports.

---

### Concept 4: Polling, done carefully

The home page shows live state. There are two ways to get it:
- **Push:** the host tells the GUI when something changes (a stream or a socket).
- **Pull (polling):** the GUI asks every so often.

You already met this choice in S1. The admin API is plain request/response HTTP with no stream, so S2 polls: `GET /status` every 2 seconds (ADR-028). Polling is simple, but doing it **correctly** takes five rules. Here's each one in your code.

**Rule 1: Time is injected.** `HomeViewModel` doesn't own a UI timer. It takes a `TimeProvider`:

```csharp
// src/ToolBox.Desktop/Home/HomeViewModel.cs  (SetVisible)
_timer = _time.CreateTimer(_ => _ = PollAsync(), null, PollInterval, PollInterval);
```

In production `_time` is `TimeProvider.System` (the real clock). In tests it's `FakeTimeProvider`, and the test calls `fake.Advance(TimeSpan.FromSeconds(2))` to make the timer fire instantly. That's how a test can check "polls every 2 s" and "pending clears after 10 s" in milliseconds, with no `Thread.Sleep`. **If code depends on the clock, inject the clock.**

**Rule 2: Poll only while visible.** Polling a hidden window wastes requests and battery:

```csharp
// src/ToolBox.Desktop/MainWindow.axaml.cs
private void UpdateVisibility() =>
    (DataContext as MainWindowViewModel)?.Home.SetVisible(IsVisible && WindowState != WindowState.Minimized);
```

The window only *reports* visibility. The view model decides what that means (start the timer, or stop it and cancel any in-flight poll). Later, F's tray "hide" got the no-polling behaviour **for free**, because hiding sets `IsVisible = false`.

**Rule 3: Polls never overlap.** If the host is slow and a poll takes 3 s, the 2 s timer fires again mid-poll. Two responses could then arrive **out of order**, and an older state would overwrite a newer one. The guard:

```csharp
// src/ToolBox.Desktop/Home/HomeViewModel.cs
public async Task PollAsync(bool queueIfBusy = false)
{
    if (Interlocked.CompareExchange(ref _inFlight, 1, 0) != 0)   // atomically: if 0, set to 1
    {
        if (queueIfBusy) _pollAgain = true;                      // the post-toggle poll asks to be queued once
        return;                                                  // a timer tick is just skipped
    }
    try
    {
        do { _pollAgain = false; await PollOnceAsync(); }
        while (_pollAgain && CanPoll);
    }
    finally { Interlocked.Exchange(ref _inFlight, 0); }
}
```

`Interlocked.CompareExchange(ref x, new, expected)` is an **atomic** "check and set" done by the CPU in one step: "if `x` is `expected`, set it to `new`, and tell me what it was." Two threads can't both see 0 and both set 1. A plain `if (_inFlight == 0) _inFlight = 1;` has a gap between the check and the set, and two timer threads could both slip through it. This is the smallest example of a **race condition** and its fix you'll find anywhere.

**Rule 4: Results go back to the UI thread.** The timer fires on a thread-pool thread. But Avalonia (like every desktop UI framework) only lets **the UI thread** touch controls and their bound collections. So the poll does its network work on the background thread, then hands the result over:

```csharp
_post(() => ApplyPoll(conn, status, ct, failure: null));
```

`_post` is injected too. The app passes `a => Dispatcher.UIThread.Post(a)` (see `App.axaml.cs`), and tests pass `a => a()`, which runs immediately on the test thread. The same trick as the clock: **inject anything that ties you to a runtime environment.**

**Rule 5: Dim, don't clear.** When the host is unreachable (say it's restarting), the rows stay on screen, dimmed (`RowOpacity => IsStale ? 0.5 : 1.0`) and not clickable. Only the banner changes. Clearing them would make the page flicker empty on every hiccup.

**One more design point:** rows are matched **by id and updated in place** (`SyncRows` uses `Rows.Insert`, `Rows.Move` and `row.Update(dto)`), not rebuilt each poll. Rebuilding would recreate every switch every 2 s, losing focus and hover state.

---

### Concept 5: Intent versus reality, in the UI

S1 established that a write is an **intent** (ADR-020): `PUT /toolsets/{id}/enabled` returns **202 Accepted**, which means "recorded", not "done". The reconciler applies it later. S2 had to show that honestly. The rule was "**never optimistic**": the switch never claims a state the host hasn't confirmed.

Each row runs a small **state machine**:

```
           click (CanToggle)
  settled ─────────────────────▶ PENDING (target = on/off)
   ▲  ▲                           │  switch disabled, shows "starting"/"stopping"
   │  │                           │
   │  │   poll: Actual == target  │
   │  └───────────────────────────┤
   │      poll: Actual == failed, │
   │      after Actual moved      │
   │                              │
   └──── 10 s pass (PendingTimeout) → settled + note "The host did not change state."
```

```csharp
// src/ToolBox.Desktop/Home/ToolsetRowViewModel.cs  (Update, when a poll arrives)
if (_pendingTarget is bool target)
{
    if (dto.Actual != _actualAtRequest) _seenOther = true;
    string settled = target ? "on" : "off";
    if (dto.Actual == settled || (dto.Actual == "failed" && _seenOther))
        _pendingTarget = null;
    else if (now - _pendingSince >= HomeViewModel.PendingTimeout)
    {
        _pendingTarget = null;
        Note = "The host did not change state.";
    }
}
```

And the switch's displayed value:

```csharp
public bool IsOn => _pendingTarget ?? (Actual is "on" or "starting");
public bool CanToggle => !IsPinned && !IsPending && !IsStale;
```

`??` is the **null-coalescing operator**: "use the left value unless it's null." While pending, the switch shows what you asked for. Otherwise it shows what the host reports.

Why the `_seenOther` check on `failed`? If a toolset was *already* failed and you click "on", the very first poll might still say `failed` (the host hasn't picked up the intent yet). Without `_seenOther`, the row would end its pending state on stale information. It only accepts `failed` as an answer once the state has **visibly moved** since the click.

**The settings editor (G) applies the same idea to text.** The trickiest rule: **a poll must never overwrite text you're typing.**

```
editor state                            when a poll brings new server settings
──────────────────────────────────────────────────────────────────────────────────
clean (text == last confirmed copy)  →  load the server copy into the editor
dirty, and text matches server copy  →  "Applied."  (your save landed)
dirty, and server copy differs       →  notice "changed on the server" + Reload button
```

```csharp
// src/ToolBox.Desktop/Pages/GenericToolsetPageViewModel.cs
_serverJson = Row.SettingsJson;
if (!IsDirty)
    Load(_serverJson);
else if (Normalize(_text) == _serverJson)
{
    Load(_serverJson); // our own save landed (maybe formatted differently)
    Status = "Applied.";
}
else
    ServerChanged = _serverJson != _baseline;
```

`Normalize` reformats your JSON the way the server does, so `{"a":1}` and `{ "a": 1 }` count as the same. And notice the two different status messages after a save: **"Saved, applying…"** (the 202 came back) and **"Applied."** (a later poll confirmed it). That gap between the two messages is ADR-020, made visible.

---

### Concept 6: MVVM in Avalonia

**MVVM** (Model–View–ViewModel) is the standard pattern for desktop UIs in .NET (WPF, WinUI, MAUI, Avalonia). As a shape:

```
View (.axaml)            ViewModel (.cs)               Model / services
─────────────            ───────────────               ────────────────
<ToggleSwitch            ToolsetRowViewModel           IAdminClient
  IsChecked="{Binding      .IsOn                         .SetEnabledAsync(...)
             IsOn}"        .ToggleCommand  ──calls──▶
  Command="{Binding      raises PropertyChanged
           ToggleCommand}"   when IsOn changes
  />
        ▲                         │
        └──── binding engine ─────┘
         re-reads IsOn when notified
```

- The **View** is markup. It knows nothing about HTTP.
- The **ViewModel** is plain C# holding state and commands. It knows nothing about pixels, which is **why it's testable without a window**.
- **Bindings** connect them. The view model announces changes through `INotifyPropertyChanged`.

Your project hand-wrote the two small pieces MVVM needs, instead of pulling in a library:

```csharp
// src/ToolBox.Desktop/Home/ObservableObject.cs
protected bool Set<T>(ref T field, T value, [CallerMemberName] string? name = null)
{
    if (EqualityComparer<T>.Default.Equals(field, value)) return false;   // no change, no event
    field = value;
    Raise(name);                                                           // tell the bindings
    return true;
}

public sealed class RelayCommand(Action execute, Func<bool> canExecute) : ICommand
{
    public event EventHandler? CanExecuteChanged;
    public bool CanExecute(object? parameter) => canExecute();
    public void Execute(object? parameter) => execute();
    public void RaiseCanExecuteChanged() => CanExecuteChanged?.Invoke(this, EventArgs.Empty);
}
```

`[CallerMemberName]` makes the compiler fill in the calling property's name, so `Set(ref _banner, value)` inside the `Banner` setter raises `"Banner"` with no string typed by hand.

`RelayCommand` is how **"pinned toggle is not clickable"** works. `CanToggle` returns false, the command's `CanExecute` returns false, and Avalonia **disables the control by itself**. The view never checks "is it pinned?"

**Compiled bindings** (ADR-026): every `.axaml` file declares `x:DataType="...ViewModel"`, so a typo in `{Binding IsOn}` is a **build error**, not a silent blank at runtime.

**Navigation (G)** is just a property. `MainWindowViewModel.CurrentPage` is `null` for home, or a page view model. The window uses **DataTemplates** ("for a `GenericToolsetPageViewModel`, show `GenericToolsetPageView`") to pick the matching view. And the **registry** decides which view model to create:

```csharp
// src/ToolBox.Desktop/Pages/PageRegistry.cs
public PageViewModel Create(string id, ToolsetRowViewModel? row, PageContext context)
{
    if (_pages.TryGetValue(id, out var factory)) return factory(row, context);
    if (row is null) throw new ArgumentException(...);
    return new GenericToolsetPageViewModel(row, context);   // explicit fallback
}
```

This is the **registry pattern with a default**. A brand-new toolset gets a working page on day one, and S3's voxel page will be **one `Register` line plus one DataTemplate**. The RAG stub is registered under `"rag"`, and S5 replaces it by registering the real page under the same id. That's the **open/closed principle** in practice: open to new pages, closed to edits of the existing code.

---

### Concept 7: Processes: spawning, surviving, and stopping

E was the first time the GUI **starts another program** (ADR-029). Three questions mattered: what it runs, how it runs it, and what happens when the GUI exits.

**What it runs.** `HostPathResolver` checks the `TOOLBOX_Host__Path` environment variable first (for dev), then looks next to the GUI executable:

```csharp
// src/ToolBox.Desktop/Connection/HostLauncher.cs
if (!string.IsNullOrWhiteSpace(configuredPath))
{
    string p = configuredPath.Trim();
    return fileExists(p) ? ToCommand(p) : null; // A configured path that is missing is an error, never a silent fallback.
}
foreach (string name in new[] { "ToolBox.Host.exe", "ToolBox.Host", "ToolBox.Host.dll" }) ...
```

A `.dll` runs as `dotnet <dll>`. The **trust model**: whoever controls the GUI's environment chooses what it executes. That's the same trust as your own shell, so it's acceptable, but the resolved path is **always shown** in the "Starting…" and error text, so nothing runs invisibly.

**How it runs it.**

```csharp
var psi = new ProcessStartInfo(command.FileName)
{
    UseShellExecute = false,       // run the file directly, no shell interpreting anything
    CreateNoWindow = true,         // no console window popping up on Windows
    // Deliberately NO redirection: no pipe for us to leave open when the GUI exits.
    RedirectStandardOutput = false,
    RedirectStandardError = false,
    RedirectStandardInput = false,
};
foreach (string a in command.LeadingArguments) psi.ArgumentList.Add(a);
psi.ArgumentList.Add("--mode");
psi.ArgumentList.Add("background");
```

Two lessons are packed in here:
- **`ArgumentList`, never one joined string.** Each argument is passed separately, so a path with spaces or quotes can't be mis-split into extra arguments. It's the process-spawning version of "use parameterised SQL, not string concatenation."
- **No redirected pipes.** If the GUI captured the host's output through a pipe and then exited, the pipe's reading end would close. On the host's next log write, the OS reports a broken pipe, and the host can die. Your requirement was "closing the GUI never stops the host," so the GUI **holds no pipe at all**. Claude's first idea was to read the pipes and then let go. You chose to never open them.

**Exit codes as a protocol.** Since the GUI reads no output, how does it know why a start failed? Your host already used exit codes for exactly this (ADR-024):

```
exit 2 → bad mode or transport   → "refused to start"
exit 3 → a port is taken         → "a port is already taken"
exit 4 → another host holds the lock → NOT an error: connect to that one
other  → "exited with code N before it was ready"
```

```csharp
if (!lockHeldByOther && child.HasExited)
{
    int code = child.ExitCode;
    if (code != AlreadyRunningExitCode)
        return new LaunchFailed(DescribeExit(code, _command.DisplayPath), _command.DisplayPath);
    lockHeldByOther = true;   // keep polling for the OTHER host's host.json
}
if (await _locator.LocateAsync() is HostRunning running)
    return lockHeldByOther ? new LaunchAlreadyRunning(running) : new LaunchStarted(running);
```

That's why two GUIs clicking Start at the same moment is safe: **the host's own lock decides the race**, the loser exits 4, and both GUIs end up connected to the winner. The GUI needs no lock of its own for this.

**Stopping: `/shutdown`, never kill.** "Quit and stop host" calls `POST /shutdown`. The GUI never kills the host by process ID, because a kill skips the host's shutdown hooks (saving desired state). Test code is allowed a kill **in cleanup**, as a fallback, so a failing test never leaves a stray host holding the lock. Product code never is.

**The dev trap: process groups.** On macOS and Linux, when you start the GUI with `dotnet run` in a terminal, the host it spawns joins the **same process group**. Ctrl+C sends `SIGINT` to the **whole group**, so it kills the host too. In production (GUI launched from Finder) this doesn't happen. That's why the manual check said "close the window, don't press Ctrl+C."

---

### Concept 8: Window lifecycle versus app lifecycle

Before F, closing the window closed the app. With a tray, those have to become **two different things**:

```
event                              before F        after F (tray exists)
──────────────────────────────────────────────────────────────────────────
click the window's X               app exits       window hides, app lives in the tray
Tray → Quit / File → Quit          (n/a)           app exits, host keeps running
Cmd-Q, app shutdown, OS shutdown   app exits       app exits   ← must NOT be swallowed
no tray available (e.g. Linux)     app exits       app exits   ← fallback
```

The code that tells "the user clicked X" apart from everything else:

```csharp
// src/ToolBox.Desktop/MainWindow.axaml.cs
private void OnClosing(object? sender, WindowClosingEventArgs e)
{
    if (CloseToTray && !_quitting && e.CloseReason == WindowCloseReason.WindowClosing)
    {
        e.Cancel = true;   // veto the close...
        Hide();            // ...and hide instead
    }
}
```

**`e.Cancel = true`** is the general pattern: the `Closing` event lets a handler **veto** a close. The danger is vetoing too much. An app that swallows the OS shutdown request delays the user's logout. So it vetoes only one specific `CloseReason`, plus a `_quitting` flag for its own Quit.

And the app-level half, in `App.axaml.cs`:

```csharp
var tray = new TrayController(window);
if (tray.TryAttach(this))
{
    desktop.ShutdownMode = ShutdownMode.OnExplicitShutdown;   // live with no visible window
    desktop.Exit += (_, _) => tray.Dispose();
}
```

`ShutdownMode` is the framework's rule for when the app ends. The default is "when the last window closes." With a tray, the app must outlive its window, so it switches to "only when someone calls `Shutdown()`." But **only if the tray was really created**. Otherwise you'd get an invisible process with no way to quit it.

---

### Concept 9: Single instance: a lock and a doorbell

With close-to-tray, launching the GUI a second time would create a **second** window and a **second** poller. F made the second launch bring the first one to the front instead. That needs two separate mechanisms (ADR-030):

```
Mechanism         Question it answers              Implementation
──────────────────────────────────────────────────────────────────────────────
the LOCK          "Am I the first instance?"       exclusive lock file (FileShare.None)
the DOORBELL      "How do I wake the first one?"   named pipe, one fixed message
```

```csharp
// src/ToolBox.Desktop/Program.cs  — runs BEFORE Avalonia starts
SingleInstance = Tray.SingleInstance.TryClaim(Tray.SingleInstance.DefaultName(), Tray.SingleInstance.DefaultLockDir());
if (SingleInstance is null)
{
    // Another GUI is running: ask it to come to the front, then leave. No window, no second poller.
    Tray.SingleInstance.SignalAsync(Tray.SingleInstance.DefaultName(), TimeSpan.FromSeconds(3)).GetAwaiter().GetResult();
    return 0;
}
```

**Why a lock file?** Opening a file with `FileShare.None` is **atomic at the OS level**. If two processes try in the same millisecond, exactly one wins. And if the winner crashes, the OS releases the lock automatically, so a leftover file never blocks you. It's the same idea as the host's `instance.lock` from S1, applied to the GUI.

**Why not just the pipe?** On macOS and Linux, a .NET "named pipe" is really a **Unix domain socket**: a special file in `$TMPDIR`. Socket files can be left behind after a crash, and "create it if it doesn't exist" isn't a reliable race-decider across OSes. So the lock decides, and the pipe only carries the message.

**The doorbell's security rules.** Any process running as you can connect to the pipe, so it must be boring on purpose:

```csharp
// src/ToolBox.Desktop/Tray/SingleInstance.cs
new NamedPipeServerStream(_pipeName, PipeDirection.In, 2, PipeTransmissionMode.Byte,
                          PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);

private static async Task<bool> IsActivateAsync(Stream s, CancellationToken ct)
{
    var buf = new byte[MaxRead];                // capped at 16 bytes
    ...
    return total == Expected.Length && buf.AsSpan(0, total).SequenceEqual(Expected);   // exactly "activate"
}
```

- **`CurrentUserOnly`**: on Windows, an access-control list allowing only your account; on macOS and Linux, a check that whoever connects is the same user.
- **One fixed message**, `activate`, compared byte for byte. Anything else (empty, longer, wrong, silent for 2 s) is dropped. The content is **never parsed or acted on**. The only thing a valid message can do is show the window. An attacker with access to your account can at most make your window appear.
- **Capped reads with a timeout**, so a malicious client can't make the GUI allocate memory or wait forever.

**A bug the tests found:** with only one listening pipe, a client that connected while the server was busy processing someone else could be **silently dropped**. The fix: allow two pipe instances, and create the next listener **before** reading from the current one ("re-arm before reading"). The junk-message tests found it, not a human. That's the payoff of testing the hostile cases.

**The race at startup:** a second launch might signal before the first instance has even built its window. `SingleInstance` remembers a `_pending` activation and fires it as soon as a handler is attached. And the handler hops to the UI thread, because the pipe listener runs on a background thread:

```csharp
// src/ToolBox.Desktop/App.axaml.cs
Program.SingleInstance?.SetActivatedHandler(() => Dispatcher.UIThread.Post(window.ShowFromTray));
```

That's Concept 4's rule 4 again: **background work, then post to the UI thread.**

---

### Concept 10: Testing a GUI without a screen

This epic built a full test pyramid for a desktop app, and none of it needs a monitor:

```
                 ┌──────────────────────────┐
  manual         │ your Mac checks          │  tray icon, Cmd-Q, real windows
                 ├──────────────────────────┤
  layer 3        │ real-Host contract tests │  spawn ToolBox.Host, call it for real
  (E2E)          │ (Category=E2E)           │  Linux in `e2e`; Win + macOS in `cross-platform`
                 ├──────────────────────────┤
  layer 4        │ headless Avalonia        │  real windows, no display; Skia renders PNGs
                 ├──────────────────────────┤
  layer 2        │ stub HttpMessageHandler  │  AdminClient vs canned 202/409/401/garbage
                 ├──────────────────────────┤
  layer 1        │ view models + fakes      │  FakeTimeProvider, fake IAdminClient, post = a => a()
                 ├──────────────────────────┤
  layer 0        │ ArchitectureTests        │  Desktop references Core only
                 └──────────────────────────┘
```

A few ideas from this pyramid are worth carrying forward.

**Seams make fakes possible.** Every dependency that touches the outside world sits behind something replaceable:

```
real thing              seam                       test replacement
──────────────────────────────────────────────────────────────────────────
the clock               TimeProvider               FakeTimeProvider.Advance(...)
the UI thread           Action<Action> post        a => a()
HTTP                    HttpMessageHandler         StubHandler (canned responses)
the host                IHostConnection/IAdminClient  fake client
starting processes      IHostProcessStarter        fake starter with scripted exit codes
```

You learned "seams" in S1 (lecture 004). S2 used them everywhere.

**Headless is still a real window.** `Avalonia.Headless.XUnit` opens a real `MainWindow`, runs real bindings and lays out a real visual tree, just without drawing to a monitor. D switched it to the **Skia** renderer so `CaptureRenderedFrame()` produces actual pixels. That's where `docs/images/home-page.png` came from, and #156 now uploads those PNGs as a CI artifact.

**A skip is not a pass.** Twice this epic, a test summary said "passed" while proving nothing:
- Your first E2E run said `succeeded: 0, skipped: 2`, because `TOOLBOX_E2E=1` wasn't set.
- ADR-026 warns that an xunit.v3 project that **discovers zero tests still reports success**. That's why every Desktop check said "Total > 0."

Read the **counts**, not the colour.

**Cross-platform CI catches what Linux can't.** F's tests passed on Linux and Windows, then failed **only on macOS**. The reason: macOS limits a Unix socket path to **104 characters**. The runner's `$TMPDIR` was already about 49, `.NET` adds `CoreFxPipe_`, and the test pipe names contained a full 32-character GUID. That pushed the path past 104, so `NamedPipeServerStream` threw. The fix was to use 8 GUID characters. This was the payoff of #150 (Desktop E2E on Windows and macOS) and of the `cross-platform` job from S1: **a bug that only exists on one OS is only found by running on that OS.** There's an open follow-up: production pipe names include the username, so a very long macOS username could hit the same limit.

**The xunit v2/v3 split.** `Avalonia.Headless.XUnit` only exists for xunit.v3, while every other test project is on v2. So Desktop.Tests is v3, and it carries **copies** of `HostProcess` and `E2EFact`, each commented to point at #142 (migrate everything to v3, then delete the copies). That's **visible, temporary duplication with a ticket**. It's better than a clever cross-project link that hides the coupling.

---

### Concept 11: Versions: SemVer versus `System.Version`

Issue I bumped `<Version>` from `1.2.0` to `2.0.0-alpha`. That sounds trivial, but it would have turned `docker` and `e2e` red, because the Docker smoke test compared versions with `Version.Parse`:

```
SemVer (what humans and git tags use)      System.Version (what .NET uses)
──────────────────────────────────────     ─────────────────────────────────
MAJOR.MINOR.PATCH[-prerelease][+build]     Major.Minor[.Build[.Revision]]
2.0.0-alpha+abc123                         2.0.0.0
prerelease and build metadata allowed      numbers only → "2.0.0-alpha" throws FormatException
```

The fix strips the suffix before parsing, on **both** sides of the comparison:

```
tests/ToolBox.E2E.Tests/VersionPad.cs
"2.0.0-alpha"         → 2.0.0.0
"2.0.0+abc123"        → 2.0.0.0
"2.0.0-alpha+abc123"  → 2.0.0.0
"2.0"                 → 2.0.0.0
```

…with `VersionPadTests` pinning each case. Because that test isn't in the E2E category, it runs in `build-and-test` without Docker.

**Where each spelling lives after the bump:**

```
<Version>2.0.0-alpha</Version>   (Directory.Build.props)
├── AssemblyVersion         2.0.0.0               (the SDK drops the suffix; what the MCP server reports)
├── InformationalVersion    2.0.0-alpha+<git sha>
├── git tag                 v2.0.0-alpha
└── Docker tags             :2.0.0-alpha  (from the tag, type=semver)
                            :latest       (from the push to main, type=raw — NOT from the tag)
```

That last line surprised Claude, and you got it right from your own workflow file: **`:latest` moves when `main` moves, not when you tag.** It's acceptable here because S2's host changes were additive.

---

## Part 3: What went wrong, and what you caught

Engineering is mostly finding problems before users do. Here's the epic's list, most useful first.

| What happened | How it was caught | Lesson |
|---|---|---|
| Version bump would throw `FormatException` in the Docker test | Claude, in I's discussion | SemVer ≠ `System.Version`; bump and fix in **one commit** so `next` is never red |
| macOS-only pipe failures (104-char socket path) | `cross-platform` CI, which you added in #150 | Run on every OS you ship to |
| Single listener silently dropped a queued client | the junk-message tests | Test the hostile cases |
| B's reasoning contradicted ADR-018 | **you** | The ADR wins over an agent's memory |
| A manual check said `dotnet run --project src/ToolBox.Host`, which doesn't write `host.json` | **you** (in D's plan review) | The GUI needs `--mode background` |
| "Skip" read as "pass" on the first E2E run | you, reading the counts | Read totals, not colours |
| A 487 MB package on a slow mirror stalled CI for 20+ min | you, watching the log | Timeouts on every job; `--no-install-recommends` |
| A hand-written fake clock was proposed to avoid a `.csproj` change | **you**: the PR was High risk anyway, so use `FakeTimeProvider` | Don't save a review step by writing riskier code |
| A host started with a non-default `Instance:Dir` is invisible to the GUI | Claude, in C's plan; recorded as a limitation in ADR-027 | Write known limits down instead of hiding them |

**On process:** this epic ran under Workflow v2. Claude discussed and planned, you decided, the agent implemented, CODEOWNERS forced your review on the risky paths, and auto-merge did the rest. Seven issues from discussion to merge in about four days, with CI green on three OSes the whole way. The pattern that worked: **your answers were short, specific and grounded in the code**, and every "Changes:" line you added to an approval made the result better.

---

## Part 4: Check yourself

Answer in your head first, then check the concept named in brackets.

1. The GUI and the host share a solution and a language. Why can't the GUI just call Host's classes? What stops it from happening by accident? *(Concept 1)*
2. What keeps Desktop's `AdminToolsetDto` and Host's `AdminToolsetView` in sync, given that the compiler doesn't? *(Concept 1)*
3. Someone edits `host.json` to say `"adminUrl": "http://localhost:8095"`. What does the GUI do, and why isn't `localhost` good enough? *(Concept 2)*
4. Draw the shape of `AdminResult`. Which outcomes are "expected", and why is a 500 not silent success? *(Concept 3)*
5. An `OperationCanceledException` reaches `SendAsync`. What decides whether it becomes `AdminUnreachable` or is thrown? What's the C# feature called? *(Concept 3)*
6. Why can't `PollAsync` use `if (_inFlight == 0) _inFlight = 1;`? What goes wrong, and what does `Interlocked.CompareExchange` guarantee? *(Concept 4)*
7. The timer fires on a thread-pool thread. Why can't `ApplyPoll` run there directly? *(Concept 4)*
8. You click "on" for a toolset that's currently `failed`. The next poll still says `failed`. Why doesn't the row stop pending? *(Concept 5)*
9. You're halfway through editing settings when a poll brings a different server copy. What happens, and what doesn't? *(Concept 5)*
10. How does a pinned toolset's switch end up disabled without the view checking `IsPinned`? *(Concept 6)*
11. Why does `HostLauncher` redirect none of the child's output, and what replaces it for error messages? *(Concept 7)*
12. Two GUIs click Start at the same moment. Walk through what happens. *(Concept 7)*
13. You ran the GUI with `dotnet run` and pressed Ctrl+C, and the host died too. Why? *(Concept 7)*
14. Which close events does `OnClosing` veto, which does it allow, and why does the difference matter? *(Concept 8)*
15. Why does single-instance need **both** a lock file and a pipe? *(Concept 9)*
16. Malware running as you connects to the GUI's pipe and sends 10 MB of data. What happens? *(Concept 9)*
17. Name four seams in the Desktop code and the fake that replaces each in tests. *(Concept 10)*
18. Why did the F tests fail only on macOS? *(Concept 10)*
19. You tag `v2.0.0-alpha`. Which Docker tags get published, and which event moves `:latest`? *(Concept 11)*

---

## Where to look

| To see… | Open… |
|---|---|
| Every decision with its reasoning | `docs/DECISIONS.md`, ADR-026 to ADR-030 |
| The current architecture | `docs/ARCHITECTURE.md` (refreshed in #155) |
| How to run the GUI | `README.md`, "Run the GUI (alpha)" |
| The finding and security logic | `src/ToolBox.Desktop/Connection/` |
| The polling and toggle logic | `src/ToolBox.Desktop/Home/HomeViewModel.cs`, `ToolsetRowViewModel.cs` |
| Spawning the host | `src/ToolBox.Desktop/Connection/HostLauncher.cs` |
| Tray and single instance | `src/ToolBox.Desktop/Tray/`, `MainWindow.axaml.cs`, `Program.cs` |
| Pages and the settings editor | `src/ToolBox.Desktop/Pages/` |
| How each piece is tested | `tests/ToolBox.Desktop.Tests/` (Connection/, Tray/, and the view-model tests) |
