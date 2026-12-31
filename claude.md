# CLAUDE.md

This file provides guidance to Claude Code (claude.ai/code) when working with code in this repository.

## Solution

`src/BuildMonitor.slnx`

## Build and Test Commands

```bash
# Build (from repo root). Also packs: ProjectDefaults sets GeneratePackageOnBuild in Release, and a
# Release build of the launcher publishes and bundles every platform head into the package.
dotnet build src --configuration Release

# Run all tests, which is what CI runs
dotnet test --solution src/BuildMonitor.slnx --configuration Release --no-build --no-restore

# Run one test project
dotnet test --project src/BuildMonitor.Tests/BuildMonitor.Tests.csproj --configuration Release --no-build --no-restore

# Run one class, then one test
dotnet test --project src/BuildMonitor.Tests/BuildMonitor.Tests.csproj --configuration Release --no-build --no-restore -- --treenode-filter "/*/*/ClassName/*"
dotnet test --project src/BuildMonitor.Tests/BuildMonitor.Tests.csproj --configuration Release --no-build --no-restore -- --treenode-filter "/*/*/ClassName/MethodName"

# Or run the test project directly, which is the fastest loop and takes the same filter
src/BuildMonitor.Tests/bin/Debug/net11.0/BuildMonitor.Tests.exe --treenode-filter "/*/*/ClassName/*"

# The WinForms screenshot tests, Debug only, so neither CI nor a Release run includes them.
# Run after any change to what the Windows head draws; see Pixel snapshots below
src/BuildMonitor.Windows.Tests/bin/Debug/net11.0-windows/BuildMonitor.Windows.Tests.exe

# Benchmarks, on demand and Windows only. Not in the solution, so neither CI nor dotnet test runs them
dotnet run --configuration Release --project src/BuildMonitor.Benchmarks -- --filter "*"

# Live provider tests against real services: [Explicit], so only these filters run them.
# Settings come from BUILDMONITOR_* env vars, a local Docker server's .state file, or user secrets (--id BuildMonitor.LiveTests).
# BUILDMONITOR_LIVE_PROVIDERS=<id> narrows the run to one provider, and BUILDMONITOR_LIVE_ACTIONS=true is also needed to retry and cancel. See docs/live-tests.md
src/BuildMonitor.Tests/bin/Debug/net11.0/BuildMonitor.Tests.exe --treenode-filter "/*/*/LiveReadTests/*" --output Detailed
src/BuildMonitor.Tests/bin/Debug/net11.0/BuildMonitor.Tests.exe --treenode-filter "/*/*/LiveActionTests/*" --output Detailed

# Jenkins, TeamCity or GoCD in Docker for those tests, from Git Bash: start and provision, then tear down
bash src/BuildMonitor.Tests/Providers/Live/Servers/jenkins/provision.sh
bash src/BuildMonitor.Tests/Providers/Live/Servers/jenkins/provision.sh down
```

**Test runner:** TUnit runs on Microsoft.Testing.Platform rather than VSTest. Filters are treenode paths given after `--`, as `/Assembly/Namespace/Class/Test` with `*` for any segment; VSTest's `--filter "FullyQualifiedName~ClassName"` matches nothing and exits 5. `--nologo` makes any run report "Zero tests ran" and exit 5, so leave it off.

**SDK:** .NET 10 SDK (`global.json` at the repository root, which also selects the Microsoft.Testing.Platform runner).

**Snapshots:** Verify writes `*.received.*` beside the test; accept by renaming to `*.verified.*`. Received files are gitignored.

**Pixel snapshots:** `MonitorFormTests` captures the WinForms head as the machine running it draws it, in its Segoe UI, and compares at SSIM 0.9999. It is `#if DEBUG`, so the Release build CI runs never compiles it: a change to what the Windows head draws, including a form field or footer text composed in Core, passes CI, and nothing notices these baselines going stale until the Debug command above runs. The native heads' `PixelTests` are the other way round. CI runs them on Linux and macOS against pinned rasterisers, anywhere without `BUILDMONITOR_PIXEL_TESTS=true` skips them, and their baselines come from the `received-*` artifacts of a Build run.

## Architecture

BuildMonitor is a tray app that polls CI services and shows one row per pipeline. It is built the way DiffEngineViewer is: everything above the renderer is a pure function of an immutable state, so the layout is snapshot tested as text and each platform head only draws.

