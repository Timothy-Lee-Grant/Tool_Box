# December 5, 2026

## On my Linux (Ubuntu desktop computer)

More context on the branch I am currently on.
```
git show $(git merge-base HEAD next)
commit 8f0643c7406e2219c90b368563c9942f52d5719f (next)
Author: Timothy Lee Grant <94195887+Timothy-Lee-Grant@users.noreply.github.com>
Date:   Sat Dec 5 14:18:35 2026 -0800

    ci: upload screenshots from the macOS and Windows legs (Part of #163) (#170)

diff --git a/.github/workflows/ci.yml b/.github/workflows/ci.yml
index 091b270..46fba18 100644
--- a/.github/workflows/ci.yml
+++ b/.github/workflows/ci.yml
@@ -97,8 +97,25 @@ jobs:
       - name: Build
         run: dotnet build --no-restore --configuration Release -warnaserror
 
+      # #163: tests that render PNGs (GUI screenshots, Paint spikes) write them to
+      # TOOLBOX_SCREENSHOT_DIR, uploaded per OS below so renders can be compared by eye.
+      # shell: pwsh (installed on both runners) so creating the folder works the same on macOS and Windows.
       - name: Test
-        run: dotnet test --no-build --configuration Release --filter "Category!=E2E"
+        shell: pwsh
+        env:
+          TOOLBOX_SCREENSHOT_DIR: ${{ runner.temp }}/screenshots
+        run: |
+          New-Item -ItemType Directory -Force -Path $env:TOOLBOX_SCREENSHOT_DIR | Out-Null
+          dotnet test --no-build --configuration Release --filter "Category!=E2E"
+
+      - name: Upload screenshots
+        if: always()
+        uses: actions/upload-artifact@v4
+        with:
+          name: screenshots-${{ matrix.os }}
+          path: ${{ runner.temp }}/screenshots/*.png
+          if-no-files-found: warn
+          retention-days: 14
 
       # #137: the Desktop contract tests spawn a real host process. Run them here too,
       # so the spawn/exit-code/shutdown paths are proven on Windows and macOS, not just
```

1. 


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

2.

