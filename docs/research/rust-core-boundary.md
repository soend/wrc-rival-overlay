# What the plugin and a Rust core would pass to each other

Researched on 2026-12-08 for [ticket #34](https://github.com/soend/wrc-rival-overlay/issues/34). If the tower's logic moves into a Rust library and the plugin becomes a thin C# layer that loads it, what crosses between the two, and how big is the port? [The research for ticket #31](https://github.com/soend/wrc-rival-overlay/blob/512c0a2db4c90bc9363fae6f04b60c0796e14c24/docs/research/rust-app-cost.md) showed that .NET Framework 4.8 can call a Rust `cdylib` through `DllImport`, that a panic must be caught with `catch_unwind`, and that cargo-xwin builds the 32-bit DLL here. This file does not repeat that. It states facts and a candidate shape and makes no decision. The decision belongs to [ticket #27](https://github.com/soend/wrc-rival-overlay/issues/27).

How to read it. Source references without a link are files in this repo at commit `2888cd9` on `main`. "Measured here" means I ran it on the Linux development machine on the day above, in throwaway projects outside the repo, with Rust 1.100.1, cargo-xwin 0.24.2, the .NET 10.0.203 SDK and a 16-core Xeon E5-2620 v4. Nothing ran on Windows or under SimHub. Line counts are `wc -l` over `*.cs` files with `obj/` and `bin/` left out, so they include comments and blank lines.

## Short answer

- The plugin touches Core and Web in a small number of places, and nearly all of them pass through one class. `OverlayHost` builds the `LiveOverlay` (Web), which owns the RaceNet client, the tower, the feed and the page server. Outside it, the plugin uses Core for the telemetry sample, the settings types, the status line's inputs, the list of clubs, and four small pieces the sign-in leans on: `IClock`, `IRaceNetTransport`, `HttpRaceNetTransport` and `IAccessTokenProvider`.
- The telemetry can cross every frame as one flat struct passed by pointer. Measured here on Linux with .NET 10, that call costs about 130 ns including `catch_unwind` and a mutex, against about 55 ns for the same copy under a C# lock. The same sample as JSON text costs about 3.3 µs. At 60 updates a second either is well under 0.1 % of one core. .NET Framework on Windows was not measured.
- Most data never crosses. If Rust also serves the page and calls RaceNet, the tower state and the RaceNet boards stay inside Rust. What crosses is the settings and the access token going in, and the status line, the port, the server error, the test tower flag, the rally to remember, the list of clubs and log lines coming out. The settings and the outgoing snapshot suit JSON. The per-frame sample suits a struct.
- Today's code raises four events from Core and Web to the plugin and asks the plugin for an access token through an async interface. Polling one JSON snapshot from the timer the plugin already runs once a second replaces all four events and the token request, at the price of up to one poll interval of delay. Only log lines lose something by polling: lines still queued in Rust are lost if Rust aborts.
- The settings screen, the sign-in window, the preview window, the toggle action, the Windows notifications, DPAPI and everything that calls SimHub stay C#. How much of the sign-in's logic moves with the core is the main open choice on the boundary's shape.
- csbindgen 1.9.8's output builds for `net48` with the repo's own analyzer settings and warnings as errors, in both its function-pointer and delegate styles. interoptopus 0.16.7's C# output does not: 118 distinct errors, because it is written for .NET 7 and later (`[LibraryImport]`, `[UnmanagedCallersOnly]`, custom marshallers, `required` members). The same file builds for `net10.0`.
- The port is Core and Web, 5,182 lines of C#, plus the replay tool's 465 if it moves too. About 6,070 lines of tests are about the moved code and would be rewritten in Rust. The plugin's own 2,557 lines of tests stay C#, with the 411 lines of `OverlayHostTests` rewritten against the boundary. Taking the sign-in's logic along adds 1,237 lines of plugin code and 1,055 lines of its tests.

## 1. Where the plugin calls into Core and Web today

I listed every public type in `src/WrcRivalOverlay.Core` and `src/WrcRivalOverlay.Web` and searched the plugin's `.cs` files for each name. These are the hits, grouped by what a boundary would have to offer instead.

### The tower pipeline

| Plugin file | Uses | What it does with it |
| --- | --- | --- |
| `Logic/OverlayHost.cs` | `LiveOverlay`, `IOverlayListener`, `SplitsCache`, `SavingTransport`, `IRaceNetTransport`, `TowerSettings`, `PreviousRally`, `TelemetrySample`, `ClubMembership`, `RaceNetResult`, `IClock` | Builds the whole pipeline, pushes samples, re-reads settings, moves the server to a new port, turns the test tower on and off, loads the clubs, and listens to four events |
| `RivalTowerPlugin.cs` | `HttpRaceNetTransport`, `SplitsCache`, `HttpListenerOverlayListener`, `SystemClock` | Makes the objects `OverlayHost` takes, once per SimHub run |
| `Logic/TelemetryReader.cs` | `TelemetrySample` | Copies 11 SimHub properties into a sample on every `DataUpdate` |

`OverlayHost` hands `LiveOverlay` these delegates and objects, each a call from Core back into the plugin today: the settings (`Func<TowerSettings>`, read on every use), the account name (`Func<string>`), the listener factory (`Func<int, IOverlayListener>`), the log (`Action<string>`), the transport, the clock and the token provider. It subscribes to `StatusChanged`, `ServerChanged`, `TestTowerChanged` and `Identifier.PreviousRallyChanged` (`OverlayHost.cs`, constructor). It reads `Status`, `ServerError`, `Port` and `ShowTestTower`, and calls `Start`, `Serve`, `Push`, `Refresh`, `Client.GetClubsAsync` and `Dispose` (`OverlayHost.cs`, `LiveOverlay.cs`).

### Settings

`Logic/PluginSettings.cs` is the record SimHub saves. It uses Core's `TowerOrder`, `TimeTrialBoard`, `OverlayCorner`, `OverlayAppearance`, `OverlayTextSizes`, `PreviousRally` and `TowerSettings`, and turns itself into a `TowerSettings` with `ToTowerSettings()`. `SettingsControl.xaml.cs` uses `TowerOrder`, `TimeTrialBoard`, `OverlayCorner` and the constants `TowerSettings.MinStandingsRows` and `MaxStandingsRows`.

### The status line

`Logic/StatusLine.cs` turns Core's `TowerStatus`, `TowerStatusKind`, `StageMatch` and `TimeTrialRoute` into the line and banner colour on the settings screen. It is 120 lines of plain text formatting. The app needs the same lines, so it is a candidate to move.

### The settings screen's list of clubs

`OverlayHost.LoadClubsAsync` returns `RaceNetResult<IReadOnlyList<ClubMembership>>` from the shared RaceNet client, so the clubs call shares the client's pacing. A `ClubMembership` is an id, a name and an active flag (`ClubMembership.cs`).

### The sign-in

The sign-in lives in the plugin, but it leans on four Core pieces.

- `SignInSession` implements Core's `IAccessTokenProvider`, which the RaceNet client calls for a token and again after RaceNet refuses one. It also calls `IRaceNetTransport.GetAsync` to read the account name.
- `RaceNetTokenProvider` builds its renewal and sign-out addresses from `HttpRaceNetTransport.BaseAddress`.
- `SignInSession`, `SignInPageWatch` and `RaceNetTokenProvider` take Core's `IClock`. `WebViewSignInBrowser` and `RivalTowerPlugin` use `SystemClock`.

Those four files are 118 lines (`IClock.cs` 28, `HttpRaceNetTransport.cs` 39, `IRaceNetTransport.cs` 33, `IAccessTokenProvider.cs` 18). If the sign-in stays C#, they stay C# too, in the plugin or a small shared library.

### Not used by the plugin

The plugin never reads `OverlayState`, a board, a rival or a gap. `TowerPreview` loads the page from `BrowserSourceAddress` like Streamlabs does, so the preview needs only the address and the test tower switch. `TowerPreview.cs` mentions `Rival` only in text.

## 2. Telemetry every frame

### How it arrives today

`RivalTowerPlugin.DataUpdate` runs on SimHub's data thread "about 60 times a second" (comment in `RivalTowerPlugin.cs`; `UpdateRate` logs the real rate once a minute). It reads 11 properties through `PluginManager.GetPropertyValue` into a `TelemetrySample` (`TelemetryReader.cs`) and calls `OverlayHost.Push`, which goes to `RivalTower.Push`. That takes the tower's lock, runs the stage event deriver, and publishes a new state only when an event happened or a result hold is running (`RivalTower.cs`, `Push`).

Reading SimHub's properties is SimHub's API and stays C#. What crosses is the finished sample: two packet ids, four small integers, a flag and four doubles (`TelemetrySample.cs`). The struct holds nothing that needs marshalling, so `DllImport` can pass a pointer to it with no copying by the runtime.

### What a call costs

Measured here: a .NET 10 console program on Linux calling a Rust `cdylib` through the csbindgen declarations, 2 million calls after a warm-up, three runs.

| Call | Per call |
| --- | --- |
| C# only: build the struct and copy it under a `lock` | 52 to 59 ns |
| `rt_push_sample(core, &sample)`: struct by pointer, Rust copies it under a `Mutex` inside `catch_unwind` | 128 to 129 ns |
| `rt_push_sample_json`: format the sample as JSON in C#, encode UTF-8, parse with serde_json in Rust | 3.3 µs |
| `rt_poll`: Rust builds a JSON snapshot, C# decodes it and frees the buffer | 1.7 to 1.8 µs |

At 60 calls a second the struct costs about 8 µs of CPU a second and the JSON about 0.2 ms. Neither matters next to a 16 ms frame. These are CoreCLR numbers on Linux. .NET Framework 4.8 on Windows runs a different P/Invoke path and was not measured, so treat them as the order of size only.

### Layout on 32-bit Windows

Measured here: in the probe's struct, the doubles follow four `i32` fields that end at byte 36. For `i686-pc-windows-msvc` a compile-time assertion shows Rust puts the first double at offset 40 and makes the struct 72 bytes. Whether .NET Framework's x86 layout of the generated `[StructLayout(LayoutKind.Sequential)]` struct agrees was not checked, since it needs a run on Windows. Putting the 8-byte fields first and the small ones last leaves no interior padding to disagree about, and an exported `rt_sample_size()` lets the plugin compare with `Marshal.SizeOf` once at start.

### A sample the Rust side reads itself

For the app, ticket #25 settled that the game sends a `rivaltower` structure over UDP. A Rust core would decode those packets into the same struct. So the struct is the natural shape both hosts feed: the plugin from SimHub's properties, the app from its own socket.

## 3. Which way each piece goes, and in what form

This assumes the Rust core also serves the page and calls RaceNet, as `LiveOverlay` does today. Section 5 covers the other choice.

| Data | Direction | When | Form | Why |
| --- | --- | --- | --- | --- |
| Telemetry sample | C# to Rust | Every `DataUpdate` | Flat struct by pointer | Fixed set of numbers, called most often |
| Settings | C# to Rust | Start, and after each change | JSON | `PluginSettings` has 30 fields, colours as text and two nullable ids. It changes rarely. SimHub already saves it as JSON. |
| Account name | C# to Rust | When the sign-in learns it | UTF-8 text | The tower shows it on the Driver's row until a board lists them |
| Access token | C# to Rust | After each renewal, and empty on sign-out | UTF-8 text | The sign-in stays C# in the narrow shape below |
| Test tower on or off | C# to Rust | Preview window, settings screen | Integer flag | |
| Tower state | Stays in Rust | Each change | The page's JSON over server-sent events | The plugin never reads it. The preview loads the page. |
| RaceNet boards, splits, standings | Stay in Rust | | | Only the tower reads them |
| Status line and tone | Rust to C# | Poll | In one JSON snapshot | Text plus one of three tones |
| Port and server error | Rust to C# | Poll | Same snapshot | The settings screen shows the address and the error |
| Rally to remember | Rust to C# | Poll | Same snapshot | `OverlayHost.RememberRally` writes it into the saved settings |
| Token wanted | Rust to C# | Poll | Same snapshot | Replaces `IAccessTokenProvider` |
| Log lines | Rust to C# | Poll | Same snapshot, as a list | Go to SimHub's log |
| List of clubs | Rust to C# | On request | JSON, from a blocking call | Called on a worker thread, see section 4 |

JSON or structs. Text and lists cross a C boundary as a pointer and a length either way, and each Rust-owned buffer needs an exported free function ([csbindgen README](https://github.com/Cysharp/csbindgen), "String and Array(Span)": "`Vec<>` can not send to C# so require to convert pointer and control memory manually"). A struct for the status snapshot would still hold strings and a list, so it would need the same buffer handling field by field. JSON costs microseconds here and keeps one schema per message. The settings already are JSON on disk. So JSON for everything except the per-frame sample is the plain choice, at the price of two hand-kept schemas, one in serde types and one in C#. csbindgen generates neither.

## 4. Callbacks, and where polling avoids them

### What calls back today

| Today | Who calls whom | With a Rust core |
| --- | --- | --- |
| `StatusChanged`, `ServerChanged`, `TestTowerChanged` | Core to plugin, on any thread, "some of them under the tower's lock" (`OverlayHost.cs`) | Poll. The plugin rebuilds the status line from the snapshot. |
| `PreviousRallyChanged` | Core to plugin | Poll. Saving within a second is what `OverlayHost` already does (`RefreshInterval`). |
| `Func<TowerSettings>`, `Func<string>` account name | Core reads plugin state on every use | Push on change. Rust keeps its own copy. |
| `IAccessTokenProvider.GetAccessTokenAsync` and `RenewAccessTokenAsync` | Core asks the plugin, and waits | Push the token on change, and set "token wanted" in the snapshot when RaceNet refuses it. The plugin renews and pushes the new one. |
| `Action<string>` log | Core to plugin | Poll a queue of lines |
| `IRaceNetTransport.GetAsync` | Core to plugin's `HttpClient` | Gone if Rust calls RaceNet itself |
| `Func<int, IOverlayListener>` | Core opens the plugin's `HttpListener` | Gone if Rust serves the page |
| `IClock` | Core reads the time | Gone. Rust uses its own clock. Tests inject one in Rust. |

### Polling

`OverlayHost` already runs a one-second timer (`RefreshInterval`). One `rt_poll` there returns everything the plugin shows. Measured above, it costs under 2 µs. Polling four times a second would bring the status line within 250 ms of a change, closer to today's immediate events, for about 7 µs a second.

What polling costs.
- A RaceNet call that got a refusal waits for the plugin's next poll before it has a fresh token. Today the renewal starts at once. With a one-second poll that adds up to a second to a call that already failed once.
- Log lines wait in Rust until the next poll. If Rust aborts, the last second of lines is lost with it, and those are the lines that would explain the abort.
- The plugin's settings screen hands events to its dispatcher today (`OverlayHost` comment). With polling it compares the snapshot with the last one and raises its own events, which keeps `SettingsControl` as it is.

### Calls that block instead of calling back

`LoadClubsAsync` and, in the wide shape, offering a sign-in token and signing out, wait for RaceNet. A blocking Rust function called from a C# worker thread (`Task.Run`) returns the answer without any callback. `SettingsControl` already awaits these calls, so its code does not change.

### If callbacks are used

csbindgen supports them, and both generated styles build for `net48` (section 6). Three rules apply on .NET Framework.
- The delegate must stay referenced. "You must manually keep the delegate from being collected by the garbage collector from managed code. The garbage collector does not track references to unmanaged code" ([Marshal.GetFunctionPointerForDelegate](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.marshal.getfunctionpointerfordelegate?view=netframework-4.8)). The probe keeps it in a field.
- `[UnmanagedCallersOnly]`, the .NET 5 way to hand a static method to native code, does not exist on `net48`. Measured here: CS0234. So a callback on `net48` is always a delegate turned into a pointer.
- The C# callback must catch every exception. "Causing an unwind into Rust code from a foreign function that was called via a function declaration or pointer declared with a non-unwinding ABI, such as `"C"`" is undefined behavior ([Rust reference, panic](https://doc.rust-lang.org/reference/panic.html)).

The callbacks would also arrive on Rust's own threads, as Core's events do today, so the dispatcher hand-off stays.

## 5. What stays C# in the plugin

These use SimHub, WPF, WebView2 or Windows APIs and stay in C# in any shape.

| File | Lines | Why it stays |
| --- | --- | --- |
| `RivalTowerPlugin.cs` | 122 | SimHub's `IPlugin`, `IDataPlugin`, `IWPFSettingsV2`, settings saving, the toggle action, SimHub's log |
| `Logic/TelemetryReader.cs` | 95 | Reads SimHub's properties |
| `Logic/UpdateRate.cs` | 40 | Counts SimHub's updates |
| `SettingsControl.xaml` and `.xaml.cs` | 481 and 501 | The settings screen |
| `TowerPreview.cs` | 180 | The preview window, WebView2 |
| `SignInWindow.cs`, `WebViewSignInBrowser.cs` | 64 and 278 | The sign-in window, WebView2, the cookie read |
| `WindowsNotification.cs`, `PluginIcon.cs`, `WindowColors.cs` | 91, 26, 22 | Windows notifications and WPF |
| `DpapiProtector.cs` | 18 | `ProtectedData` |
| `Logic/PluginSettings.cs` | 199 | The record SimHub saves. With Rust it serialises to the settings JSON instead of `ToTowerSettings()`. |
| `Logic/UpdateChecker.cs`, `Logic/BuildVersion.cs`, `Logic/PluginPaths.cs` | 195, 44, 38 | The plugin's own release check, version and folders |

`OverlayHost.cs` (259 lines) stays as the C# owner of the native handle: it pushes settings, polls, and raises the events the settings screen listens to.

### The sign-in: two shapes

The sign-in is the one large piece that could go either way.

- Narrow. The sign-in stays C#: `SignInSession`, `RaceNetTokenProvider`, `TokenStore`, `RenewalSchedule`, `RefreshTokenExpiry`, `AccountName`, `CookieWatch`, `SignInPageWatch`, `SignInPage`, `SignInText`, 1,538 lines, plus the 118 lines of Core it leans on. Rust sees only the access token and the account name. The app, if written in Rust, then needs its own copy of the renewal and the token store. Ticket #23 requires both hosts to share one sign-in, which means the two copies must agree on the stored file and its DPAPI entropy.
- Wide. The token logic moves to Rust: `RaceNetTokenProvider`, `SignInSession`, `TokenStore`, `RenewalSchedule`, `RefreshTokenExpiry` and `AccountName`, 1,237 lines. The WebView2 window stays C#, and so do `CookieWatch`, `SignInPageWatch`, `SignInPage` and `SignInText` (301 lines), which watch the page. C# offers each refresh-token candidate it reads to a blocking `rt_offer_refresh_token`, which renews once and answers whether RaceNet took it, as the `accept` function does today (`ISignInBrowser` in `SignInSession.cs`). The snapshot gains the sign-in line, a request for a silent renewal in the hidden browser, a request to clear the browser profile, and a notification to show. DPAPI is reachable from Rust through the `windows` crate (ticket #31's research), so the token store can move too. The app and the plugin then share one renewal and one token store.

## 6. csbindgen and interoptopus against net48

Measured here. Each generator ran over a small Rust library, and its C# went into a `net48` class library with `PlatformTarget` x86, `AllowUnsafeBlocks`, `Microsoft.NETFramework.ReferenceAssemblies` 1.0.3, and the repo's own `Directory.Build.props` and `.editorconfig`: analyzers at `10.0-recommended`, `LangVersion` 14.0, warnings as errors.

### csbindgen 1.9.8 (2026-05-20)

The probe library has 11 exported functions with the candidate shape: create and free, push a sample struct, push JSON, set settings, set the token, poll, load clubs, free a buffer, a callback setter and a deliberate panic. `build.rs` runs csbindgen over `src/lib.rs`.

- With the default `csharp_use_function_pointer(true)`, csbindgen writes `[DllImport(..., CallingConvention = CallingConvention.Cdecl, ExactSpelling = true)]` declarations over raw pointers, and the callback parameter as `delegate* unmanaged[Cdecl]<byte*, int, void>`. 112 lines. The `net48` project builds with no warnings. A pointer from `Marshal.GetFunctionPointerForDelegate`, cast to that type, satisfies the parameter.
- With `csharp_use_function_pointer(false)`, the callback becomes an `[UnmanagedFunctionPointer(CallingConvention.Cdecl)]` delegate type. 115 lines. Also builds clean. The README offers this mode for Unity's `MonoPInvokeCallback`.
- The file opens with `// <auto-generated>`, which keeps the analyzers off it.
- It declares the functions and `#[repr(C)]` structs and nothing more. A 56-line hand-written wrapper turns pointers into strings, frees buffers and keeps the callback alive. There is no generated safe API. The [README](https://github.com/Cysharp/csbindgen) says this is on purpose: "csbindgen is designed to return primitives that do not cause marshalling".
- The same Rust library built for `i686-pc-windows-msvc` with cargo-xwin is a 183 KB `coff-i386` DLL exporting all 11 names undecorated, so `ExactSpelling = true` matches.
- `rt_panic_probe` returned `-1` with the panic caught by `catch_unwind`, measured on Linux.

### interoptopus 0.16.7 and interoptopus_csharp 0.16.7 (both published 2026-12-08)

The probe registers a struct, three functions, a callback type and the string helpers, and writes `Interop.cs` from a test, as its README shows. 853 lines.

- The `net48` build fails with 118 distinct errors. The causes: `[LibraryImport]` and its source generator (11 declarations), `MethodImplOptions.AggressiveOptimization` (60 uses), `[CustomMarshaller]`, `MarshalMode` and `[NativeMarshalling]` from `System.Runtime.InteropServices.Marshalling`, `[UnmanagedCallersOnly]`, and `required` members. None of these exist in .NET Framework 4.8. Without the `LibraryImport` generator, every function is left as a partial method without a body (CS8795).
- The same file builds for `net10.0` under the same repo settings.
- The README still says it emits "`[DllImport("my_lib")]` declarations". The 0.16.7 templates use `LibraryImport` (`templates/rust/fns/rust.cs`). Neither the README nor [the FAQ](https://interoptopus.rs/faq/) names a minimum .NET version.
- Its older backend, `interoptopus_backend_csharp`, last had a stable release as 0.14.25 on 2024-06-20. I did not try it.

So for a `net48` plugin, csbindgen is the generator that works, and the C# wrapper over it is written by hand.

## 7. How big the port is

### Code

| Project | Lines | Moves to Rust |
| --- | --- | --- |
| Core: `Tower` | 1,492 | Yes |
| Core: `RaceNet` | 1,162 | Yes. `HttpRaceNetTransport`, `IRaceNetTransport` and `IAccessTokenProvider` also stay C# in the narrow shape. |
| Core: `Overlay` | 774 | Yes. `overlay.html` (704 lines) and the fonts move as embedded files unchanged. |
| Core: `Gaps` | 441 | Yes |
| Core: `Telemetry` | 366 | Yes |
| Core: `Stages` | 285 | Yes |
| Core: `Rivals` | 140 | Yes |
| Core: `Time` | 28 | Rust gets its own. The C# copy stays for the sign-in. |
| Web | 494 | Yes, if Rust serves the page. `HttpListenerOverlayListener` (79) goes. |
| Core and Web | 5,182 | |
| Replay | 465 | Becomes a Rust binary, or a .NET program over the boundary |
| Plugin `StatusLine` | 120 | Candidate, so the app shares the text |
| Plugin sign-in logic, wide shape | 1,237 | Only in the wide shape |

Newtonsoft.Json is used in 10 Core files. With serde the hand parsing of RaceNet answers is likely shorter in Rust, but I ported nothing and have no Rust line count to offer.

New code either way: the Rust `extern "C"` layer (the probe's 11 functions are 174 lines with their comments), the generated C# declarations, the hand-written C# wrapper, and JSON types on both sides for the settings and the snapshot.

### Tests

The test project is one assembly, `tests/WrcRivalOverlay.Core.Tests`, 8,693 lines. It also compiles the plugin's `Logic/*.cs` in through a linked folder (`WrcRivalOverlay.Core.Tests.csproj`).

| Group | Lines | With a Rust core |
| --- | --- | --- |
| Core and Web tests and their helpers (`RivalTowerTests`, `StageIdentificationTests`, `RaceNetClientTests`, `StageEventDeriverTests`, `TimeTrialTests`, `OverlayServerTests`, `Fakes`, `ScandiaExpected` and the rest) | 5,888 | Rewritten as Rust tests over the same fixtures in `fixtures/`. `TimeTrialTests` and `TimeTrialEveryoneTests` also check status lines, which needs `StatusLine` in Rust. |
| Replay tests (`ReplayCommandTests`, `ReplayEndToEndTests`, `ScaledClockTests`, `LiveFixturesTests`, `LiveScandia`) | 186 | Follow the replay tool |
| Plugin `Logic` tests under `Plugin/` | 2,557 | Stay C#. `OverlayHostTests` (411) is rewritten against the boundary. `StatusLineTests` (122) moves if `StatusLine` moves. In the wide shape the sign-in tests (1,055) move to Rust. |
| `ReadmeTests` | 62 | Stays. It reads `.cs`, `.xaml` and `.html` under `src/` for every text the README quotes, so it must also read `.rs` files once texts live there. |

C# tests through the boundary. `OverlayHostTests` already starts a real host on port 0 and drives it (`OverlayHostTests.cs`). Against a Rust core it would load the Linux build of the library from the test project, which works with `DllImport` on .NET 10 here (the benchmark above does the same). That makes the C# test run need a `cargo build` first.

### The dev harness and the replay tool

- `dev/overlay-harness/index.html` frames `../../src/WrcRivalOverlay.Core/Overlay/overlay.html` and plays `test-tower.json`. The path changes when the page moves into the Rust crate.
- `test-tower.json` is written by `HarnessFileTests` from `TestTower.Sequence` and checked by it on every test run, with `WRC_UPDATE_HARNESS=1` to rewrite it. With `TestTower` in Rust, that test becomes a Rust test with the same switch.
- The replay tool (`src/WrcRivalOverlay.Replay`, .NET 10) builds a `LiveOverlay` with a `FixtureTransport` and a `ScaledClock`, and prints the tower's `StateChanged` and `StatusChanged` (`Program.cs`, `ReplaySession.cs`). It needs a scaled clock and a fixture transport inside the core, so as a Rust binary it sits naturally next to the core. As a .NET program over the boundary, the boundary would need a test-only way to swap the clock and the transport, and to read the tower state that the plugin itself never reads.

## 8. A candidate boundary

Not a decision. This is the narrow shape, which the probe built. Every function returns an error code or a null pointer after a caught panic. Text goes in as a UTF-8 pointer and length. Text comes out as an `RtBuffer` that C# copies and frees.

| Function | Thread on the C# side | Purpose |
| --- | --- | --- |
| `rt_abi_version() -> u32` | Init | The plugin refuses a DLL from another build |
| `rt_sample_size() -> i32` | Init | Compared with `Marshal.SizeOf<RtSample>()` |
| `rt_core_new(config_json) -> *mut RtCore` | Init | Settings, the splits folder, the saves folder. Starts the server and the refresh. |
| `rt_core_free(core)` | End | Stops the server and the RaceNet work |
| `rt_push_sample(core, *const RtSample) -> i32` | SimHub's data thread | Every `DataUpdate` |
| `rt_set_settings(core, json) -> i32` | Settings screen | Applies at once. A new port moves the server. |
| `rt_set_account_name(core, utf8) -> i32` | Sign-in | |
| `rt_set_access_token(core, utf8) -> i32` | Sign-in | Empty means signed out |
| `rt_set_test_tower(core, u8) -> i32` | Settings screen, preview | |
| `rt_poll(core) -> *mut RtBuffer` | The plugin's timer | Status line and tone, port, server error, test tower, rally to remember, token wanted, last error, log lines |
| `rt_load_clubs(core) -> *mut RtBuffer` | Worker thread, blocks | The clubs for the pinned-club choice |
| `rt_buffer_free(*mut RtBuffer)` | Any | |

`RtSample` holds the 11 values `TelemetryReader` reads plus a flag for a missing session start id, with the doubles and 64-bit ids first.

The wide shape adds `rt_offer_refresh_token(core, utf8) -> i32` (blocks), `rt_sign_out(core) -> *mut RtBuffer` (blocks), and snapshot fields for the sign-in line, a silent renewal request, a profile clear request and a notification.

What the C# side must guard, whatever the shape. `rt_core_free` while the data thread is inside `rt_push_sample` frees memory in use, so the wrapper holds the pointer in a `SafeHandle`, which .NET Framework has, or behind its own lock. A DLL missing or built for the wrong bitness surfaces as `DllNotFoundException` or `BadImageFormatException` on the first call (ticket #31's research), so `Init` should make one cheap call, `rt_abi_version`, inside a `try`.

## Still unconfirmed

- The cost of a P/Invoke call on .NET Framework 4.8 on Windows. Only CoreCLR on Linux was measured.
- Whether .NET Framework's x86 layout of `RtSample` matches Rust's `i686-pc-windows-msvc` layout when 8-byte fields follow 4-byte ones. Ordering the 8-byte fields first avoids the question.
- Whether any of the probe runs inside SimHub. Nothing was loaded on Windows.
- The Rust port's size in lines. Nothing was ported. The counts above are the C# to be replaced.
- Whether interoptopus's older 0.14 C# backend builds for `net48`.