- `src/BuildMonitor.Core/` — everything that is not a renderer. `SessionState` is an immutable record; `MonitorSession` is a static class of pure transitions; `SessionHost` guards the single mutable reference. `SessionHost`, `ScreenCache` (whose clock this app sets in `Screens`), `IMonitorWindow`'s base `IHeadWindow`, `Pacing`, `LoopWake`, `ClipboardPump` (driven by `ClipboardCopy`), `WindowPlacement`, `PlacementSettler` and `NativeResolver` are PlatformHeads.Core's, the kernel DiffEngine's viewer is to share; `Directory.Build.props` names the generic ones for this app's state and screen. A fix to any of them goes there. `ScreenBuilder.Build(state, now)` projects the state into a `Screen`, already sliced to the visible rows, which `AsciiRenderer` draws as text and each head draws as pixels. `MonitorProgram.Run(args, OpenWindow, OpenTray)` owns the frame loop for every head: present, poll, mutate. IO goes through `MonitorActions` so tests stub it.
  - `Providers/` — one folder per CI service implementing `IProvider` (discover pipelines, fetch builds, retry, cancel, test). HTTP goes through `HttpJson` over an injected `HttpMessageHandler`; tests use canned JSON.
  - `Auth/` — OAuth browser flow (PKCE + loopback listener), device flow, and per-OS secret stores. Secrets never go in settings.json.
  - `Protocol/` — the loopback socket the tray binds (single-instance gate) and the line protocol the launcher and the MCP server use to talk to it. Each request and its answer are signed with the key the tray writes per user when it binds (`TrayKey`), since loopback is every local user's and every web page's.
