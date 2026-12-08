# What writing the app in Rust would cost

Researched on 2026-12-08 for [ticket #31](https://github.com/soend/wrc-rival-overlay/issues/31). It asks what writing the app, the standalone program that serves the tower without SimHub, in Rust would cost next to C# on .NET. The .NET side is in [the research for ticket #22](https://github.com/soend/wrc-rival-overlay/blob/edac5d1f3f8603285395027db7058d9822e1aa08/docs/research/app-ui-framework.md) and in [the research of 2026-12-06](standalone-without-simhub.md). This file does not repeat them. It states facts and trade-offs and makes no decision.

How to read it. Every claim has its source next to it. "Measured here" means I ran it on the Linux development machine on the day above, in throwaway probe projects outside the repo, with Rust 1.100.1 and cargo-xwin 0.24.2 installed into a scratch folder. Every probe was built for Windows and none was run, because there is no Windows machine and no Wine here. So the build results and sizes are real, and the run-time behaviour is untested. MB means 1,000,000 bytes.

## Short answer

- The plugin can call a Rust library. .NET Framework 4.8 calls native DLLs through `DllImport`, a C# project for `net48` with such calls builds here, and a Rust `cdylib` for 32-bit Windows builds here too. The costs are a second toolchain in the release, a hand-kept C boundary where every string and list crosses as bytes, and one new failure mode: a crash in the Rust code takes SimHub down with it, and the plugin cannot catch it.
- SimHub's bitness decides which Rust target the plugin needs. A 2023 forum post says an x64 plugin did not load, which points to a 32-bit SimHub. Nothing on SimHub's own pages confirms it.
- For the window, Slint with its Fluent style and Microsoft's new `windows-reactor` crate both build here with a tray icon and WebView2. Reactor draws real WinUI 3 controls but is a preview and needs the Windows App Runtime installed. Slint draws its own Fluent look and needs an attribution under its free licence. `windows-rs` itself still has no WinUI XAML.
- The sign-in maps across. `wry` and Microsoft's `windows-webview` both read cookies through WebView2's cookie manager, the same call the plugin makes, and both let the app choose the profile folder. DPAPI is a plain Win32 call, so the app can read the token the plugin stored.
- The Linux machine builds the Windows `.exe` with cargo-xwin, with no C compiler and no Windows SDK installed by hand. It cannot run the Windows parts. Tests of the platform-free logic run natively on Linux. The GNU target needs MinGW, which is not installed here.
- The crates are mature. tokio, hyper, reqwest and serde_json each pass a billion downloads. axum is still 0.x and `tiny_http` has had no release since 2022.
- Size is where Rust wins clearly. The full probe, with a Slint window, tray icon, WebView2, HTTP server, UDP listener, HTTPS client and DPAPI, is one 10.4 MB `.exe`, 5.6 MB zipped, that needs nothing installed beyond WebView2. The .NET 11 WPF probe from #22 is 146.4 MB self-contained, or 1.1 MB plus a 62.3 MB runtime install.

## 1. A Rust library inside the SimHub plugin

### Can .NET Framework 4.8 call it

Yes, through platform invoke. Nothing here is new to .NET Framework.

- `DllImport` with `CallingConvention.Cdecl` calls an exported C function. `UnmanagedType.LPUTF8Str` marshals a C# string as UTF-8, and the enum page lists it for .NET Framework 4.8 ([UnmanagedType](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.unmanagedtype?view=netframework-4.8)).
- The other direction has no helper. `Marshal.PtrToStringUTF8` exists only in .NET Core and later, not in .NET Framework ([Marshal.PtrToStringUTF8](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.interopservices.marshal.ptrtostringutf8?view=net-11.0), Applies to). A string coming back from Rust is copied out as bytes and decoded by hand.
- `NativeLibrary.SetDllImportResolver`, the modern way to point `DllImport` at a file, is ".NET Core 3.1 and .NET 5+" only ([Native library loading](https://learn.microsoft.com/en-us/dotnet/standard/native-interop/native-library-loading)). On .NET Framework the Windows loader's own search applies. For an unpackaged app it looks in the loaded-module list first, then in "the folder from which the application loaded" ([DLL search order](https://learn.microsoft.com/en-us/windows/win32/dlls/dynamic-link-library-search-order)). The plugin's files already go into the folder that holds `SimHubWPF.exe` (README, step 2), so a Rust DLL copied there is found. Calling `LoadLibrary` with a full path before the first call also works, because the loader then finds the DLL in the loaded-module list.

Measured here:

- A Rust library with `crate-type = ["cdylib"]` and four `extern "C"` functions builds for `i686-pc-windows-msvc` with `cargo xwin build --xwin-arch x86,x86_64`. The DLL is 1.68 MB with reqwest's blocking HTTPS client in it, exports the four names unmangled, and is `coff-i386`. Without `--xwin-arch x86` the link fails because cargo-xwin downloads only the 64-bit Windows libraries by default.
- A C# project for `net48`, `PlatformTarget` x86, with `DllImport` declarations, an `LPUTF8Str` parameter, an `unsafe` byte pointer and the hand-written UTF-8 read, builds with `dotnet build` on this machine, as the plugin does today. It copies the Rust DLL into its output.

### SimHub's bitness

The native DLL must match the process: a 32-bit process cannot load a 64-bit DLL. I could not settle SimHub's bitness from a primary source.

- A plugin author wrote on SimHub's forum in December 2023 that "the plugin being x86 but the dll I need to import is x64" gave errors, and that "targeting the x64 platform in Visual Studio" stopped the plugin from loading ([forum thread](https://www.simhubdash.com/community-2/simhub-support/is-it-possible-to-create-an-x64-plugin), no replies). That points to a 32-bit SimHub, at least then.
- SimHub installs into `C:\Program Files (x86)\SimHub` (README), and its download page asks for "Windows 11 x64 minimum" (cited in [the research of 2026-12-06](standalone-without-simhub.md)). Neither settles the process bitness.
- I tried to read `SimHubWPF.exe` out of the 9.13.8 installer. `innoextract` 1.9 does not support its Inno Setup 6.4.3 format. Task Manager's "Platform" column on the gaming PC answers it in seconds.
- Rust has both targets at tier 1 for MSVC. `i686-pc-windows-msvc` is "32-bit MSVC (Windows 10+ ...)" and `x86_64-pc-windows-msvc` is "64-bit MSVC (Windows 10+ ...)" ([platform support](https://doc.rust-lang.org/nightly/rustc/platform-support.html)). Shipping both DLLs and loading the right one by full path covers either answer, at the price of two builds.

### What it costs in build steps

- The release workflow gains a Rust toolchain and a `cargo xwin build` per target before the .NET build, and the zip gains one or two DLLs. Today the workflow has a Linux and a Windows job and pins `dotnet-version: 10.0.x` (#22 research).
- The boundary is written twice: the Rust `extern "C"` functions and the C# `DllImport` declarations. Generators exist. [csbindgen](https://github.com/Cysharp/csbindgen) 1.9.8 writes the C# side from Rust. By default it emits `delegate* unmanaged[Cdecl]` function pointers, a C# 9 feature, and `csharp_use_function_pointer(false)` falls back to delegates for older runtimes such as Unity's. [interoptopus](https://github.com/ralfbiedert/interoptopus) 0.16.7 is another. Neither says it targets .NET Framework, so its output would need checking against `net48`.

### Passing data

- Only C types cross: integers, floats, pointers, `#[repr(C)]` structs. A Rust `String`, `Vec` or `enum` with data does not. csbindgen's README shows the usual patterns: strings as a pointer plus length or a null-terminated buffer, and Rust-owned memory that "must be freed in Rust" through an exported free function ([csbindgen](https://github.com/Cysharp/csbindgen)).
- In practice the tower state, the RaceNet boards and the settings would cross as JSON strings, or as a handful of flat structs. The Core today hands rich C# objects to the plugin, so every type the plugin reads becomes either a struct definition kept in step on both sides or a JSON schema kept in step on both sides.
- Callbacks from Rust into C#, such as "the tower changed", need a function pointer from a C# delegate that the plugin keeps alive itself, or else a polling call.

### Failure modes

- A Rust panic that reaches an `extern "C"` function aborts the process. "As of 1.81, the non-unwind ABIs (e.g., `"C"`) will now abort on uncaught unwinds" ([Rust 1.81 release notes](https://blog.rust-lang.org/2024/09/05/Rust-1.81.0/)). Every exported function needs `catch_unwind` to turn a panic into an error code. The probe does this.
- A memory fault in native code is a corrupted-state exception. "By default, the common language runtime (CLR) does not deliver these exceptions to managed code, and the `try`/`catch` blocks ... are not invoked for them" ([HandleProcessCorruptedStateExceptionsAttribute](https://learn.microsoft.com/en-us/dotnet/api/system.runtime.exceptionservices.handleprocesscorruptedstateexceptionsattribute?view=netframework-4.8)). The plugin today wraps every WebView2 call so a failure never becomes "an exception into SimHub" (`WebViewSignInBrowser.cs`). With a native core, a fault in Rust ends SimHub mid-stage and the plugin cannot stop it.
- A missing or wrong-bitness DLL shows up only when the first call runs, as a `DllNotFoundException` or `BadImageFormatException`. The plugin can catch those.
- A mismatch between the C# declaration and the Rust signature is not caught by either compiler. It corrupts memory or crashes at run time.

## 2. Rust UI options and the Windows look

The app's window needs, from #22: a tray icon with a menu, one settings window with about six sections of ordinary controls, a WebView2 window for the sign-in, and a WebView2 preview.

### Slint with its Fluent style

- The style is "based on the Fluent Design System", with `fluent-light` and `fluent-dark` variants, and "If no style is selected, `fluent` is the default on all platforms". It follows the system's light or dark setting ([Slint styles](https://docs.slint.dev/latest/docs/slint/reference/std-widgets/style/)). Slint draws the controls itself, so they are a copy of the Fluent look, as Avalonia's are.
- Tray icon: built in. `SystemTrayIcon` uses `Shell_NotifyIcon` on Windows, has `icon`, `tooltip`, a `clicked` callback and a right-click `Menu` ([SystemTrayIcon](https://docs.slint.dev/latest/docs/slint/reference/window/systemtrayicon/)). Measured here: the element is in the 1.19.1 compiler, and the crate's `system-tray` feature is on by default. The separate [tray-icon](https://docs.rs/tray-icon/latest/tray_icon/) crate also works, and the probe uses it.
- WebView2: Slint has none of its own. A `wry` WebView can be a child of a Slint window through the window's raw handle. Measured here: the probe does this with Slint's `raw-window-handle-06` feature and `WebViewBuilder::build_as_child`, and it builds. Whether the two cooperate on resizing and focus is untested.
- Renderer: the build enabled the FemtoVG and software renderers, and the `.exe` imports `opengl32.dll`. FemtoVG "needs OpenGL", Skia "requires Microsoft Visual Studio 2022" to build on Windows, and the software renderer needs no GPU ([backends and renderers](https://docs.slint.dev/latest/docs/slint/guide/backends-and-renderers/backends_and_renderers/)).
- Licence. Slint is under GPLv3, a royalty-free licence or a commercial one. The royalty-free licence covers "proprietary desktop, mobile, and web applications at no cost" if the app shows the `AboutSlint` widget in an About screen, or the "Made with Slint" badge on the public download page ([LICENSE.md](https://github.com/slint-ui/slint/blob/master/LICENSE.md), [royalty-free licence §2](https://github.com/slint-ui/slint/blob/master/LICENSES/LicenseRef-Slint-Royalty-free-2.0.md)). This repo is MIT. Under GPLv3 the released app as a whole would carry GPL terms. Under the royalty-free licence it needs the attribution.
- Maturity: 1.19.1 of 2026-11-24, 3.1 million downloads (crates.io).

### WinUI 3 from Rust

- `windows-rs` itself still has no XAML. A maintainer wrote in 2022 that "There are no plans to support UWP XAML or WinUI XAML at this time" ([issue #2153](https://github.com/microsoft/windows-rs/issues/2153)), and the earlier `windows-app` crate was archived on 2022-08-24 because the Windows App SDK was "too tied to .NET and Visual Studio" ([windows-app-rs](https://github.com/microsoft/windows-app-rs)). Microsoft's WinUI page names only C# and C++ ([WinUI 3](https://learn.microsoft.com/en-us/windows/apps/winui/winui3/), updated 2026-10-02).
- New since then: `windows-reactor`, in the same repo. "Build native WinUI 3 applications with Rust components, state, and typed messages. Reactor is a preview; public APIs may change." It builds the UI in Rust code, with no XAML files. It "targets runtime 2.6.4" of the Windows App Runtime and uses an installed runtime by default ([reactor readme](https://github.com/microsoft/windows-rs/tree/master/crates/libs/reactor)). First published 2026-04-27, now 0.101.0, 13,885 downloads (crates.io).
- Tray icon: yes. Its public API has `NotifyIcon` with `tooltip`, `menu` and `on_activate`, attached through `ApplicationView::notify_icon` (`public-api.txt` in the same folder). WebView2: yes, a `WebView2` element, and [windows-webview](https://github.com/microsoft/windows-rs/tree/master/crates/libs/webview) with its `reactor` feature hands back a typed WebView.
- Measured here: Microsoft's `notifyicon` sample, built against the published `windows-reactor` 0.101.0 with `windows-webview` and its `reactor` feature, builds for `x86_64-pc-windows-msvc` with cargo-xwin in 37 seconds. The `.exe` is 3.6 MB. Unlike the C# WinUI 3 probe in #22, which failed because its XAML compiler is a Windows program, this one has no XAML step.
- A self-contained build is a different matter. `windows-reactor-setup` stages the runtime beside the `.exe`, and "The first build needs network access and Windows `curl.exe` and `tar.exe`" ([reactor-setup readme](https://github.com/microsoft/windows-rs/tree/master/crates/libs/reactor-setup)). So a self-contained build is made on Windows, or the Driver installs the Windows App Runtime.
- Of the Rust options this is the only one that shows the real Windows 11 controls. It is also the youngest and says its API may change.

### Others

- [Tauri](https://github.com/tauri-apps/tauri) 2.13.0: the window is HTML, CSS and JavaScript in WebView2, with a Rust back end, "System tray icons" and NSIS or MSI installers. The tower page is already a web page. A Fluent look would be CSS the project writes itself. Its docs call cross-building Windows installers from Linux possible "with caveats", "not tested as much", and NSIS only: "`.msi` installers can only be created on Windows" ([Windows installer](https://v2.tauri.app/distribute/windows-installer/)).
- `egui` 0.38.0 and `iced` 0.14.0 draw their own non-Fluent look. `native-windows-gui` 1.0.13 (last release 2022-09-05) and `winsafe` 0.0.29 wrap the classic Win32 controls, the look of Windows 7 era dialogs. None of these come closer to Windows 11 than Slint.

## 3. The RaceNet sign-in through WebView2

What the plugin does today (`WebViewSignInBrowser.cs`, `CookieWatch.cs`, `RaceNetTokenProvider.cs`): it creates a WebView2 environment on a profile folder of its own, opens the RaceNet sign-in page, watches navigation, and reads the `RACENET-REFRESH-TOKEN` cookie for the RaceNet API host through `CookieManager.GetCookiesAsync`. It renews in a hidden WebView2 when needed, clears the profile on sign-out, and stores the refresh token encrypted with `ProtectedData` for the current user.

Each step has a Rust equivalent.

- `wry` 0.58.2 has `cookies_for_url(&self, url) -> Result<Vec<Cookie>>` ([WebView](https://docs.rs/wry/latest/wry/struct.WebView.html)). On Windows it calls `ICoreWebView2_2::CookieManager().GetCookies` and copies `IsHttpOnly` into the result ([wry source, `src/webview2/mod.rs`](https://github.com/tauri-apps/wry/blob/wry-v0.58.2/src/webview2/mod.rs)), the same WebView2 call as the plugin's, so HttpOnly cookies come back. It has `with_navigation_handler` and `with_on_page_load_handler` ([WebViewBuilder](https://docs.rs/wry/latest/wry/struct.WebViewBuilder.html)). The profile folder is `WebContext::new(Some(path))`, which on Windows sets WebView2's user data folder; instances with different options "must have different `data_directory`s" ([WebContext](https://docs.rs/wry/latest/wry/struct.WebContext.html)).
- `windows-webview` 0.101.0, Microsoft's crate, has `cookie_manager()`, `get_cookies`, `delete_all_cookies`, navigation events and `user_data_folder` (its `src` folder). It runs as its own window, as a child of any HWND, or inside Reactor ([readme](https://github.com/microsoft/windows-rs/tree/master/crates/libs/webview)).
- `webview2-com` 0.39.1 is the raw COM binding to the whole WebView2 API, built on the `windows` crate. It links `WebView2LoaderStatic.lib` by default, so no `WebView2Loader.dll` ships, except on the GNU targets ([webview2-rs](https://github.com/wravery/webview2-rs)). wry builds on it. With it the plugin's code ports call for call.
- The token store. `ProtectedData` "provides access to the Data Protection API (DPAPI)" ([ProtectedData](https://learn.microsoft.com/en-us/dotnet/api/system.security.cryptography.protecteddata?view=netframework-4.8)). The plugin calls it with an entropy value and `CurrentUser` (`DpapiProtector.cs`). Rust calls `CryptProtectData` and `CryptUnprotectData` from the `windows` crate with the same entropy. Measured here: the call compiles in the probe. That the app decrypts what the plugin wrote, which #23 requires for the shared sign-in, follows from both using DPAPI for the same user, and is untested.
- The WebView2 runtime itself is the same for every option: "The Evergreen WebView2 Runtime will be included as part of the Windows 11 operating system" ([distribution](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution)).

## 4. Building and testing on the Linux machine

### The MSVC target with cargo-xwin

- cargo-xwin "Cross compile[s] Cargo project to Windows msvc target". It downloads Microsoft's CRT and Windows SDK, and "By using this software you are consented to accept the license" Microsoft attaches to them. Its prerequisites list clang, and llvm-tools for assembly ([cargo-xwin](https://github.com/rust-cross/cargo-xwin)).
- Measured here, with no clang installed: every probe built. The first build spent 1 min 20 s downloading the CRT and SDK, and the x86 libraries cost another 1 min 23 s. The full UI probe compiled 330 crates in 1 min 57 s on 16 cores, and its size-tuned build with LTO took 3 min 10 s. None of the probe's crates compile C code. reqwest was built with `native-tls`, which uses Windows' own TLS on Windows. Its rustls back end would bring C or assembly code that needs clang.
- By default the `.exe` imports `VCRUNTIME140.dll`, which Windows does not ship. With `-C target-feature=+crt-static` in `.cargo/config.toml` it imports no C runtime DLL. Measured here, with `llvm-objdump`.

### The GNU target

Measured here: `cargo build --target x86_64-pc-windows-gnu` fails with "linker `x86_64-w64-mingw32-gcc` not found". The target is tier 1 ([platform support](https://doc.rust-lang.org/nightly/rustc/platform-support.html)), but it needs the MinGW-w64 cross compiler from the distribution's packages, and installing it needs root, which this session does not have. With the GNU target, `webview2-com` also needs `WebView2Loader.dll` shipped beside the `.exe` ([webview2-rs](https://github.com/wravery/webview2-rs)). cargo-xwin and MSVC is the path that works here today.

### With the UI framework chosen

- Slint, tray-icon, wry and webview2-com: build here. Measured.
- windows-reactor framework-dependent: builds here. Measured. Self-contained: needs Windows at build time (above).
- Tauri: possible with NSIS, LLVM, LLD and cargo-xwin, and its docs say "only ... as a last resort" (above). Not measured.

### Testing

- Measured here: a unit test of a packet decoder in the Rust library runs natively on Linux with `cargo test`. It ran once reqwest was left out, because `native-tls` on Linux needs the OpenSSL headers, which are not installed. A real core would put the HTTP client behind a feature, or use a TLS back end that builds on both.
- So the platform-free logic, the decoder, the tower and the RaceNet parsing, tests on Linux the way the C# Core's tests do today. The 8,599 lines of C# tests under `tests/` would be ported or rewritten for that code.
- Windows-only code, the window, WebView2, DPAPI and the tray, cannot run here. `cargo xwin test` runs tests "with wine installed" ([cargo-xwin](https://github.com/rust-cross/cargo-xwin)), and Wine is not installed. The release workflow's Windows job could run them.

## 5. Crates for the listener, the server and the RaceNet calls

Figures from the crates.io API on 2026-12-08: newest stable version, date it was published and all-time downloads.

| Job | Crate | Version | Date | Downloads | Notes |
| --- | --- | --- | --- | --- | --- |
| Async runtime | [tokio](https://github.com/tokio-rs/tokio) | 1.54.1 | 2026-10-21 | 1.31 billion | LTS lines 1.51.x to March 2027 and 1.53.x to September 2027 (README) |
| UDP telemetry | `tokio::net::UdpSocket`, or `std::net::UdpSocket` in the standard library | | | | No extra crate needed |
| Local HTTP server | [axum](https://github.com/tokio-rs/axum) | 0.8.9 | 2026-04-14 | 657 million | Has [Server-Sent Events](https://docs.rs/axum/latest/axum/response/sse/index.html), which the tower page's `/events` uses (`OverlayServer.cs`). Still 0.x. |
| HTTP underneath | [hyper](https://github.com/hyperium/hyper) | 1.13.1 | 2026-12-07 | 1.24 billion | Stable 1.x |
| Small blocking server | [tiny_http](https://github.com/tiny-http/tiny-http) | 0.12.0 | 2022-10-06 | 84 million | No release in four years |
| RaceNet calls | [reqwest](https://github.com/seanmonstar/reqwest) | 0.13.5 | 2026-09-08 | 1.01 billion | Async and blocking, cookies, JSON. Still 0.x. |
| RaceNet calls, blocking | [ureq](https://github.com/algesten/ureq) | 3.6.0 | 2026-12-05 | 301 million | |
| JSON | [serde_json](https://github.com/serde-rs/json) | 1.0.157 | 2026-12-07 | 1.78 billion | Replaces Newtonsoft.Json, used in 10 Core files |
| Win32, DPAPI | [windows](https://github.com/microsoft/windows-rs) | 0.101.0 | 2026-11-30 | 451 million | Microsoft's |

The probe used tokio, axum, reqwest with `native-tls` and serde_json together, and it builds. These are the most-used crates in their areas. The two 0.x versions mean minor releases may break the API, which is how Rust crates mark that.

## 6. Size and install next to a .NET 11 app

Measured here, `x86_64-pc-windows-msvc`, `crt-static`, Windows subsystem. "Zipped" is `gzip -9`.

| Build | `.exe` | Zipped | The Driver also installs |
| --- | --- | --- | --- |
| Rust: Slint, tray icon, wry WebView2, axum, UDP, reqwest, DPAPI, release profile | 17.9 MB | 8.1 MB | Nothing. WebView2 is in Windows 11. |
| The same with `opt-level = "s"`, LTO, one codegen unit, `panic = "abort"`, stripped | 10.4 MB | 5.6 MB | Nothing |
| Rust: windows-reactor tray sample with windows-webview | 3.6 MB | 1.1 MB | The Windows App Runtime, or a self-contained build made on Windows |
| Rust core as a 32-bit DLL for the plugin, with reqwest | 1.7 MB | | Nothing beyond the plugin zip |

From the #22 research, .NET 11.0.0, a WPF app with the Fluent theme, WebView2, UDP, `HttpListener` and DPAPI:

| Build | Size | The Driver also installs |
| --- | --- | --- |
| Self-contained single file | 146.4 MB, 67.9 MB compressed | Nothing |
| Framework-dependent single file | 1.1 MB | The .NET Desktop Runtime 11, a 62.3 MB installer |
| Avalonia trimmed | 40.0 MB, 21.9 MB compressed | Nothing, untested at run time |

The Rust `.exe` is one file that runs on a clean Windows 11 with nothing installed, about a tenth of the self-contained WPF file. The SmartScreen warning and code signing are the same for both and out of scope on the map. Rust's Windows targets need Windows 10 or later ([platform support](https://doc.rust-lang.org/nightly/rustc/platform-support.html)).

## The two ways to go, next to C#

| | C# on .NET for the app | Rust app, two codebases | Rust core, C# plugin shell |
| --- | --- | --- | --- |
| Core logic | One copy, shared with the plugin | Two copies, 4,620 lines of C# plus a Rust port, kept in step by hand | One copy, in Rust |
| Tests | One suite, 8,599 lines | The C# suite plus a Rust one | Rust tests, plus C# tests of the boundary |
| Plugin changes | #23's stand-down and shared settings only | The same | The plugin's Core calls become P/Invoke through JSON or structs |
| New failure mode in SimHub | None | None | A Rust crash ends SimHub, uncatchable |
| SimHub bitness | Irrelevant | Irrelevant | Decides the DLL target, unconfirmed |
| Window with the Windows 11 look | WPF Fluent, WinUI 3 (does not build on Linux) or Avalonia (#22) | Slint Fluent, or Reactor's real WinUI 3 in preview | The same as the Rust app |
| Window code shared with the plugin | WPF only (#22) | None | None |
| Builds on the Linux machine | WPF and Avalonia yes | Yes, measured | Yes, measured, both halves |
| App download | 146.4 MB self-contained, or 1.1 MB plus a 62.3 MB runtime | 10.4 MB, nothing to install | 10.4 MB, nothing to install |
| Languages in the repo | C# | C# and Rust | C# and Rust |

## Still unconfirmed

- SimHub's process bitness. Task Manager's Platform column on the gaming PC settles it.
- Whether any Rust probe runs. Nothing was started on Windows: not the Slint window and its look in light and dark, not the tray icon, not WebView2 as a child of a Slint window, not the cookie read, not DPAPI decrypting the plugin's stored token.
- How Reactor's WinUI 3 looks and behaves, and how large a self-contained Reactor build is.
- Whether csbindgen's or interoptopus's C# output compiles for `net48`.
- How SimHub behaves when a native DLL in a plugin aborts. By the Rust and CLR documentation above, the process ends.
- The Rust port's own size in lines and effort. Nothing of the Core was ported here.
