# WRC rival tower

> [!WARNING]
> **Use it at your own risk.** This is an unofficial fan project. EA, Codemasters, the WRC and SimHub did not make it and do not endorse it.
>
> It reads RaceNet with your own EA sign-in, the same way the racenet.com site does. EA's terms don't cover tools like this, so any trouble with your EA account is yours to deal with. EA can also change RaceNet at any time, and the tower can stop working without warning.

A timing tower for streaming EA Sports WRC. While you drive a club rally stage, it shows how far ahead or behind you are against the drivers around you in the rally, split by split, using their finished times from RaceNet. In Time Trial it compares you with the best times on that stage, from your RaceNet friends or from every player.

The tower is a web page served on your own PC. Streamlabs Desktop or OBS shows it as a browser source, so it appears on your stream and never on your own screen.

![The rival tower over EA Sports WRC gameplay, after the third of four splits](docs/images/overlay-in-game.jpg)

The setup guides, every setting and the troubleshooting steps are in the [wiki](https://github.com/soend/wrc-rival-overlay/wiki).

## What it shows

Each rival's row has two gaps. Stage is your time minus theirs at the last split you crossed, and Rally is where that leaves you overall. Green means you are ahead and red means you are behind. The orange row is you, and the line at the bottom says whether you are gaining or losing places.

| After split 1 | At the finish | Between stages, if you turn it on |
| --- | --- | --- |
| ![Tower after the first split](docs/images/tower-split-1.png) | ![Tower at the finish of the stage](docs/images/tower-finished.png) | ![Rally standings between stages](docs/images/tower-standings.png) |

RaceNet only has a driver's splits once they finish a stage, so the tower compares you with people who drove it before you. It stays hidden in menus and outside club rallies and Time Trial.

[What the tower shows](https://github.com/soend/wrc-rival-overlay/wiki/What-the-tower-shows) explains the columns, how rivals are picked, Time Trial and the rally standings.

## Two ways to run it

Both put the same tower on your stream, and both come in the same release.

| | [SimHub plugin](https://github.com/soend/wrc-rival-overlay/wiki/SimHub-plugin) | [Standalone app](https://github.com/soend/wrc-rival-overlay/wiki/Standalone-app) |
| --- | --- | --- |
| Needs SimHub | Yes | No |
| Install | Copy eight files into the SimHub folder | One `WrcRivalOverlay.exe` |
| Game telemetry | Set up through SimHub | The app switches it on with one click |
| Wheel or keyboard button to hide the tower | Yes | No |

Choose the plugin if SimHub is already open when you race. Choose the app if you do not use SimHub. You can have both on one PC. They share settings and the RaceNet sign-in, and the app serves the tower whenever it is running.

## What you need

- Windows 10 or 11
- EA Sports WRC
- Streamlabs Desktop, OBS or anything else that has a browser source
- A RaceNet account, the same EA account you play on
- For the plugin, [SimHub](https://www.simhubdash.com/) 9.13 or later

## Get started

1. Open the [latest release](https://github.com/soend/wrc-rival-overlay/releases/latest) and download the zip for your choice from Assets. `WrcRivalOverlay-Plugin` is for SimHub and `WrcRivalOverlay-Standalone` is the app.
2. Follow the install guide for the [SimHub plugin](https://github.com/soend/wrc-rival-overlay/wiki/SimHub-plugin-Install) or the [standalone app](https://github.com/soend/wrc-rival-overlay/wiki/Standalone-app-Install). It covers signing in to RaceNet and switching on the game's telemetry.
3. [Add the tower to your stream](https://github.com/soend/wrc-rival-overlay/wiki/Add-the-tower-to-your-stream) in Streamlabs Desktop or OBS, and check it with the test tower.

## Settings and help

| | SimHub plugin | Standalone app |
| --- | --- | --- |
| Settings | [Settings](https://github.com/soend/wrc-rival-overlay/wiki/SimHub-plugin-Settings) | [Dashboard](https://github.com/soend/wrc-rival-overlay/wiki/Standalone-app-Dashboard), [Appearance](https://github.com/soend/wrc-rival-overlay/wiki/Standalone-app-Appearance), [More](https://github.com/soend/wrc-rival-overlay/wiki/Standalone-app-More) |
| Updating and removing | [Install](https://github.com/soend/wrc-rival-overlay/wiki/SimHub-plugin-Install#updating) | [Updating and removing](https://github.com/soend/wrc-rival-overlay/wiki/Standalone-app-Updating-and-removing) |
| When something is wrong | [Troubleshooting](https://github.com/soend/wrc-rival-overlay/wiki/SimHub-plugin-Troubleshooting) | [Troubleshooting](https://github.com/soend/wrc-rival-overlay/wiki/Standalone-app-Troubleshooting) |

If the guides don't solve it, report the problem on the [Issues page](https://github.com/soend/wrc-rival-overlay/issues).

## For developers

The rest of this page is for people who want to change the code. To use the tower, you only need the guides above.

### Building from source

The repo has six projects:

| Project | Target | What it is |
| --- | --- | --- |
| `WrcRivalOverlay.Core` | .NET Standard 2.0 | RaceNet client, stage identification, rival selection, gaps and the overlay page. No SimHub or Windows code. |
| `WrcRivalOverlay.Web` | .NET Standard 2.0 | The local web server that serves the page and pushes the tower state to it |
| `WrcRivalOverlay.Host` | .NET Standard 2.0 | The code the plugin and the app share, which needs neither SimHub nor WPF: running the tower, settings, RaceNet sign-in, the status line and the update check |
| `WrcRivalOverlay.Plugin` | .NET Framework 4.8 | The SimHub plugin, its settings screen and the sign-in window |
| `WrcRivalOverlay.App` | .NET Framework 4.8 | The standalone app, which serves the tower without SimHub |
| `WrcRivalOverlay.Replay` | .NET 10 | Development tool. Plays a saved SimHub recording and saved RaceNet responses through the core and serves the tower in a browser, without the game. The tests use it. |

`src/WrcRivalOverlay.Windows` is a folder of Windows-only source files with no project of its own. The plugin and the app each compile those files in.

The plugin compiles against six of SimHub's own DLLs, which this repo does not include. Copy them from your SimHub folder into `lib/simhub` first. `tools/install-from-source.ps1` below does that for you. [lib/simhub/README.md](lib/simhub/README.md) lists the files and the versions releases are built against. Build and test with the .NET 10 SDK:

```
dotnet build
dotnet test
```

The tests need none of SimHub's DLLs, so on a fresh clone without them you can run the test project on its own:

```
dotnet test tests/WrcRivalOverlay.Core.Tests
```

The plugin builds on Linux too, settings screen included. Its code that needs neither SimHub nor WPF lives in `src/WrcRivalOverlay.Host` and is tested on Linux. On a Windows PC with SimHub, `tools/install-from-source.ps1` pulls, builds and copies the plugin into SimHub in one go. It is for working on the plugin. To just use it, install a release as the wiki describes. The app has no such script.

```powershell
powershell -ExecutionPolicy Bypass -File tools\install-from-source.ps1
```

### Docs

- [docs/spec.md](docs/spec.md) is the build spec, and [docs/app-spec.md](docs/app-spec.md) is the spec for the standalone app.
- [GLOSSARY.md](GLOSSARY.md) defines the terms used in issues and code, such as rival, stage gap and overall gap.
- [docs/adr](docs/adr) records the architecture decisions.

### Making a release

Push a tag that starts with `v`, for example `git tag v0.1.0 && git push origin v0.1.0`. The [release workflow](.github/workflows/release.yml) builds the plugin and the app on Windows, the plugin against SimHub's own installer, and attaches a zip of each to a GitHub release for that tag. The tests run first, on Linux. The plugin's screen and the app's More tab show the commit they were built from.

## License

Licensed under the [MIT License](LICENSE). The overlay font is Titillium Web, under the [SIL Open Font License](src/WrcRivalOverlay.Core/Overlay/fonts/OFL.txt).
