2026_12_01_06_30-Windows-Without-A-Screen

# Lecture 020: Windows Without a Screen (Avalonia lifetime, compiled bindings, headless tests, xUnit v3, and a two-part architecture test)

Issue #133 (S2-A) added the first piece of GUI to Tool_Box: `src/ToolBox.Desktop`, plus `tests/ToolBox.Desktop.Tests`, plus ADR-026. The window is empty. The interesting part is what it took to make an empty window *buildable, testable on a screenless CI machine, and unable to grow forbidden dependencies*. Five ideas carry that, and each is new for you:

1. `AppBuilder` and the application lifetime (who starts the program, who owns the window)
2. Compiled bindings (XAML checked at build time)
3. The headless test platform (a UI with no monitor)
4. xUnit v2 vs v3 (why one test project is different)
5. A two-part architecture test (why checking references once is not enough)

## Big picture first

```
                 ToolBox.Host  --->  ToolBox.Core  <---  ToolBox.<Toolset>
                                        ^
                                        |  (only allowed edge, ADR-003 / ADR-026)
                                  ToolBox.Desktop   <---  ToolBox.Desktop.Tests
                                                           (Exe, xunit.v3, headless)
```

Desktop is a *client* of the host, not part of it. It will reach the host over HTTP like any other client. So the compile-time graph must show Desktop touching Core and nothing else under `ToolBox.*`. Everything below serves either "make a window work" or "keep that graph honest".

Two relevant pins live in `Directory.Build.props`:

```xml
<AvaloniaVersion>12.2.0</AvaloniaVersion>
```

Avalonia ships as several packages (`Avalonia`, `Avalonia.Desktop`, `Avalonia.Themes.Fluent`, `Avalonia.Headless.XUnit`) that must be the same version. One property, referenced as `$(AvaloniaVersion)` from both csproj files, makes drift impossible. This is like one constant in C instead of four magic numbers.

---

## 1. AppBuilder and the application lifetime

### What problem is being solved?
A GUI program has to (a) pick a platform backend (Win32, X11, macOS...), (b) create an `Application` object, (c) run an event loop until the user closes the last window. In an ASP.NET host you wrote `WebApplication.CreateBuilder(...)`. Avalonia has the same builder shape.

### The real code
`src/ToolBox.Desktop/Program.cs`:

```csharp
[STAThread]
public static void Main(string[] args) =>
    BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);

public static AppBuilder BuildAvaloniaApp() =>
    AppBuilder.Configure<App>().UsePlatformDetect();
```

- `Configure<App>()` says "my Application subclass is `App`".
- `UsePlatformDetect()` picks the native backend for the OS it is running on. This is the cross-platform trick: same code, different backend.
- `StartWithClassicDesktopLifetime` builds everything, then **blocks the main thread in the UI event loop** until the app shuts down. It is the GUI equivalent of `app.Run()`.
- `[STAThread]` marks the main thread as a single-threaded apartment, which Windows UI toolkits require (COM heritage). On Linux/macOS it is harmless. It is the reason UI code must run on one thread, which you will meet again as the "UI thread" when later issues update the screen from background work.

`BuildAvaloniaApp()` is deliberately separate from `Main`. Tests build the same `App` through their own builder (section 3). Separating "describe the app" from "run the app" is the same instinct as separating Host composition from `Run()`.

### Lifetime: who owns the window?
"Classic desktop lifetime" means: the app lives while a main window exists; close it and the process exits. (Alternatives exist, such as a single-view lifetime for mobile/browser, where there is no window, just one view.) `App.axaml.cs`:

```csharp
public override void Initialize() => AvaloniaXamlLoader.Load(this);

public override void OnFrameworkInitializationCompleted()
{
    if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
    {
        desktop.MainWindow = new MainWindow { DataContext = new MainWindowViewModel() };
    }
    base.OnFrameworkInitializationCompleted();
}
```

Walk through the order:

```mermaid
sequenceDiagram
  participant M as Main
  participant B as AppBuilder
  participant A as App
  participant L as DesktopLifetime
  M->>B: Configure<App>().UsePlatformDetect()
  M->>B: StartWithClassicDesktopLifetime(args)
  B->>A: new App(); Initialize()
  Note over A: loads App.axaml (Fluent theme)
  B->>A: OnFrameworkInitializationCompleted()
  A->>L: MainWindow = new MainWindow{DataContext = vm}
  B->>L: run event loop (blocks)
  L-->>M: returns when last window closes
```

Why `ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop`? Because `App` is shared across lifetimes. The `is` pattern is a type test: only do desktop things on desktop. Notice that `App` does not know about `Program`; tests reuse `App` under a different lifetime (headless), and this `if` is why that works: in tests it is simply false, and tests create windows themselves.