```
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ dotnet build
Restore complete (7.3s)
  ToolBox.Core net10.0 succeeded (13.2s) → src/ToolBox.Core/bin/Debug/net10.0/ToolBox.Core.dll
  ToolBox.Basics net10.0 succeeded (3.2s) → src/ToolSets/ToolBox.Basics/bin/Debug/net10.0/ToolBox.Basics.dll
  ToolBox.Embedded net10.0 succeeded (3.1s) → src/ToolSets/ToolBox.Embedded/bin/Debug/net10.0/ToolBox.Embedded.dll
  ToolBox.Voxel net10.0 succeeded (3.7s) → src/ToolSets/ToolBox.Voxel/bin/Debug/net10.0/ToolBox.Voxel.dll
  ToolBox.Basics.Tests net10.0 succeeded (3.1s) → tests/ToolBox.Basics.Tests/bin/Debug/net10.0/ToolBox.Basics.Tests.dll
  ToolBox.Core.Tests net10.0 succeeded (5.2s) → tests/ToolBox.Core.Tests/bin/Debug/net10.0/ToolBox.Core.Tests.dll
  ToolBox.Voxel.Tests net10.0 succeeded (1.9s) → tests/ToolBox.Voxel.Tests/bin/Debug/net10.0/ToolBox.Voxel.Tests.dll
  ToolBox.Desktop net10.0 succeeded (10.6s) → src/ToolBox.Desktop/bin/Debug/net10.0/ToolBox.Desktop.dll
  ToolBox.Embedded.Tests net10.0 succeeded (1.1s) → tests/ToolBox.Embedded.Tests/bin/Debug/net10.0/ToolBox.Embedded.Tests.dll
  ToolBox.Host net10.0 succeeded (4.0s) → src/ToolBox.Host/bin/Debug/net10.0/ToolBox.Host.dll
  ToolBox.E2E.Tests net10.0 succeeded (1.0s) → tests/ToolBox.E2E.Tests/bin/Debug/net10.0/ToolBox.E2E.Tests.dll
  ToolBox.Host.Tests net10.0 succeeded (4.6s) → tests/ToolBox.Host.Tests/bin/Debug/net10.0/ToolBox.Host.Tests.dll
  ToolBox.Desktop.Tests net10.0 succeeded (23.9s) → tests/ToolBox.Desktop.Tests/bin/Debug/net10.0/ToolBox.Desktop.Tests.dll

Build succeeded in 68.0s
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ TOOLBOX_Host__Path=$PWD/src/ToolBox.Host/bin/Debug/net10.0/ToolBox.Host dotnet run --project src/ToolBox.Desktop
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
      Request finished HTTP/1.1 GET http://127.0.0.1:8080/health - 200 - application/json;+charset=utf-8 1.8616ms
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
      Request finished HTTP/1.1 GET http://127.0.0.1:8095/api/v1/status - 200 - application/json;+charset=utf-8 0.7070ms
Unhandled exception. System.ArgumentOutOfRangeException: Index must be within the bounds of the List. (Parameter 'index')
   at System.Collections.Generic.List`1.Insert(Int32 index, T item)
   at System.Collections.ObjectModel.ObservableCollection`1.MoveItem(Int32 oldIndex, Int32 newIndex)
   at ToolBox.Desktop.Home.HomeViewModel.SyncRows(StatusDto status, DateTimeOffset now) in /home/timothy/Desktop/projects/Tool_Box/src/ToolBox.Desktop/Home/HomeViewModel.cs:line 282
   at ToolBox.Desktop.Home.HomeViewModel.ApplyPoll(HostConnectionResult conn, AdminResult status, CancellationToken ct, AdminResult failure) in /home/timothy/Desktop/projects/Tool_Box/src/ToolBox.Desktop/Home/HomeViewModel.cs:line 214
   at ToolBox.Desktop.Home.HomeViewModel.<>c__DisplayClass65_0.<PollOnceAsync>b__0() in /home/timothy/Desktop/projects/Tool_Box/src/ToolBox.Desktop/Home/HomeViewModel.cs:line 202
   at Avalonia.Threading.DispatcherOperation.InvokeCore()
   at Avalonia.Threading.DispatcherOperation.<>c.<Execute>b__56_0(Object s)
   at Avalonia.Threading.CulturePreservingExecutionContext.CallbackWrapper(Object obj)
   at System.Threading.ExecutionContext.RunInternal(ExecutionContext executionContext, ContextCallback callback, Object state)
--- End of stack trace from previous location ---
   at System.Threading.ExecutionContext.RunInternal(ExecutionContext executionContext, ContextCallback callback, Object state)
   at Avalonia.Threading.CulturePreservingExecutionContext.Run(CulturePreservingExecutionContext executionContext, ContextCallback callback, Object state)
   at Avalonia.Threading.DispatcherOperation.Execute()
   at Avalonia.Threading.Dispatcher.ExecuteJob(DispatcherOperation job)
   at Avalonia.Threading.Dispatcher.ExecuteJobsCore(Boolean fromExplicitBackgroundProcessingCallback)
   at Avalonia.Threading.Dispatcher.Signaled()
   at Avalonia.X11.X11PlatformThreading.CheckSignaled()
   at Avalonia.X11.X11PlatformThreading.RunLoop(CancellationToken cancellationToken)
   at Avalonia.Threading.DispatcherFrame.Run(IControlledDispatcherImpl impl)
   at Avalonia.Threading.Dispatcher.PushFrame(DispatcherFrame frame)
   at Avalonia.Threading.Dispatcher.MainLoop(CancellationToken cancellationToken)
   at Avalonia.Controls.ApplicationLifetimes.ClassicDesktopStyleApplicationLifetime.StartCore(String[] args)
   at Avalonia.Controls.ApplicationLifetimes.ClassicDesktopStyleApplicationLifetime.Start(String[] args)
   at Avalonia.ClassicDesktopStyleApplicationLifetimeExtensions.StartWithClassicDesktopLifetime(AppBuilder builder, String[] args, Action`1 lifetimeBuilder)
   at ToolBox.Desktop.Program.Main(String[] args) in /home/timothy/Desktop/projects/Tool_Box/src/ToolBox.Desktop/Program.cs:line 32
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ 
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ 
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ docker compose up --build
[+] Building 94.2s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    83.7s
[+] Building 94.3s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    83.8s
[+] Building 94.5s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    84.0s
[+] Building 94.6s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    84.1s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    80.1s
[+] Building 94.8s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    84.3s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    80.3s
[+] Building 94.9s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    84.4s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    80.4s
[+] Building 95.1s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    84.6s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    80.6s
[+] Building 95.2s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    84.7s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    80.7s
[+] Building 95.4s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    84.9s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    80.9s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    74.9s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 95.5s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    85.0s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    81.0s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    75.0s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 95.7s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    85.2s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    81.2s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    75.2s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 95.8s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    85.3s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    81.3s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    75.3s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 96.0s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    85.5s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    81.5s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    75.5s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 96.1s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    85.6s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    81.6s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    75.6s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 96.3s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    85.8s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    81.8s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    75.8s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 96.4s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    85.9s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    81.9s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    75.9s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 96.6s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    86.1s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    82.1s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    76.1s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 96.7s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    86.2s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    82.2s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    76.2s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 96.9s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    86.4s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    82.4s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    76.4s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 97.0s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    86.5s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    82.5s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    76.5s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 97.2s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    86.7s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    82.7s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    76.7s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 97.3s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    86.8s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    82.8s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    76.8s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 97.5s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    87.0s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    83.0s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    77.0s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 97.6s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    87.1s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    83.1s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    77.1s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 97.8s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    87.3s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    83.3s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    77.3s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 97.9s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    87.4s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    83.4s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    77.4s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 98.1s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    87.6s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    83.6s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    77.6s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 98.2s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    87.7s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    83.7s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    77.7s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 98.4s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    87.9s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    83.9s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    77.9s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 98.5s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    88.0s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    84.0s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    78.0s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 98.7s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    88.2s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    84.2s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    78.2s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 98.8s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    88.3s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    84.3s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    78.3s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 99.0s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    88.5s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    84.5s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    78.5s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 99.1s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    88.6s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    84.6s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    78.6s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 99.3s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    88.8s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    84.8s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    78.8s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 99.4s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    88.9s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    84.9s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    78.9s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 99.6s (17/21)                                                                                         
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                    89.1s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                    85.1s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                    79.1s
 => [stage-1 2/4] WORKDIR /app                                                                                9.3s