- `src/BuildMonitor.Windows/` — WinForms head (`BuildMonitor.Tray.exe`): `NotifyIcon` tray, owner-drawn rows, real controls for form pages. `MonitorForm` derives from PlatformHeads.WindowsForms' `HeadForm`, which opens it where it was left, reports where it settled through `TakeSettled`, turns a close into a request (`TakeCloseRequest`, `CloseForReal`), brings a maximised window back maximised, idles in `WaitForFrame`, puts its icon on its window class, which the taskbar falls back to when a window shown before the loop first pumps is too slow to answer for its own, and keeps frames coming inside user32's own loops, such as a resize's (`MonitorForm.Frame` hands it `ModalFrame`, from `MonitorProgram.ModalFrame` through `ILoopHooks`). A logoff or shutdown is heard by PlatformHeads' `SessionEndWindow`, which `FormsMonitorWindow` holds for `ILoopHooks.SessionEnding`, and the run history is saved from inside the message (`MonitorProgram.SessionEnding`): it is otherwise saved only on a clean exit, and Windows may end the process once the message is answered, so a tray started at login had saved none. Not `HeadForm.SessionEnding`, which needs the form's window, and a tray started hidden may never have made one; `TrayApp` sets this app's palette and hands the rest to `FormsApp`. The scroll bars are PlatformHeads.WindowsForms' `PaletteScrollBar`, drawn by hand in `Palette.ScrollBar`, since the Windows 11 theme draws no arrows on a native bar the pointer is not over, so `FormPanel` scrolls itself rather than through `AutoScroll`. The tray is PlatformHeads.WindowsForms' `NotifyIconTray`, which builds its menu through `MenuOnOpening`, with this app's icons and menu palette passed in by `WindowsTray`, and `IssueLauncher` and `LinkLauncher` sit on PlatformHeads.Core's `IssueLink` and `LinkOpener`, all shared with DiffEngineTray. A fix to any of that goes to PlatformHeads.
- `src/BuildMonitor.Native/` — macOS and Linux head (`BuildMonitor.Tray`) over the C ABI in `native/include/bm.h`; Swift/AppKit on macOS (`native/swift`), raylib + Dear ImGui on Linux (`native/`). Binaries are committed under `runtimes/{rid}/native` and regenerated by the `build-native` workflow, which opens a PR. The Linux library is built in a `manylinux_2_28` container, so it needs no glibc newer than 2.28: built on the runner's own Ubuntu 24.04 it needed 2.38, and would not load on Ubuntu 22.04 or Debian 12. It is linked with `--as-needed`, since that container's linker otherwise records libSM and libICE, which a stock Ubuntu lacks, and `build-native` fails a build above the floor or one whose `NEEDED` entries are outside a short list. The Linux tray is PlatformHeads.Linux' `StatusNotifierTray`, a StatusNotifierItem over D-Bus in managed code, opened by `LinuxTray` with this app's names and pictures, and the macOS one is PlatformHeads.Mac's `StatusItemTray`, opened by `NativeTray` once `bm_tray_init` has made the application a tray app's. Its C ABI, `platformheads_tray.h`, is exported by the same native library, which links PlatformHeads' `PlatformHeadsMacTray` beside bm.h, and its events are pumped by `bm_present` with the window's, which asks the tray's `StatusTray.shared.hasInput` so a click ends the wait. It rode in `bm_present` itself until BM_VERSION 22, which took it out of the frame and the input. The tray's model (`TrayModel`, `TrayMenuItem`, `TrayInput`, `Notification` and `ITray`) is PlatformHeads.Core's, and `Directory.Build.props` names the generic ones for `TrayIconKind`; so is run at login, which `AppLogin` names for this app. A fix to any of the tray goes to PlatformHeads. A logoff saves the run history there too, as `MonitorProgram.SessionEnding` does on Windows: the X server going is heard through `bm_on_display_lost` (`ph::OnDisplayLost`), which `NativeMonitorWindow` takes as `ILoopHooks.SessionEnding`, since Xlib then ends the process with `exit(1)`; on macOS the same callback is PlatformHeadsMac's `TerminateGuard`'s `sessionEnding`, run at a logout, restart or shutdown from inside the present that pumped AppKit's quit, which AppKit then lets end the process, since refusing the quit, as a quit from the Dock still is, cancelled the logout; and SIGTERM and SIGHUP through PlatformHeads.Core's `SessionEndSignals`, which `MonitorProgram.RunOwned` holds for every head, since .NET ends the process on either with no `finally` run. To see both work, build the library against a PlatformHeads working tree, run the head under Xvfb, and kill Xvfb or send the head SIGTERM: the log says the history is being saved before the process ends.
- The build and packaging of the heads is PlatformHeads' (`D:\Code\PlatformHeads`, github.com/SimonCropp/PlatformHeads), which DiffEngine's viewer is to share: it was a copy here, and fixes made to DiffEngine's copy did not reach this one. Eight pins name one tag of it and move together: the `uses:` of `.github/workflows/build-native.yml`, the `GIT_TAG` in `native/CMakeLists.txt`, `PlatformHeads`, `PlatformHeads.Core`, `PlatformHeads.Linux`, `PlatformHeads.Mac` and `PlatformHeads.WindowsForms` in `Directory.Packages.props`, and the `PlatformHeads` package in `native/swift/Package.swift`, all at 0.22.0. So is the native runtime under both heads' drawing: the C++ one `bm.cpp` calls as `ph::` (the window, GLFW's input as it happened, which frames are built and drawn, the renderer, the fonts and fontconfig, and the label helpers) and the Swift `PlatformHeadsMac` the AppKit head imports (`HeadWindow`, `EventPump`, `TerminateGuard`, `NapGuard`, `KnobScroller`, `ScrollerTravel`, `WheelNotches`, `ToolTipRegions`, `StringBlob`, `Capture`, `Clipboard`, `WindowPlacement` and `StatusItem`), both DiffEngine's and taken from there. The workflow is its reusable `build-native`; the CMake module pins raylib and Dear ImGui and carries the raylib 6.0 option workarounds; the package's targets publish and bundle the `PlatformHead` items of `BuildMonitor.csproj` (`PH0001` for a native head with no library, `PH0002` for an apphost that was not staged). A fix to any of that goes there, not here. To build the Linux library by hand, from the repository root: `docker run --rm -v "$PWD:/src" -v "D:/Code/PlatformHeads/native:/ph:ro" -w /src -e LIBRARY=buildmonitor_ui "quay.io/pypa/manylinux_2_28_$(uname -m)" bash /ph/build-linux.sh`.
- `src/BuildMonitor/` — the one package (`dotnet tool install -g BuildMonitor`). A launcher that starts the head for the current RID from `heads/{rid}/`, plus the `mcp` (stdio MCP server) and `status` verbs. It is `WinExe` so the tool shim is GUI subsystem and can sit in the Run-at-login key. Set `BuildMonitor_Head` to a head executable to run a local build through it.
- Heads are bundled, never packaged on their own.

## Code style

Enforced as build errors by `.editorconfig` (written by ProjectDefaults) and `TreatWarningsAsErrors`:

- No namespaces in app or test code. `var` everywhere. Expression-bodied members. Target-typed `new()`. Collection expressions. No `this.`. No accessibility modifiers on private members. camelCase fields with no underscore. Braces always, Allman.
- Lambda parameters are `_`, even when used (`Select(_ => _.Name)`), and in a nested lambda too, shadowing the outer one. Only a lambda whose body still needs an outer `_` gets a descriptive name.
- No single-letter locals other than loop counters; no abbreviations in identifiers (`context` not `ctx`).
- StringSyntaxAttributeAnalyzer (SSA001 to SSA012) follows what a string holds. Tag a member or parameter with the short form (`[Uri]`, `[Json]`), a method with `[return: Uri]`, and a local with a `//language=uri` comment on the line above. Tag it only where that is always what it holds: `BuildArtifact.Id` is a URL to some providers and a number to others, so those that read it as a URL name it `url` first. `[Any]` is for what passes on a string of any syntax untouched, as `FakeHttpHandler`'s bodies do, never a way to quiet a warning, and neither is suppressing one. A clean build does not mean everything is tagged: an interpolated string is not followed, so a helper that returns JSON built from one takes `[return: Json]` without being asked. A run of objects with no brackets around it is not JSON, and stays untagged.
- One type per file. XML doc comments explain the failure mode a design guards against.
- Tests: TUnit `[Test]`, `await Assert.That(x).IsEqualTo(y)`, `await Verify(...)`, `[Arguments]` for parameterisation, snapshots flat beside the test file.