`App.axaml` is the declarative half of `App`:

```xml
<Application x:Class="ToolBox.Desktop.App" RequestedThemeVariant="Default">
  <Application.Styles><FluentTheme /></Application.Styles>
</Application>
```

`x:Class` ties the XAML file to the C# `partial class App`; a build step generates the other half of the class. `Initialize()` loads the XAML at runtime. Without `FluentTheme`, controls render unstyled.

### Pay attention to
- `WinExe` in the csproj means "GUI executable": on Windows no console window pops up. Elsewhere it behaves like `Exe`.
- Logic belongs in view-models, not in `App` or `MainWindow.axaml.cs` (which is just `InitializeComponent()`). That keeps logic testable.

### Interview relevance
"Walk me through app startup" works for any framework: builder -> platform backend -> app object -> main window -> event loop. WPF, WinUI and Avalonia are variations of that sentence.

---

## 2. Compiled bindings

### What problem is being solved?
A **binding** connects UI to data: "the window's title *is* the view-model's `Title`". The old approach resolves the text `"Title"` by **reflection at runtime**. Typo `"Titel"` and nothing crashes; the title is just blank, with a log line nobody reads. This is a stringly-typed bug that compiles cleanly.

A **compiled binding** is generated as real C# code at build time from a declared type. A typo becomes a build error, and runtime is faster (no reflection lookup).

### The real code
`src/ToolBox.Desktop/MainWindow.axaml`:

```xml
<Window x:DataType="local:MainWindowViewModel"
        Title="{Binding Title}" ... >
```

`x:DataType` is the declaration: "the `DataContext` of this window will be a `MainWindowViewModel`". The compiler can now check `{Binding Title}` against that class. And the csproj turns it on explicitly:

```xml
<AvaloniaUseCompiledBindingsByDefault>true</AvaloniaUseCompiledBindingsByDefault>
```

(ADR-026: it is the Avalonia 12 default anyway; writing it down means nobody can quietly switch it off.) The price: any binding in a XAML scope without `x:DataType` fails the build. That interacts with `-warnaserror` (CLAUDE.md): warnings are errors, so loose bindings cannot linger.

### How updates flow
The view-model is plain C# implementing `INotifyPropertyChanged`:

```csharp
set
{
    if (_title == value) return;
    _title = value;
    OnPropertyChanged();          // [CallerMemberName] fills in "Title"
}
```

```
 vm.Title = "Changed"
      |  setter raises PropertyChanged("Title")
      v
 compiled binding listener (generated code, subscribed to the vm)
      |  re-reads vm.Title
      v
 window.Title = "Changed"
```

`[CallerMemberName]` is the compiler writing the property name for you, so you can't type it wrongly. The early-return when the value is equal stops pointless notifications (and infinite loops in two-way bindings).

### The test proves the *loop*, not just the first value
`MainWindowSmokeTests.cs`:

```csharp
window.Show();
Assert.Equal(vm.Title, window.Title);   // initial binding
vm.Title = "Changed";
Assert.Equal("Changed", window.Title);  // change notification reached the UI
```

Both halves matter: the first line proves the binding was wired; the second proves `PropertyChanged` actually flows. If someone forgot `OnPropertyChanged()`, only the second assert would fail.

### Common mistakes
- Forgetting `x:DataType` (build error under compiled bindings, which is the point).
- Setting `DataContext` after the window is built and expecting the old value to linger. Here it is set in the object initializer, before `Show()`.

---

## 3. The headless test platform

### What problem is being solved?
CI runs on Ubuntu with no monitor, no X server. How do you test code that creates windows? Options:

| Option | Cost |
|---|---|
| Real display via Xvfb (virtual framebuffer) | Extra system package and a process to babysit, per OS |
| Screenshot/pixel tests | Fragile fonts and rendering differences per OS |
| **Avalonia headless platform** | A fake backend in-process: windows exist as objects with a visual tree, but nothing is drawn to a device |

Headless is the third row. Windows "open", layout runs, bindings update, input can be simulated, but there is no pixel output unless you ask for it.

### The real code
`tests/ToolBox.Desktop.Tests/TestApp.cs`:

```csharp
[assembly: AvaloniaTestApplication(typeof(TestAppBuilder))]

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = true });
}
```

Compare with `Program.BuildAvaloniaApp()`: same `AppBuilder.Configure<App>()`, but `UsePlatformDetect()` (real OS backend) is swapped for `UseHeadless(...)`. This is a clean example of **dependency substitution at the composition root**: the app does not change, only the platform plugged in.

