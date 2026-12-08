# Which UI framework and .NET version give the app a current Windows look

Researched on 2026-12-08 for [ticket #22](https://github.com/soend/wrc-rival-overlay/issues/22). It compares WPF with its Fluent theme, WinUI 3 on the Windows App SDK, and Avalonia as the UI of the app, the standalone tray program that serves the tower without SimHub. It builds on section 4 of [the research of 2026-12-06](standalone-without-simhub.md) and does not repeat it. It states facts and trade-offs and picks no winner. The choice belongs to the ticket on the runtime, the UI framework and shared code.

How to read it. Every claim has its source next to it. "Measured here" means I ran it on the Linux development machine on the day above, in throwaway probe projects outside the repo. Every probe was built and published for `win-x64` and none was run, because there is no Windows machine here. So the sizes and build results are real and the look and the run-time behaviour are untested. MB means 1,000,000 bytes. The last section lists what stayed unconfirmed.

## Short answer

- .NET 11.0.0 came out on 2026-11-10 and is supported until 2028-11-14. .NET 10, the LTS release, ends on the same day. All three candidates were tried on .NET 11 here.
- WPF and Avalonia build and publish for Windows from this Linux machine. WinUI 3 does not. Its XAML compiler is a Windows program, and the build fails on both the .NET 10 and the .NET 11 SDK.
- Only WPF lets the app and the plugin share window code. A WPF library built for both `net48` and `net11.0-windows` compiles here. WinUI 3 and Avalonia each need the 1,172 lines of window code written again in their own XAML dialect.
- Only Avalonia has a tray icon of its own. WPF and WinUI 3 need a library or Windows Forms for it.
- All three show the RaceNet sign-in in WebView2 and can read its cookies.
- A self-contained single file measures 146.4 MB for WPF and 109.9 MB for Avalonia. Avalonia can be trimmed to 40.0 MB. WPF cannot be trimmed. WinUI 3 could not be measured.
- WinUI 3 is the framework Windows 11's own design system is written for. WPF's Fluent theme and Avalonia's Fluent theme are restyled copies of that look, and Microsoft still calls WPF's "in progress".

## What the app's UI needs

From the ticket and the map: a tray icon with a menu, one settings window with about six sections of ordinary controls, a WebView2 window for the RaceNet sign-in that watches navigation and reads a cookie, and a WebView2 preview window. The plugin's settings screen today is built from `TextBlock`, `TextBox` (7), `ComboBox` (7), `CheckBox` (6), `Slider` (3), `Expander` (2), `Hyperlink` (5), `Border` and buttons, plus 14 SimHub widgets (`src/WrcRivalOverlay.Plugin/SettingsControl.xaml`). Its three colour settings are text boxes that take a hex value.

## The .NET version

- .NET 11 is an STS release. It shipped on 2026-11-10, its latest patch is 11.0.0, and its support ends on 2028-11-14. .NET 10 is the LTS release, at patch 10.0.15, and its support also ends on 2028-11-14 ([.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core), and the same dates in the [release index](https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json)). This confirms the dates in the earlier research.
- STS releases now get two years. "STS releases get free support and patches for two years" (same policy page). So .NET 11 and .NET 10 are equal on support length, and .NET 12, the next LTS, is due in November 2027 by the yearly rhythm the policy describes.
- .NET 9 and .NET 8 both went out of support on 2026-11-10 (release index).
- The [.NET 11 supported OS list](https://github.com/dotnet/core/blob/main/release-notes/11.0/supported-os.md) names Windows 11 25H2 and 26H1, Windows 11 24H2 in its Enterprise and IoT editions, and for Windows 10 only the Enterprise and IoT LTSC editions. The file says "Last Updated: 2026/09/28; Support phase: Go Live", so it predates the release and may have moved. Consumer Windows 10 is out of Microsoft support, so .NET 11 on it is unsupported though it may run. This applies to all three candidates alike.
- Measured here: the .NET 11 SDK 11.0.100 installs on this machine into a scratch folder with Microsoft's `dotnet-install.sh`. The machine's own SDK is 10.0.203. The repo's release workflow pins `dotnet-version: 10.0.x` in both its Linux and its Windows job (`.github/workflows/release.yml`), so a move to .NET 11 changes that line too.

## WPF with the Fluent theme

### Look

- .NET 9 added the theme. "A new theme is included with WPF that delivers a fresh, modern Windows 11 aesthetic for WPF apps. It includes integrated light and dark modes, and a system accent color support" ([What's new in WPF for .NET 9](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net90)).
- It is switched on with one attribute. `ThemeMode="System"` on the `Application` follows the Windows light or dark setting, and `Light`, `Dark` and `None` are the other values (same page).
- Microsoft does not call it finished. The .NET 10 page says "Fluent UI style support is still in progress" and lists the controls that gained Fluent styles in that release, among them `TextBox`, `Label`, `Hyperlink`, `GroupBox` and `DatePicker` ([What's new in WPF for .NET 10](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net100)). The .NET 11 page lists one Fluent item, a fix for "Fluent window backdrop and background issues on Windows 10", and no new styles. That page still describes RC 1 and was last updated on 2026-09-18, so it may be behind the release ([What's new in WPF for .NET 11](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/whats-new/net110)).
- Setting the theme from code is still experimental. `Window.ThemeMode` carries `[Experimental("WPF0001")]` on the `release/11.0` branch and on `main` ([Window.cs](https://github.com/dotnet/wpf/blob/release/11.0/src/Microsoft.DotNet.Wpf/src/PresentationFramework/System/Windows/Window.cs), line 571). Setting it in XAML needs no suppression. Measured here: the probe sets `ThemeMode="System"` in `App.xaml` and builds without `NoWarn`.
- The WPF team's own guide warns that "Fluent theme is still in experimental mode and there can be some breaking changes" and that "there are still a lot of gaps that need to be filled" ([Using Fluent theme in WPF](https://github.com/dotnet/wpf/blob/main/Documentation/docs/using-fluent.md)). The guide was last changed on 2025-01-22 and speaks of .NET 9, so its warning may be out of date.
- A Fluent window gets the Mica backdrop by default. "when Fluent theme is enabled we set Mica ( DWMSBT_MAINWINDOW ) backdrop on the Window" (same guide). That backdrop type needs Windows 11 build 22621 ([DWM_SYSTEMBACKDROP_TYPE](https://learn.microsoft.com/en-us/windows/win32/api/dwmapi/ne-dwmapi-dwm_systembackdrop_type)).
- The theme restyles WPF's existing controls and adds none. The `release/11.0` branch has 51 style files, all for controls WPF already had ([Fluent styles folder](https://github.com/dotnet/wpf/tree/release/11.0/src/Microsoft.DotNet.Wpf/src/Themes/PresentationFramework.Fluent/Styles)). WPF has no number box, colour picker, toggle switch or info bar. Every control the plugin's settings screen uses today has a Fluent style in that folder.

### .NET version and support

WPF ships inside .NET, in the `Microsoft.WindowsDesktop.App` framework. So its newest version is .NET 11.0.0 and its support ends with .NET 11 on 2028-11-14. Measured here: a WPF project targeting `net11.0-windows` builds, and its runtime configuration names `Microsoft.WindowsDesktop.App` 11.0.0.

### Tray icon and WebView2

- WPF has no tray icon type, as the earlier research found. The three ways to get one, each measured here in the probe:
  - Windows Forms' `NotifyIcon`, switched on with `UseWindowsForms`. The single file grows from 146.4 MB to 180.3 MB. The plugin's `WindowsNotification.cs` already uses this type for its notification.
  - [H.NotifyIcon.Wpf](https://www.nuget.org/packages/H.NotifyIcon.Wpf) 2.4.1, MIT, published 2025-12-01, with builds for `net462` and `net10.0-windows`. Its repo was last pushed on 2026-12-07. The single file grows to 147.0 MB.
  - `WPF-UI.Tray`, part of the WPF UI library below.
- WebView2 comes from the [`Microsoft.Web.WebView2`](https://www.nuget.org/packages/Microsoft.Web.WebView2/) package, 1.0.4370.26 being the newest stable version. The plugin already uses its WPF control and its `CoreWebView2` cookie and navigation API. Measured here: the probe hosts the control, reads cookies through `CookieManager.GetCookiesAsync` and compiles for `net11.0-windows`.

### Building on Linux

Yes. Microsoft's SDK allows it with one property: "To build a project targeting Windows on this operating system, set the EnableWindowsTargeting property to true" ([NETSDK1100](https://learn.microsoft.com/en-us/dotnet/core/tools/sdk-errors/netsdk1100)). Measured here: the WPF probe builds and publishes for `win-x64` with the .NET 11 SDK, as the plugin does today on .NET Framework 4.8. Nothing WPF can be run on Linux, so the look can only be checked on Windows.

### What the Driver downloads and installs

Measured here on .NET 11.0.0. The probe is a WPF app with the Fluent theme, a `WebView2` control, a UDP socket, an `HttpListener` and a DPAPI call.

| Publish mode | Size |
| --- | --- |
| Self-contained, single file, native libraries embedded | 146.4 MB |
| The same with `EnableCompressionInSingleFile` | 67.9 MB |
| Self-contained, as a folder | 153.5 MB in 413 files |
| Framework-dependent single file | 1.1 MB in 2 files, plus the .NET Desktop Runtime |
| Self-contained single file with Windows Forms added | 180.3 MB, 78.7 MB compressed |

- With a self-contained build the Driver downloads one file and installs nothing. WebView2's runtime is already on Windows 11, as the earlier research covers.
- With a framework-dependent build the Driver also installs the .NET Desktop Runtime 11. Its x64 installer is 62.3 MB (`Content-Length` of [windowsdesktop-runtime-11.0.0-win-x64.exe](https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/11.0.0/windowsdesktop-runtime-11.0.0-win-x64.exe), listed in the [.NET 11 release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/11.0/releases.json)).
- Trimming is still off for WPF. Measured here: `PublishTrimmed=true` fails on the .NET 11 SDK with `NETSDK1168: WPF is not supported or recommended with trimming enabled`. Microsoft's page says "almost no WPF apps are runnable after trimming" ([known trimming incompatibilities](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/incompatibilities), dated 2023-11-08).
- The same probe on .NET 10 measures 141.0 MB and 65.3 MB compressed. The earlier research reported 131.8 MB and 61.8 MB for a similar probe. I did not find the cause of the 9 MB gap. The conclusion is the same either way.

### Windows versions

WPF runs wherever .NET 11 runs. The Fluent theme applies on Windows 10 as well, and the .NET 11 notes fix its backdrop there (page cited above). The Mica backdrop itself needs Windows 11 build 22621.

### Sharing code with the plugin

This is the one candidate where the windows themselves can be shared, because the plugin is WPF too.

- Measured here: a WPF library with `<TargetFrameworks>net48;net11.0-windows</TargetFrameworks>`, a XAML `UserControl` and a `WebView2` control builds for both targets on Linux with no warnings. So one project can hold the windows for both hosts. Linking the files into two projects, as the tests do with `Logic`, works as well.
- `SignInWindow.cs` (64 lines), `WebViewSignInBrowser.cs` (278), `TowerPreview.cs` (180), `WindowColors.cs` (22), `PluginIcon.cs` (26) and `DpapiProtector.cs` (18) use WPF, WebView2 and DPAPI and no SimHub type. They assume SimHub's main window and dispatcher in a few places, as the earlier research notes.
- `SettingsControl.xaml` (409 lines) cannot load in the app as it is. It uses 14 SimHub widgets: 6 `SHSection`, 7 `SHButtonPrimary` and `SHButtonSecondary`, and 1 `ControlsEditor`. Those types live in `SimHub.Plugins.dll`. Its code-behind (471 lines) follows the XAML.
- The Fluent theme does not exist on .NET Framework 4.8. `ThemeMode` arrived in .NET 9. Inside SimHub the plugin's screen takes SimHub's own theme. So shared XAML shows a different look in each host, and any hard-coded colour in it has to suit both.
- `WindowsNotification.cs` (91 lines) uses Windows Forms' `NotifyIcon`. On .NET that costs the 33.9 MB measured above, unless the app raises the notification another way.
- The plugin compiles against SimHub's copies of WebView2, version 1.0.3595.46. The app would take the NuGet package. Both are the same API.

### The WPF UI library, a variant

[WPF UI](https://github.com/lepoco/wpfui) is a third-party MIT library that sits on WPF. It is not a Microsoft product. Its README says its design was "inspired by projects made by Microsoft for Windows 11".

- It adds the controls WPF lacks. Its source has `NumberBox`, `ColorPicker`, `ToggleSwitch`, `InfoBar`, `NavigationView`, `TitleBar` and `FluentWindow` with a Mica backdrop ([controls folder](https://github.com/lepoco/wpfui/tree/main/src/Wpf.Ui/Controls)).
- It has a tray icon in the `WPF-UI.Tray` package. The README shows "Custom Tray icon and menu in pure WPF".
- Version 4.3.0 was published on 2026-05-04 with builds for .NET Framework 4.6.2, 4.7.2 and 4.8.1 and for `net8.0-windows`, `net9.0-windows` and `net10.0-windows` ([NuGet](https://www.nuget.org/packages/WPF-UI/4.3.0)). It has no `net11.0-windows` build, and a .NET 11 app uses the .NET 10 one. The repo was last pushed on 2026-11-17.
- Measured here: a probe with `FluentWindow`, `NumberBox`, `ToggleSwitch`, `InfoBar`, the tray `NotifyIcon` and WebView2 builds on Linux for `net11.0-windows`. The single file is 153.0 MB.
- The cost is a dependency on one maintainer's project for the app's whole look, and its own control types in the XAML, which the plugin would not share.

## WinUI 3 on the Windows App SDK

### Look

- WinUI 3 is Microsoft's own framework for this design. It is "the recommended native UI framework for building new Windows desktop applications", built for apps "using the same design language and system features as built-in Windows experiences" ([WinUI 3](https://learn.microsoft.com/en-us/windows/apps/winui/winui3/)).
- Light and dark need no work. "By default, your Windows app's theme is the user's theme preference from Windows Settings" ([Color in Windows](https://learn.microsoft.com/en-us/windows/apps/design/style/color)).
- It has the controls the other two lack or imitate: [`NumberBox`](https://learn.microsoft.com/en-us/windows/apps/design/controls/number-box), [`ColorPicker`](https://learn.microsoft.com/en-us/windows/apps/design/controls/color-picker), `ToggleSwitch`, `InfoBar` and `NavigationView`.
- Mica is a built-in backdrop. It falls back to a solid colour when "the Windows version is below 22000", which means on Windows 10 ([Mica](https://learn.microsoft.com/en-us/windows/apps/design/style/mica)).

### .NET version and support

- The newest stable Windows App SDK is 2.7.0, released on 2026-11-17 ([release channels](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/release-channels), page dated 2026-12-01).
- Its servicing window is shorter than .NET's. The same page lists the 2.0 line as "Current" with "End of servicing" on 2027-04-29, and says stable major releases come "no more than every six months". The release notes add that "the next side-by-side release of Windows App SDK will be version 3.0.0" ([2.x release notes](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/release-notes/windows-app-sdk-2-0?pivots=stable)). An app on WinUI 3 follows that rhythm to stay in support.
- On .NET, the setup page says "Use .NET SDK 10 or later" ([Start building Windows apps](https://learn.microsoft.com/en-us/windows/apps/get-started/start-here), dated 2026-11-13). I found no sentence in the 2.x release notes that names .NET 11. Measured here: a WinUI 3 project targeting `net11.0-windows10.0.19041.0` restores its packages with the .NET 11 SDK. Whether it compiles and runs on .NET 11 could not be tested, because WinUI 3 does not build here. See "Building on Linux" below.

### Tray icon and WebView2

- WinUI 3 has no tray icon. The request for one, [microsoft-ui-xaml#2020](https://github.com/microsoft/microsoft-ui-xaml/issues/2020), has been open since 2020-02-24, and [WindowsAppSDK#713](https://github.com/microsoft/WindowsAppSDK/issues/713) since 2021-04-08. Both were still open on 2026-12-08. The 2.x release notes do not mention a tray icon.
- The usual answers are a P/Invoke to `Shell_NotifyIcon` or [H.NotifyIcon.WinUI](https://www.nuget.org/packages/H.NotifyIcon.WinUI) 2.4.1, MIT. That package declares Windows App SDK 1.6 as its dependency. Whether it works with 2.7 is unconfirmed.
- WebView2 is a built-in control, `Microsoft.UI.Xaml.Controls.WebView2`. Its API reference lists `EnsureCoreWebView2Async(CoreWebView2Environment)`, `NavigationStarting`, `NavigationCompleted` and the `CoreWebView2` object, the same family the plugin drives today ([WebView2 class](https://learn.microsoft.com/en-us/windows/windows-app-sdk/api/winrt/microsoft.ui.xaml.controls.webview2)). In WinUI those types are a WinRT projection, so some names and signatures differ from the .NET ones the plugin calls. The exact differences are unconfirmed, because the probe never compiled.

### Building on Linux

No. Measured here with Windows App SDK 2.7.0, on both the .NET 10 SDK (10.0.203) and the .NET 11 SDK (11.0.100):

- The default build runs `XamlCompiler.exe`, a .NET Framework program, and stops with `Exec format error` and "XamlCompiler output file ... was not created".
- With `UseXamlCompilerExecutable=false` the in-process compiler fails with `MSB4061: The "Microsoft.UI.Xaml.Markup.Compiler.Tasks.CompileXaml" task could not be instantiated`.

Microsoft's setup page offers two tool paths, the `winapp` CLI installed through WinGet and Visual Studio 2026. Both are Windows tools (page cited above). The repo's release workflow already has a `windows-latest` job, so a WinUI 3 app could be built in CI. It could not be built or checked on the development machine.

### What the Driver downloads and installs

Microsoft describes three ways to ship a WinUI 3 app. None could be measured here.

- The first is self-contained and unpackaged. `WindowsAppSDKSelfContained` copies the Windows App SDK next to the exe, and "you can xcopy-deploy the resulting files" ([self-contained deployment](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/self-contained-deploy/deploy-self-contained-apps)). A single file is possible since 1.5, but "dependencies are extracted to a temp directory at first launch", and Microsoft's own list of alternatives says "WPF and WinForms apps support PublishSingleFile with a broader set of configurations" ([unpackaged WinUI apps](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/unpackage-winui-app)). The two pages disagree in one place. The self-contained page says `dotnet publish` "cannot produce a single-file EXE for WinUI 3 apps". The unpackaged page, which it links to, gives the properties that produce one.
- The second is framework-dependent and unpackaged. The Driver installs the Windows App Runtime and a .NET runtime as well. The Windows App Runtime 2.7.0 x64 installer is 125.5 MB (`Content-Length` of the x64 installer linked from [Downloads for the Windows App SDK](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/downloads)). The base .NET Runtime 11.0.0 x64 installer is 32.9 MB (release metadata cited above). I did not confirm from a build that the base runtime is enough for WinUI 3.
- The third is packaged as MSIX. "Windows requires MSIX packages to be signed with a valid code signing certificate", and the certificate has to be trusted on the device ([MSIX signing overview](https://learn.microsoft.com/en-us/windows/msix/package/signing-package-overview)). The map puts code signing out of scope.

On size, two facts stand in for a measurement. The x64 run-time files inside the 2.7.0 NuGet packages add up to 75.9 MB for the full SDK, of which the WinUI part is 35.0 MB (measured here, by adding up the `runtimes-framework/win-x64` folders). The .NET runtime comes on top. And unlike WPF, WinUI 3 apps can be trimmed. Microsoft has supported that since 1.2. Its notes for that release say "With a basic Hello World app, we have seen a ~80% disk footprint improvement" and "With WinUI gallery, we have seen a ~45% disk footprint improvement" ([1.2 release notes](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/release-notes/windows-app-sdk-1-2)). Those figures are from 2022 and may have moved.

### Windows versions

"Windows App SDK APIs run on Windows 11 and earlier versions starting from Windows 10, version 1809" ([Windows App SDK overview](https://learn.microsoft.com/en-us/windows/apps/windows-app-sdk/)). Support is narrower. It "is supported by Microsoft only on the Windows releases still in support" (release channels page).

### Sharing code with the plugin

- No window code can be shared. WinUI 3 XAML uses the `Microsoft.UI.Xaml` types and its own compiler, and WinUI 3 does not run on .NET Framework. The plugin has to stay WPF on `net48`, because SimHub loads it.
- The 1,172 lines of `SettingsControl.xaml`, its code-behind, `SignInWindow.cs`, `TowerPreview.cs`, `WindowColors.cs` and `PluginIcon.cs` are written again for the app and then exist twice.
- `WebViewSignInBrowser.cs` (278 lines) is ported, not rewritten. Its deciding logic already lives in `Logic` behind `ISignInBrowser` and `ISignInPage`. What changes is the WPF dispatcher, the hidden host window, and the WinRT form of the `CoreWebView2` calls.
- `WindowsNotification.cs` has a native replacement. App notifications "can be used with self-contained deployment, subject to the API's requirements" (self-contained deployment page).

## Avalonia

### Look

- Avalonia draws its own controls. It does not use Windows' controls. The published probe carries `libSkiaSharp.dll` and `libHarfBuzzSharp.dll`, the libraries it draws with (measured here).
- Its theme is a copy of the Fluent look. The docs call it "a modern theme inspired by Microsoft's Fluent Design System" ([Themes](https://docs.avaloniaui.net/docs/styling/themes)). They do not claim it matches current Windows 11 apps, and I found no owner statement on which generation of Fluent it follows.
- Light and dark are built in and follow Windows by default. "By default, Avalonia inherits the theme variant set by the system-wide user preference" ([Theme variants](https://docs.avaloniaui.net/docs/styling/theme-variants)).
- Mica is one attribute, `TransparencyLevelHint="Mica"`, on Windows 11. "If Mica is unavailable (for example, on Windows 10), the window falls back" ([Windows platform guide](https://docs.avaloniaui.net/docs/platform-specific-guides/windows)).
- It has the controls WPF lacks. Measured here: `ToggleSwitch`, `NumericUpDown` and `ColorPicker` compile in the probe. `ColorPicker` is in the separate `Avalonia.Controls.ColorPicker` package.
- [FluentAvalonia](https://github.com/amwx/FluentAvalonia) is a third-party MIT add-on, a "WinUI-inspired toolkit for Avalonia apps". Version 3.1.0 of 2026-08-22 needs Avalonia 12.1.0 ([NuGet](https://www.nuget.org/packages/FluentAvaloniaUI/3.1.0)). Its README still names 2.3.0 as current, and its one maintainer writes of "my limited time".

### .NET version and support

- The newest Avalonia is 12.2.1, published on 2026-12-01. Avalonia 12.0.0 came out on 2026-04-07 ([NuGet](https://www.nuget.org/packages/Avalonia/12.2.1)). It is MIT licensed.
- "Avalonia version 12 dropped support for .NET Framework and .NET Standard. Only .NET 8 and later are supported. The recommended target is .NET 10" ([Avalonia 12 breaking changes](https://docs.avaloniaui.net/docs/avalonia12-breaking-changes)). The packages ship builds for `net8.0` and `net10.0`.
- I found no owner statement that names .NET 11. Measured here: the probe targets `net11.0`, uses the `net10.0` builds of the packages, and compiles and publishes without warnings.
- Avalonia's docs have no page that says how long version 12 is supported. That is unconfirmed.

### Tray icon and WebView2

- The tray icon is built in. "The TrayIcon control lets your Avalonia application display an icon and a native menu in the system tray", with full support on Windows. "On Windows, right-clicking shows the menu and left-clicking fires the Command" ([TrayIcon](https://docs.avaloniaui.net/controls/navigation/trayicon)). Measured here: a `TrayIcon` with a three-item `NativeMenu` compiles in the probe.
- The documented `TrayIcon` properties are `Icon`, `ToolTipText`, `IsVisible`, `Command`, `CommandParameter` and `Menu`. There is no balloon or notification among them, so the sign-in notification the plugin raises today needs another route.
- WebView2 comes through Avalonia's own control. [`Avalonia.Controls.WebView`](https://www.nuget.org/packages/Avalonia.Controls.WebView) 12.1.2 is MIT, published on 2026-11-12, and its repo is public. On Windows it "uses Microsoft Edge WebView2" ([Embedding web content](https://docs.avaloniaui.net/docs/app-development/embedding-web-content)).
- That control covers what the sign-in needs. `NativeWebView` has `NavigationStarted` and `NavigationCompleted` events, `TryGetCookieManager()` with `GetCookiesAsync()`, and `TryGetPlatformHandle()`, which hands out the raw `ICoreWebView2` pointer ([NativeWebView](https://docs.avaloniaui.net/controls/web/nativewebview)). The profile folder is set through `UserDataFolder` in the `EnvironmentRequested` event ([WebView environment](https://docs.avaloniaui.net/controls/web/webview-environment)). Measured here: the probe uses all four and compiles.
- Its cookie call returns every cookie as `System.Net.Cookie`, with no address filter. The plugin asks WebView2 for the cookies of one address.
- The plugin also runs a WebView2 that is never shown, for silent renewal and for clearing the profile. Measured here: Microsoft's own `Microsoft.Web.WebView2` package compiles inside the Avalonia probe, with `CoreWebView2Environment.CreateAsync` and `CreateCoreWebView2ControllerAsync` on a window handle. It gives one warning, `MSB3277`, about the WPF assembly the package also carries. So the hidden browser can keep Microsoft's API.

### Building on Linux

Yes, and with no Windows targeting switch, since Avalonia is cross-platform. Measured here: the probe builds and publishes for `win-x64` on the .NET 11 SDK. Avalonia also runs on Linux, and its first support tier includes Ubuntu 25.x ([supported platforms](https://docs.avaloniaui.net/docs/supported-platforms)). The development machine runs Ubuntu 26.04, which that page does not list yet. So the settings window could probably be looked at on the development machine, with Linux fonts and without Mica. I did not try that here. Native AOT is the exception. Measured here: `PublishAot` fails with "Cross-OS native compilation is not supported", as Microsoft documents ([cross-compilation](https://learn.microsoft.com/en-us/dotnet/core/deploying/native-aot/cross-compile)).

### What the Driver downloads and installs

Measured here on .NET 11.0.0 with Avalonia 12.2.1. The probe has the Fluent theme, a tray icon, the controls named above, a `NativeWebView`, a UDP socket, an `HttpListener` and a DPAPI call.

| Publish mode | Size |
| --- | --- |
| Self-contained, single file, native libraries embedded | 109.9 MB |
| The same with `EnableCompressionInSingleFile` | 52.1 MB |
| Self-contained single file, trimmed | 40.0 MB |
| Trimmed and compressed | 21.9 MB |
| Framework-dependent single file | 30.6 MB in 4 files, plus the .NET Runtime |

- With a self-contained build the Driver downloads one file and installs nothing.
- The framework-dependent build needs only the base .NET Runtime, not the Desktop Runtime. Its x64 installer is 32.9 MB (release metadata cited above).
- The trimmed sizes are the smallest the app could be, and nothing yet shows that a trimmed app runs. The trimmed publish printed no trim warnings for the probe, but the probe does not contain the repo's code. The repo reads JSON with Newtonsoft.Json, which Microsoft lists among the "reflection-based serializers" that trimming breaks (known trimming incompatibilities page). A trimmed app has to be run on Windows before its size counts.

### Windows versions

Avalonia 12 ranks Windows 11 24H2 as tier 1, "tested against every release". Windows 11 22H2 and Windows 10 22H2 are tier 2, "best effort". Earlier builds are tier 3, where "Issues will be closed and PRs will not be reviewed" (supported platforms page).

### Sharing code with the plugin

- No window code can be shared. Avalonia XAML is its own dialect with its own namespace and file type, and Avalonia 12 does not run on .NET Framework (breaking changes page). SimHub also asks the plugin for a WPF control.
- The same 1,172 lines of window code are written again and then exist twice. The dialect is close to WPF, and Avalonia keeps a [WPF migration guide](https://docs.avaloniaui.net/docs/migration/wpf/). `StackPanel`, `DockPanel`, `TextBlock`, `CheckBox`, `ComboBox`, `Slider` and `Expander` exist under the same names (the probe compiles with them).
- `WebViewSignInBrowser.cs` is ported onto `NativeWebView` for the visible window, or keeps Microsoft's API for the hidden one, as measured above.
- `DpapiProtector.cs` works unchanged. Measured here: `ProtectedData` compiles in the Avalonia probe from the `System.Security.Cryptography.ProtectedData` package.

## Candidates not compared

- .NET MAUI draws its Windows apps with WinUI 3 ([supported platforms](https://learn.microsoft.com/en-us/dotnet/maui/supported-platforms)). It inherits WinUI 3's build and deployment facts and adds a cross-platform layer the app has no use for.
- Windows Forms gained full dark mode in .NET 10 ([What's new in Windows Forms for .NET 10](https://learn.microsoft.com/en-us/dotnet/desktop/winforms/whats-new/net100)), but the page announces no Fluent styling, and none of the plugin's XAML carries over.
- Uno Platform offers WinUI's API drawn with Skia, and its docs say the `net10.0-desktop` target runs on Windows through a Win32 shell ([Uno requirements](https://platform.uno/docs/articles/getting-started/requirements.html)). It was not probed here. It joins a third-party renderer to WinUI's XAML dialect, so it shares no code with the plugin either.

## What is shared whichever framework is chosen

| Code | Lines | WPF | WinUI 3 | Avalonia |
| --- | --- | --- | --- | --- |
| `WrcRivalOverlay.Core` and `WrcRivalOverlay.Web`, netstandard2.0 | | shared | shared | shared |
| `Plugin/Logic`, no UI | 2,497 | shared | shared | shared |
| `DpapiProtector.cs` | 18 | shared | shared | shared |
| `SettingsControl.xaml` and code-behind | 880 | shared once the 14 SimHub widgets are dealt with | rewritten | rewritten |
| `SignInWindow.cs`, `TowerPreview.cs`, `WindowColors.cs`, `PluginIcon.cs` | 292 | shared | rewritten | rewritten |
| `WebViewSignInBrowser.cs` | 278 | shared | ported | ported |
| `WindowsNotification.cs` | 91 | shared, with Windows Forms | replaced by app notifications | replaced, route open |
| `RivalTowerPlugin.cs`, SimHub only | 122 | not used by the app | not used by the app | not used by the app |

The `Logic` files already compile for `net10.0` in the tests project, and the earlier research found that only `TelemetryReader.cs` and `UpdateRate.cs` among them are shaped around SimHub.

## Comparison

| | WPF with the Fluent theme | WinUI 3 on the Windows App SDK | Avalonia |
| --- | --- | --- | --- |
| Look next to Windows 11 apps | A restyle of WPF's controls. Microsoft calls it "still in progress". | The framework the design is written for | A theme "inspired by" Fluent, drawn by Avalonia itself |
| Light and dark | `ThemeMode="System"` | Follows Windows by default | Follows Windows by default |
| Mica backdrop | Default with the theme, Windows 11 build 22621 | Built in, Windows 11 | One attribute, Windows 11 |
| Number box, colour picker, toggle switch | None. The WPF UI library adds them. | Built in | Built in |
| Newest version | Ships in .NET 11.0.0 | 2.7.0 of 2026-11-17 | 12.2.1 of 2026-12-01 |
| Newest .NET | .NET 11, measured | ".NET SDK 10 or later". .NET 11 unconfirmed. | ".NET 8 and later", .NET 10 recommended. Builds on .NET 11, measured. |
| Support ends | 2028-11-14 with .NET 11 | 2.x serviced to 2027-04-29, then 3.0 | Not stated by Avalonia |
| Tray icon | None. Windows Forms, H.NotifyIcon or WPF UI. | None. P/Invoke or H.NotifyIcon. | Built in |
| WebView2 with cookies and navigation | Yes, as the plugin does today | Yes, built-in control | Yes, `NativeWebView`, or Microsoft's package directly |
| Builds on Linux | Yes, measured | No, measured | Yes, measured |
| Runs on Linux for a visual check | No | No | Yes per its docs, not tried |
| Self-contained single file | 146.4 MB, 67.9 MB compressed | Not measured | 109.9 MB, 52.1 MB compressed |
| Trimmed | Not possible | Supported, not measured | 40.0 MB, 21.9 MB compressed, untested at run time |
| Framework-dependent | 1.1 MB plus a 62.3 MB runtime install | Plus a 125.5 MB and a 32.9 MB install | 30.6 MB plus a 32.9 MB runtime install |
| Windows versions | Where .NET 11 runs | Windows 10 1809 and later | Tier 1 on Windows 11 24H2, tier 2 on Windows 10 22H2 |
| Window code shared with the plugin | Yes, one library for `net48` and `net11.0-windows`, measured | None | None |
| Who owns it | Microsoft | Microsoft | AvaloniaUI, MIT |

## Unconfirmed items

- How any of the three looks on Windows 11, in light and in dark. No probe was run. Screenshots of the three probes on the gaming PC would settle it.
- How close WPF's Fluent theme is to a WinUI 3 app in practice, and which gaps the WPF team's 2025 guide warned of are still open in .NET 11.
- Whether WinUI 3 on Windows App SDK 2.7 compiles and runs on .NET 11. Microsoft's pages say ".NET SDK 10 or later" and do not name .NET 11.
- The size of a self-contained WinUI 3 app, trimmed and untrimmed. It needs a Windows build.
- The differences between the WinRT `CoreWebView2` API that WinUI 3 exposes and the .NET one the plugin calls.
- Whether H.NotifyIcon.WinUI 2.4.1, which declares Windows App SDK 1.6, works with 2.7.
- Which generation of Fluent Avalonia's built-in theme follows, and how long Avalonia 12 is supported.
- Whether Avalonia's `NativeWebView` behaves like the plugin's WebView2 window with EA's sign-in page: a separate profile folder, the refresh cookie, and pages that open new windows. It compiles. It was not run.
- Whether a trimmed Avalonia build of the real app works, given Newtonsoft.Json.
- Whether the WinUI 3 single file, which unpacks to a temp folder at first launch, starts slower or trips antivirus on the gaming PC.
- The current state of the .NET 11 supported OS list, last updated before the release.
- The cause of the 9 MB gap between this research's .NET 10 WPF size and the earlier research's.
- How the app raises the sign-in notification under Avalonia, which has no balloon on its tray icon.
