# The app is C# on .NET Framework 4.8 with WPF UI

Decided on 8 December 2026.

## Context

The app serves the tower without SimHub and has to share its logic with the SimHub plugin. SimHub loads the plugin into a 32-bit .NET Framework 4.8 process, so the plugin stays C# on that runtime whatever the app uses. The Driver wanted the app to look like a current Windows app, first asked for the latest .NET, and later asked whether it could be written in Rust. Every project has to keep building on the Linux development machine.

## Decision

The app is C# on .NET Framework 4.8 (`x64`), with WPF and the WPF UI library for the Windows 11 look and the tray icon. A new Host library on .NET Standard 2.0 holds the non-UI logic both hosts use, with no WebView2 or WPF dependency, so tests reference it directly and each host compiles its own thin WebView2 adapter against its own WebView2 version. Core and Web stay as they are. Each host has its own windows.

## Why

- Windows 10 (from 1903) and Windows 11 include .NET Framework 4.8, and Windows 11 22H2+ runs 4.8 binaries on its built-in 4.8.1 runtime. Modern .NET is not part of Windows. So the app installs nothing and is one exe of about 10 MB, 4 MB zipped. On .NET 11 the same app measured 146.4 MB self-contained, or needed a 62.3 MB runtime install.
- Targeting .NET Framework 4.8 instead of 4.8.1 keeps zero-install support on Windows 10 and Windows 11 21H2 at no cost, so a later public release needs no rework.
- The app and the plugin run the same code on the same runtime, so the existing Core, Web and their tests cover both hosts with no rewrite. Keeping Host on .NET Standard 2.0 without WebView2 avoids a strong-named WebView2 version conflict with SimHub 9.13.8 and lets Linux CI build the app without SimHub's DLLs.
- WPF UI gives the Windows 11 look on this runtime. A probe with its window, controls, tray icon and WebView2 builds on the Linux machine for .NET Framework 4.8.

## Considered options

- **A Rust core that the plugin loads, with a Rust app.** It works: a Rust library loaded inside SimHub on the gaming PC and ran a web server, its own threads and HTTPS there, and a Rust app measured 10.4 MB with nothing to install. It was turned down because it means rewriting 5,182 working lines and about 6,070 lines of tests before the app exists, and because a Rust panic that nothing catches closes SimHub with no message.
- **A Rust app next to the C# plugin.** The tower's logic would exist twice.
- **.NET 11 with WPF's own Fluent theme.** Turned down for the download size.
- **WinUI 3.** The closest to the Windows 11 look, but it does not build on the Linux machine.
- **Avalonia on .NET 11.** The window code would be written a second time in another dialect, and the download is 109.9 MB.

## Costs

- .NET Framework gets fixes and no new features. The Host library and the app are held to what it offers, as the plugin already is.
- The Windows 11 look depends on WPF UI, a third-party library. A minimal Windows probe runs on the gaming PC before building the app UI to check Mica, light/dark switching, the tray, WebView2 and notifications.
- The app's windows cannot be run on the Linux machine. Their look is checked on the gaming PC.

The measurements and follow-up review are in [What writing the app in Rust would cost](https://github.com/soend/wrc-rival-overlay/issues/31), [Load a Rust library inside SimHub on the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/35), [Which UI framework and .NET version give the app a current Windows look](https://github.com/soend/wrc-rival-overlay/issues/22), [Runtime, UI framework and how the app shares code with the plugin](https://github.com/soend/wrc-rival-overlay/issues/27) and [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42).