`UseHeadlessDrawing = true` means "no renderer": no Skia software rasterizer. That is faster and more portable, and enough to assert on the visual tree and bindings. The trade-off, recorded in ADR-026: screenshot tests will not work until a later issue turns a renderer on.

The assembly-level attribute `[assembly: AvaloniaTestApplication(...)]` tells the test framework integration "before running tests, start Avalonia with this builder". Then `[AvaloniaFact]` replaces `[Fact]`:

```csharp
[AvaloniaFact]
public void Window_opens_and_title_follows_the_compiled_binding() { ... }
```

Why a special attribute? UI objects must be touched on the UI thread. `[AvaloniaFact]` runs the test body on the headless UI thread, so `new MainWindow()` and `window.Show()` are legal. A plain `[Fact]` runs on a thread-pool thread and would throw "call from invalid thread".

```mermaid
flowchart LR
  T[AvaloniaFact test] --> S[Headless session on UI thread]
  S --> App[App from App.axaml, same class as production]
  App --> W[MainWindow + visual tree]
  S -. no renderer .-x R[(pixels)]
```

### Why it matters
The `docker` and `build-and-test` jobs are required checks on `next`; Desktop tests now run in the Ubuntu job with nothing extra installed. macOS and Windows legs stay advisory (Timothy's answer to question 1 on the issue).

---

## 4. xUnit v2 vs v3, and why Desktop.Tests is different

### History and the difference
xUnit v2 (our `xunit 2.9.3` in the other test projects) is a library loaded *by* an external runner: `dotnet test` / Visual Studio load your test DLL and call into it. xUnit v3 inverts that: **each test project is its own executable** (an `Exe` with its own `Main`, which the v3 package supplies) that hosts the runner. Benefits include running a test project directly, `dotnet run`, and a cleaner extensibility API. The cost is that it is a breaking change in packages and extension points.

### Why Desktop.Tests is the odd one out
From the issue plan and ADR-026: every `Avalonia.Headless.XUnit` 12.x release depends on `xunit.v3.extensibility.core`, and there is no v2 line. `[AvaloniaFact]` is an *extension* of xUnit's test discovery/execution, and extension APIs differ between v2 and v3, so one package cannot serve both. So the csproj says:

```xml
<OutputType>Exe</OutputType>
...
<PackageReference Include="xunit.v3" Version="3.2.2" />
<PackageReference Include="xunit.runner.visualstudio" Version="3.1.4" />
<PackageReference Include="Avalonia.Headless.XUnit" Version="$(AvaloniaVersion)" />
```

- `OutputType Exe`: required for v3 (the project carries its own runner).
- `xunit.runner.visualstudio` + `Microsoft.NET.Test.Sdk` keep `dotnet test` working, so CI's command line does not change.

```
 other test projects:   dotnet test --> loads test.dll --> xunit 2.9.3 (library)
 Desktop.Tests:         dotnet test --> adapter --> test.exe (xunit.v3 runner inside)
```

### Alternatives considered
Keep v2 and hand-write a wrapper over `Avalonia.Headless` to run bodies on the UI thread: more code you would own forever. Migrating everything to v3 now: out of scope, tracked as backlog issue #142. ADR-026 states the split is temporary.

### The trap to remember
ADR-026 Consequences: "A v3 project that discovers zero tests still passes." If the attribute wiring breaks, the project goes green while testing nothing. That is why the CI log should show `Total` greater than 0 for Desktop.Tests. This is the same lesson as your LLM_Monitor story, where CI was green while installing zero dependencies: **a green check that cannot go red is not evidence**.

---

## 5. The two-part architecture test

### What problem is being solved?
ADR-003 says Core must never reference a specific toolset; ADR-026 extends the rule: Desktop references Core only. A rule in an ADR is a wish. A test is a fence. This is a **Layer 0** test: it checks structure, not behaviour.

### The rule, written so it needs no maintenance
`tests/ToolBox.Desktop.Tests/ArchitectureTests.cs`:

```csharp
private static bool IsForbidden(string name) =>
    name.StartsWith("ToolBox.", StringComparison.Ordinal)
    && name != "ToolBox.Core"
    && name != "ToolBox.Desktop";
```

It's an allow-list in disguise: everything under `ToolBox.*` is forbidden except two names. A future `ToolBox.Rag` is covered the day it exists, with no list to update. (The cost: renaming Core or Desktop requires touching this line, which is a loud, good failure.)

### Check A: what the compiler actually emitted

```csharp
typeof(App).Assembly.GetReferencedAssemblies()
    .Select(a => a.Name!).Where(IsForbidden)
```

This reads the *assembly metadata* of the compiled `ToolBox.Desktop.dll`, its table of "assemblies I need". It reflects the truth about the binary, which also catches a reference arriving by a path other than the csproj text.

**Blind spot: the compiler drops unused references.** When you write `<ProjectReference>` or a package reference, you give the compiler a *search path* for types, not a commitment. Roslyn writes an assembly reference into the output only if some code actually uses a type from it. Add `ProjectReference` to `ToolBox.Host` but never write `using ToolBox.Host` or call anything from it, and the emitted DLL has no mention of Host. Check A passes. But the dependency is real in the build graph: MSBuild builds Host first, copies it next to Desktop, and the first innocent line of code that touches it silently makes the coupling real. (The stage 2 comment on the issue asked "what happens if a forbidden ProjectReference is added but the code never uses it?" This is the answer.)

### Check B: what the project file declares

```csharp
XDocument.Load(csproj)
    .Descendants("ProjectReference")
    .Select(e => (string?)e.Attribute("Include") ?? "")
    .Select(p => Path.GetFileNameWithoutExtension(p.Replace('\\', '/')))
    .Where(IsForbidden)
```

This parses the csproj as XML and takes the filename of each `ProjectReference`. The `Replace('\\', '/')` matters: csproj paths are written with backslashes (`..\ToolBox.Core\...`), and on Linux `Path` treats a backslash as a normal character, so without normalising, the "filename" would be the whole string. Cross-platform CI is exactly where this shows up.

To find the file, `FindRepoRoot()` walks up from `AppContext.BaseDirectory` (the test's `bin/...` folder) until it sees `ToolBox.slnx`. It throws with a clear message if not found, which means the test fails loudly rather than checking nothing.

### Why both?

```
                 declared in csproj?   used in code (emitted)?
 Check A catches        maybe                  yes
 Check B catches        yes                    maybe

 forbidden ref, unused:        A passes, B FAILS   <- the gap A alone leaves
 forbidden ref via other path: A FAILS             <- B alone can't see
```

Neither check subsumes the other, so you run both. This is defence in depth, applied to tests.

### Pay attention to
- Package references are not covered: the check is about `ProjectReference`s (our own projects). That is fine because the forbidden things are our own `ToolBox.*` assemblies.
- Because the test enforces a boundary, CLAUDE.md's naming rule applies: boundary-enforcing code must match a CODEOWNERS pattern, so ADR-026 notes a CODEOWNERS entry was added. Otherwise an agent could weaken the test and merge it without your review.
- The strongest way to trust a guard is to watch it fail once: add a `ProjectReference` to Host, run `dotnet test`, see Check B go red, revert.

### Interview relevance
"How do you stop a layered architecture from eroding?" Answer: write the dependency rule as an automated test (this is what libraries like ArchUnit/NetArchTest do), and be aware that checking compiled output alone misses unused references.

---

## Production usage and recommended next topics
- Compiled bindings and view-model testing are the standard MVVM approach in WPF, WinUI and Avalonia shops. Headless UI tests are how Avalonia itself tests controls in CI.
- Architecture tests are common in large .NET repos (NetArchTest, ArchUnitNET).
- Natural next topics: the UI thread and `Dispatcher` (when background host polling must update the window), `CommunityToolkit.Mvvm` source generators replacing hand-written `INotifyPropertyChanged`, and how a tray icon changes the application lifetime.

## Self-check questions
1. In `Program.cs`, what two things does `BuildAvaloniaApp()` configure, and why is it a separate method from `Main`?
2. Why does `App.OnFrameworkInitializationCompleted` test `ApplicationLifetime is IClassicDesktopStyleApplicationLifetime` before creating the window? What happens to that line under the headless platform?
3. What does `x:DataType` buy you, and what would happen at build time if `MainWindowViewModel` had no `Title` property?
4. In the smoke test, which assertion fails if someone deletes the `OnPropertyChanged()` call? Why does the first assertion still pass?
5. What does `UseHeadlessDrawing = true` give up, and what would you need to change to take screenshots?
6. Why can't `Avalonia.Headless.XUnit` 12.x be used with `xunit 2.9.3`, and what is different about a v3 test project's `OutputType`?
7. Give a concrete scenario where `Compiled_references_contain_no_host_or_toolset` passes but the architecture is violated. Which other test catches it?
8. Why does the csproj check call `p.Replace('\\', '/')` before `Path.GetFileNameWithoutExtension`?
9. A v3 test project discovers zero tests and `dotnet test` exits green. What would you look at in CI to notice?
10. Why is `IsForbidden` written as "any `ToolBox.*` except two" rather than a list of toolset names?