[+] Building 99.6s (17/21)                                                                                                                                                
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                                                                           89.1s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                                                                           85.1s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                                                                           79.2s
 => [build  4/11] COPY src/ToolBox.Core/ToolBox.Core.csproj        src/ToolBox.Core/                                                                                 1.9s
[+] Building 128.8s (23/23) FINISHED                                                                                                                                      
 => [internal] load local bake definitions                                                                                                                           0.0s
 => => reading from stdin 536B                                                                                                                                       0.0s
 => [internal] load build definition from Dockerfile                                                                                                                 0.5s
 => => transferring dockerfile: 4.00kB                                                                                                                               0.0s
 => [internal] load metadata for mcr.microsoft.com/dotnet/sdk:10.0                                                                                                   2.2s 
 => [internal] load metadata for mcr.microsoft.com/dotnet/aspnet:10.0                                                                                                2.0s 
 => [internal] load .dockerignore                                                                                                                                    0.5s 
 => => transferring context: 270B                                                                                                                                    0.0s 
 => [build  1/11] FROM mcr.microsoft.com/dotnet/sdk:10.0@sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff                                    52.0s 
 => => resolve mcr.microsoft.com/dotnet/sdk:10.0@sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff                                             1.0s
 => => sha256:cf3f65c82e25016f002204a1940137934f5a368b4fa7084b6b744b08a4832eff 1.08kB / 1.08kB                                                                       0.0s
 => => sha256:ff4cfb62e462e1799984ddf29592e9ace7594fe66e1608367d358827653a5c54 2.64kB / 2.64kB                                                                       0.0s
 => => sha256:d46de3aecf3bdddb4075d95f99ab52b024fa354aef74b66a6f7577173603b439 5.71kB / 5.71kB                                                                       0.0s
 => => sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4 29.79MB / 29.79MB                                                                     4.8s
 => => sha256:7e1537ca5a2601058b1b2fea0aa6bf4b6d6dd03151e5a88013edab1bc87df188 3.62kB / 3.62kB                                                                       0.6s
 => => sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d 19.59MB / 19.59MB                                                                     3.6s
 => => sha256:5e3ee7264013ab44e3c6dfdc84de754194fdb625908fe2ee0980e9595de9ac53 37.60MB / 37.60MB                                                                     7.1s
 => => sha256:3e2e7f3bc6697093acf657e13e3ef6bfbf1e2f37709f136ad81b5a42d50263c4 155B / 155B                                                                           4.1s
 => => sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a 13.11MB / 13.11MB                                                                     6.5s
 => => sha256:66a197002c83c0689add306904d12ffd4496c66d0d36f05440ce1f0ab793c57b 24.50MB / 24.50MB                                                                    11.1s
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                                                                          118.3s
 => => sha256:b737df76df333b10ca546208e58634820b2cceec2e1e7a2e819f76e206f9b953 197.32MB / 197.32MB                                                                  25.4s
 => => sha256:a563cd92420bb94711c56e9dd12b1a0bca59c000ccbd991a708210e6c0904857 18.59MB / 18.59MB                                                                    11.5s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                                                                          114.3s
 => => sha256:af5a08f11e892e669270f482bdc7f45ff6d25cd7cfe7ea0a64892a1d00eb1748 534B / 534B                                                                          11.7s
 => => sha256:429067cf5b631f2892451abf3b26846d92b02b0d456c93d85774e8cbb0cdb317 18.47MB / 18.47MB                                                                    14.7s
 => => extracting sha256:5e3ee7264013ab44e3c6dfdc84de754194fdb625908fe2ee0980e9595de9ac53                                                                            1.6s
 => => extracting sha256:3e2e7f3bc6697093acf657e13e3ef6bfbf1e2f37709f136ad81b5a42d50263c4                                                                            0.0s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                                                                          108.3s
 => => extracting sha256:66a197002c83c0689add306904d12ffd4496c66d0d36f05440ce1f0ab793c57b                                                                            3.1s
 => => extracting sha256:b737df76df333b10ca546208e58634820b2cceec2e1e7a2e819f76e206f9b953                                                                           14.5s
 => => extracting sha256:a563cd92420bb94711c56e9dd12b1a0bca59c000ccbd991a708210e6c0904857                                                                            0.4s
 => => extracting sha256:af5a08f11e892e669270f482bdc7f45ff6d25cd7cfe7ea0a64892a1d00eb1748                                                                            0.0s
 => => extracting sha256:429067cf5b631f2892451abf3b26846d92b02b0d456c93d85774e8cbb0cdb317                                                                            1.5s
 => [stage-1 1/4] FROM mcr.microsoft.com/dotnet/aspnet:10.0@sha256:446dbac5f41166b69462c29c109999b5bfc893993c4fe112cfe4a25e953272c5                                 20.1s
 => => resolve mcr.microsoft.com/dotnet/aspnet:10.0@sha256:446dbac5f41166b69462c29c109999b5bfc893993c4fe112cfe4a25e953272c5                                          1.1s
 => => sha256:081617753619f9111e62790524909f9126e2a0fe3846dd0a25a4abd53be8b35f 1.58kB / 1.58kB                                                                       0.0s
 => => sha256:446dbac5f41166b69462c29c109999b5bfc893993c4fe112cfe4a25e953272c5 1.08kB / 1.08kB                                                                       0.0s
 => => sha256:417d7d8027dfbdad78686fbcbea8f918cd6536db02a245600a1941643083edd0 3.12kB / 3.12kB                                                                       0.0s
 => => sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4 29.79MB / 29.79MB                                                                     4.9s
 => => sha256:7e1537ca5a2601058b1b2fea0aa6bf4b6d6dd03151e5a88013edab1bc87df188 3.62kB / 3.62kB                                                                       0.7s
 => => sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d 19.59MB / 19.59MB                                                                     3.7s
 => => sha256:5e3ee7264013ab44e3c6dfdc84de754194fdb625908fe2ee0980e9595de9ac53 37.60MB / 37.60MB                                                                     7.1s
 => => sha256:3e2e7f3bc6697093acf657e13e3ef6bfbf1e2f37709f136ad81b5a42d50263c4 155B / 155B                                                                           4.2s
 => => sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a 13.11MB / 13.11MB                                                                     6.6s
 => => extracting sha256:d201034a54c9cf72e0156ad37f93430957b15aa22a7c96a4beafb2a9d66217f4                                                                            3.6s
 => => extracting sha256:4f8df5c99b9497d402cec9bb40454f6998169f1c064a7c9902a4d1f25733fb2d                                                                            2.3s
 => => extracting sha256:7e1537ca5a2601058b1b2fea0aa6bf4b6d6dd03151e5a88013edab1bc87df188                                                                            0.0s
 => => extracting sha256:5e3ee7264013ab44e3c6dfdc84de754194fdb625908fe2ee0980e9595de9ac53                                                                            1.6s
 => => extracting sha256:3e2e7f3bc6697093acf657e13e3ef6bfbf1e2f37709f136ad81b5a42d50263c4                                                                            0.0s
 => => extracting sha256:0906baaf687ace7be943351d8fde15c4cf4dfb56c77f0eb285bddc63e484983a                                                                            0.7s
 => [internal] load build context                                                                                                                                    1.2s
 => => transferring context: 323.66kB                                                                                                                                0.1s
 => [stage-1 2/4] WORKDIR /app                                                                                                                                       9.3s
 => [stage-1 3/4] RUN (sed -i 's|http://archive.ubuntu.com/ubuntu|http://azure.archive.ubuntu.com/ubuntu|g; s|http://security.ubuntu.com/ubuntu|http://azure.archi  52.5s
 => [build  2/11] WORKDIR /source                                                                                                                                   19.7s
 => [build  3/11] COPY Directory.Build.props ./                                                                                                                      1.9s
 => [build  4/11] COPY src/ToolBox.Core/ToolBox.Core.csproj        src/ToolBox.Core/                                                                                 1.9s
 => [build  5/11] COPY src/ToolBox.Host/ToolBox.Host.csproj        src/ToolBox.Host/                                                                                 2.1s
 => [build  6/11] COPY src/ToolSets/ToolBox.Basics/ToolBox.Basics.csproj src/ToolSets/ToolBox.Basics/                                                                1.4s
 => [build  7/11] COPY src/ToolSets/ToolBox.Voxel/ToolBox.Voxel.csproj   src/ToolSets/ToolBox.Voxel/                                                                 1.8s
 => [build  8/11] COPY src/ToolSets/ToolBox.Embedded/ToolBox.Embedded.csproj src/ToolSets/ToolBox.Embedded/                                                          1.5s
 => [build  9/11] RUN dotnet restore src/ToolBox.Host/ToolBox.Host.csproj                                                                                           15.2s
 => [build 10/11] COPY src/ ./src/                                                                                                                                   1.3s
 => [build 11/11] RUN dotnet publish src/ToolBox.Host/ToolBox.Host.csproj -c Release -o /app --no-restore                                                           20.5s
 => [stage-1 4/4] COPY --from=build /app .                                                                                                                           1.3s
 => exporting to image                                                                                                                                               1.2s
 => => exporting layers                                                                                                                                              0.9s
 => => writing image sha256:4407529ac2a9ec7c130de68626b7b3f59bdff545f2342dad415b126372cddd7e                                                                         0.0s
 => => naming to docker.io/library/tool_box-toolbox                                                                                                                  0.1s
 => resolving provenance for metadata file                                                                                                                           0.0s
[+] up 3/3
 ✔ Image tool_box-toolbox   Built                                                                                                                                   129.2s
 ✔ Network tool_box_default Created                                                                                                                                   0.8s
 ✔ Container toolbox        Created                                                                                                                                   3.4s
Attaching to toolbox
Container toolbox Error response from daemon: failed to set up container networking: driver failed programming external connectivity on endpoint toolbox (4c076b11929b30fd098e030ab54e9df2acccd362d49da2a97377a7238a181474): failed to bind host port 0.0.0.0:8090/tcp: address already in use 
Error response from daemon: failed to set up container networking: driver failed programming external connectivity on endpoint toolbox (4c076b11929b30fd098e030ab54e9df2acccd362d49da2a97377a7238a181474): failed to bind host port 0.0.0.0:8090/tcp: address already in use
timothy@timothy-System-Product-Name:~/Desktop/projects/Tool_Box$ 
```