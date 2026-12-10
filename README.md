# WRC rival tower

> [!WARNING]
> **Use it at your own risk.** This is an unofficial fan project. EA, Codemasters, the WRC and SimHub did not make it and do not endorse it.
>
> The plugin reads RaceNet with your own EA sign-in, the same way the racenet.com site does. EA's terms don't cover tools like this, so any trouble with your EA account is yours to deal with. EA can also change RaceNet at any time, and the plugin can stop working without warning.

A timing tower for streaming EA Sports WRC. While you drive a club rally stage, it shows how far ahead or behind you are against the drivers around you in the rally, split by split, using their finished times from RaceNet. In Time Trial it compares you with the best times on that stage, from your RaceNet friends or from every player.

It is a SimHub plugin. The plugin serves the tower as a web page, and Streamlabs Desktop or OBS shows it as a browser source. Nothing appears on your own screen.

![The rival tower over EA Sports WRC gameplay, after the third of four splits](docs/images/overlay-in-game.jpg)

## What it shows

Each rival's row has two gaps. The Stage column is your time minus theirs at the last split you crossed, so a minus gap means you are ahead on this stage. Gaps where you are ahead show in green, and gaps where you are behind show in red. A dash means the tower has no stage gap for that rival yet. That happens before the first split, and when RaceNet's splits for that rival can't be used. The Rally column is your overall gap going into the stage plus that stage gap, so it shows where you would stand overall if the stage ended now. The orange row is you, with your stage time. The line at the bottom says whether you are gaining or losing places.

The rows are in rally order, so anyone above you is ahead of you overall. To see who is quickest on the stage you are driving instead, set Tower order to Stage time. The rows then sort by the Stage column, each driver keeps their own rally place, and the bottom line still counts rally places. A small orange arrow over the Stage or Rally column shows which one the rows follow.

In Time Trial the tower has one gap column, Gap, and the bottom line shows the place your run is on pace for among your friends or all players.

| After split 1 | At the finish | Between stages, [optional](#rally-standings) |
| --- | --- | --- |
| ![Tower after the first split](docs/images/tower-split-1.png) | ![Tower at the finish of the stage](docs/images/tower-finished.png) | ![Rally standings between stages](docs/images/tower-standings.png) |

Rivals are the drivers nearest you in the overall standings who have already driven the stage. On a rally's first stage they are the fastest drivers so far. In Time Trial they are the drivers nearest your own best time on that route, car class and surface, among your friends or among all players. Against all players, RaceNet only gives the 20 drivers around your best time. If a run is faster or slower than all 20 of them, the tower can't work out the exact place and shows it as, for example, "P8 or better".

The tower stays hidden in menus, shakedowns, other game modes, and after a retirement. With [Rally standings](#rally-standings) on, the rally standings show at those times instead, once the plugin knows your rally. RaceNet only has a driver's splits once they finish a stage, so the tower can only compare you against people who drove it before you.

## Requirements

- Windows 10 or 11
- [SimHub](https://www.simhubdash.com/) 9.13 or later
- EA Sports WRC, with its telemetry switched on in SimHub. See [Set up EA Sports WRC in SimHub](#set-up-ea-sports-wrc-in-simhub).
- Streamlabs Desktop, OBS or anything else that has a browser source
- A RaceNet account, the same EA account you play on
- Microsoft's WebView2, which the sign-in window needs. Windows 11 has it already. On Windows 10, install it from [Microsoft](https://go.microsoft.com/fwlink/p/?LinkId=2124703).

## Install on Windows

Setup has four parts, in this order: install the plugin with steps 1 to 4 below, then [sign in to RaceNet](#sign-in-to-racenet), [set up EA Sports WRC in SimHub](#set-up-ea-sports-wrc-in-simhub), and [add the tower to your stream](#add-it-to-your-stream).

You need SimHub installed and run at least once before you start.

### 1. Download the plugin

1. Open the [Releases page](https://github.com/soend/wrc-rival-overlay/releases/latest). It opens on the newest version.
2. Scroll down to Assets at the bottom of the release.
3. Click `WrcRivalOverlay-Plugin-v<version>.zip`, for example `WrcRivalOverlay-Plugin-v0.1.0.zip`. Ignore the two "Source code" links. They hold the code, not the plugin.

The zip lands in your Downloads folder.

### 2. Find your SimHub folder

It is the folder that holds `SimHubWPF.exe`. On most PCs that is:

```
C:\Program Files (x86)\SimHub
```

If it is not there, right-click the SimHub shortcut on your desktop or Start menu, choose Open file location, and use the folder that opens. If that opens a folder of shortcuts, right-click the SimHub shortcut there and choose Open file location again.

### 3. Copy the files into SimHub

1. Close SimHub completely. It keeps running as an icon next to the clock, so close it there too.
2. Open the zip: double-click it, or right-click and choose Extract All.
3. Select all eight files in it:

   ```
   WrcRivalOverlay.Core.dll
   WrcRivalOverlay.Core.pdb
   WrcRivalOverlay.Host.dll
   WrcRivalOverlay.Host.pdb
   WrcRivalOverlay.Plugin.dll
   WrcRivalOverlay.Plugin.pdb
   WrcRivalOverlay.Web.dll
   WrcRivalOverlay.Web.pdb
   ```

4. Copy them straight into the SimHub folder from step 2, next to `SimHubWPF.exe`. Not into a subfolder such as `Plugins`.
5. If Windows asks for administrator permission, press Continue.

### 4. Turn it on in SimHub

1. Start SimHub.
2. It asks whether to enable the new plugin "WRC rival tower". Press Yes. If it does not ask, open Settings, then Plugins, find "WRC rival tower" in the list and tick it.
3. "WRC rival tower" now appears in SimHub's left menu. Click it to open the plugin's screen, which has all its settings.

   <img src="docs/images/setup/simhub-menu.png" alt="WRC rival tower in SimHub's left menu" width="212">

## Sign in to RaceNet

1. On the plugin's screen, under RaceNet, press Sign in to RaceNet.

   <img src="docs/images/setup/plugin-racenet.png" alt="The RaceNet section of the plugin's screen, with the Sign in to RaceNet button" width="600">

2. Sign in with your EA account in the window that opens. Your password stays in that window. The plugin never sees it.
3. The window closes by itself. The screen then shows "Signed in as" and your account name in a green box, with a Sign out button in place of Sign in to RaceNet.

The plugin keeps the RaceNet token on your PC and renews it while SimHub runs. If SimHub stays closed for more than a day, the token runs out. The next time SimHub starts, the plugin tries to sign in again by itself. If that fails too, Windows shows a notification and the screen reads "Sign in again". The tower on stream never shows anything about the sign-in.

Sign out deletes the RaceNet token and the saved sign-in from your PC.

## Set up EA Sports WRC in SimHub

The plugin learns where you are on a stage from the game's telemetry, which reaches it through SimHub. EA Sports WRC sends no telemetry until it is told to, so SimHub has to switch it on once. Without this step the tower never appears during a stage.

1. Start EA Sports WRC once and quit it, so the game creates its settings folder.
2. On SimHub's Home screen, check that EA WRC is the active game. If it isn't, press Change active game and pick it. Then press Game config.

   <img src="docs/images/setup/simhub-game-config-button.png" alt="EA WRC as the active game on SimHub's Home screen, with the Game config. button" width="450">

3. On the Telemetry tab, Automatic Game configuration should read "Game is properly configured". If it shows a problem instead, use the fix it offers there. Leave the UDP port as it is.

   <img src="docs/images/setup/simhub-game-config.png" alt="SimHub's game configuration for EA WRC, reading Game is properly configured" width="480">

4. If the game was running, restart it.

To check it works, start driving. On SimHub's Home screen, the line under the Game config button reads "Waiting for data" until the game sends its telemetry. If it still says that while you drive, go through the steps above again.

<img src="docs/images/setup/simhub-waiting-for-data.png" alt="Waiting for data under Game config. on SimHub's Home screen" width="450">

If you use other telemetry apps, such as a motion rig or a wheel tool, they may have changed the game's telemetry settings. Run SimHub's fix again after setting them up.

## Add it to your stream

The plugin's screen is "WRC rival tower" in SimHub's left menu. At the top of that screen, under Status, is the browser source address, `http://127.0.0.1:8889/` by default, with a Copy button next to it.

<img src="docs/images/setup/plugin-status.png" alt="The top of the plugin's screen, with the status line and the browser source address" width="600">

The screenshots below are from Streamlabs Desktop. OBS has the same steps, but some buttons have slightly different names. In OBS, choose Browser from the + menu.

1. Press + next to Sources.

   <img src="docs/images/setup/streamlabs-sources-add.png" alt="The + button next to Sources in Streamlabs" width="340">

2. Choose Browser Source under Capture Sources and press Add Source. Give it a name, such as "rival tower", and confirm.

   <img src="docs/images/setup/streamlabs-add-browser-source.png" alt="Browser Source under Capture Sources in Streamlabs' Add Source window" width="450">

3. Press Copy next to the address on the plugin's screen, then paste it into the URL field. Set Width to `1920` and Height to `1080`, then press Close, or OK in OBS.

   <img src="docs/images/setup/streamlabs-browser-source-settings.png" alt="The browser source settings with the URL, width and height filled in" width="300">

4. The source should cover the whole scene. If your scene is not 1920 by 1080, the source will not line up with it. In a bigger scene it fills only part of it, like the top-left quarter here:

   <img src="docs/images/setup/streamlabs-source-too-small.png" alt="A 1920 by 1080 browser source filling only the top-left quarter of a bigger scene" width="480">

   To fix that, right-click the rival tower source in the Sources list and choose Transform, then Fit to Screen.

   <img src="docs/images/setup/streamlabs-fit-to-screen.png" alt="The rival tower source right-clicked in the Sources list, with Transform and Fit to Screen" width="662">

5. In the Sources list, drag the source above your game capture.

The page is transparent apart from the tower, and the tower only shows during a stage, so right after adding the source you will see nothing. That is normal. Use the test tower below to check that the source works.

### Check it with the test tower

1. Keep OBS or Streamlabs open on the scene with the browser source.
2. On the plugin's screen in SimHub, tick Show test tower at the bottom of the Tower section.

   <img src="docs/images/setup/plugin-tower.png" alt="The Tower section of the plugin's screen, with Show test tower at the bottom" width="400">

3. Within a few seconds the tower appears in the OBS or Streamlabs preview and plays a made-up stage, split by split. The status line on the plugin's screen reads "Showing the test tower."

   <img src="docs/images/setup/streamlabs-test-tower.png" alt="The test tower in the top right of the Streamlabs preview" width="560">

4. Move and size the tower with Corner, Distance from edges, px and Size under Appearance. Leave the browser source itself covering the whole scene, so those settings line up with the screen.

   <img src="docs/images/setup/plugin-appearance.png" alt="The Appearance section of the plugin's screen" width="400">

   To try out a look, press Preview under Appearance. It opens a window with the test tower at half size, which picks up your changes when it moves on to its next split or starts the stage again. While that window is open, the test tower also shows on the browser source.

   The test tower follows Rivals per side and Tower order too, so you can see how tall the tower gets with 1, 2 or 3 rivals on each side.

5. Untick Show test tower when you are done. If you forget, it turns itself off when a real stage starts.

If the test tower does not show up, check that Tower on is ticked. When it is off, the test tower stays hidden too. Then check that the browser source URL matches the address on the plugin's screen. If OBS or Streamlabs started before SimHub, the source shows an error page until SimHub is running, then recovers by itself within about 15 seconds. If it does not, open the browser source's settings and press Refresh cache of current page.

## Settings

All settings are on the plugin's screen in SimHub, and the plugin saves them. Most apply at once. Rivals per side and the three Time Trial settings take effect from the next stage or run. Hover over the question mark next to a setting to see what it does.

| Setting | Default | Notes |
| --- | --- | --- |
| Pinned club | Any of my clubs | At the top of the screen, under "Driving a club rally?". Only needed if two or more of your clubs run a rally on the same stage and car class at once. See [Pinning a club](#pinning-a-club) below. |
| Time Trial surface | Dry | At the top of the screen, under "Driving a Time Trial?", while Time Trial tower is on. Press Wet before a wet stage. See [Time Trial surface](#time-trial-surface) below. |
| Time Trial rivals | Friends | At the top of the screen, under "Driving a Time Trial?", while Time Trial tower is on. Friends, or All players |
| Tower on | On | To turn it on and off from your wheel or keyboard, press Click to configure under it, then press the button you want to use |
| Rivals per side | 2 | 1 to 3 drivers above and below you |
| Tower order | Rally time | Rally time, or Stage time to sort the rows by the stage gap. Time Trial and a rally's first stage look the same either way. |
| Time Trial tower | On | |
| Result hold | 15 s | How long the final result stays up after the finish |
| Always show | Off | Keeps the final result up until your next stage |
| Rally standings | Off | Shows the rally standings between stages. See [Rally standings](#rally-standings) below. |
| Standings rows | 10 | How many drivers from the top the standings show, 3 to 20 |
| Corner | Top right | |
| Distance from edges, px | 40, 40 | Pixels on the 1920 by 1080 page. The first is from the side, the second from the top or bottom |
| Size | 100% | 50% to 200% |
| Ahead, behind and highlight colours | Green, red, orange | |
| Panel opacity | 88% | |
| Title, Headings, Names, Positions, Times and Bottom line text | 100% each | Text size for each part of the tower, 50% to 200%. The rows and the tower grow with bigger text. Size still scales the whole tower on top. |
| Port | 8889 | Under Advanced, then Web server. Change it if something else uses 8889, then update the browser source |

### Pinning a club

EA Sports WRC does not tell SimHub which club you are driving in, only the stage and car class. When a stage starts, the plugin searches your active clubs on RaceNet and picks the one with an open rally on that stage.

If two or more of your clubs run rallies on the same stage and car class at the same time, the plugin cannot always tell which club you are in. When it can't, the stream shows this notice in place of the tower until you pin a club or the stage ends, so you can spot it in your stream preview even when SimHub is out of sight. The status line on the plugin's screen reads "More than one open club rally fits this stage. Pin a club to choose."

<img src="docs/images/tower-notice.png" alt="The notice in the tower's corner: More than one club fits this stage. Pin your club in WRC rival tower." width="440">

The plugin tries to work it out by itself first. Club rally stages are driven in order, so it rules out any rally where you have not yet driven the previous stage. After you finish a stage where it showed the notice, it checks which club got your time and uses that club for the rest of the rally, even after SimHub restarts. So usually only the first stage of a rally is affected.

The plugin can also pick the wrong club. The status line on the plugin's screen names the club it picked. If that is not the club you are racing in, pin the right one with the steps below.

To pin a club:

1. Open the plugin's screen in SimHub and find "Driving a club rally?" at the top of the screen, under Status.

   <img src="docs/images/setup/plugin-pinned-club.png" alt="The Driving a club rally? box at the top of the plugin's screen, with the club list and the Load my clubs button" width="400">

2. Press Load my clubs to fetch your clubs from RaceNet. The list only shows "Any of my clubs" until you load them.
3. Choose the club you are racing in from the list.

You can pin a club in the middle of a stage. The plugin searches again straight away, and the tower appears filled in for the splits you have already passed.

While a club is pinned, the plugin searches only that club. When you race in another club later, set the list back to "Any of my clubs" or choose the new club. Restarting SimHub also puts it back to "Any of my clubs".

### Time Trial surface

Time Trial keeps separate leaderboards for dry and wet stages. EA Sports WRC does not tell SimHub whether the stage is dry or wet, so the plugin uses the surface you pick under "Driving a Time Trial?". If it is set wrong, the tower compares you with times from the other surface.

Before you drive a wet stage, open the plugin's screen in SimHub, find "Driving a Time Trial?" at the top of the screen under Status, and press Wet. Press Dry again for dry stages. That box only shows while Time Trial tower is ticked under Tower.

The plugin only reads this setting as the stage starts. If you change it partway through, restart the stage. The status line on the plugin's screen shows the surface in use, for example "Time Trial, Bergsøytjønn, wet".

### Rally standings

Tick Rally standings to fill the gaps between club rally stages. After you finish a stage and the result hold runs out, the tower is replaced by the top of the rally standings, with each driver's total time and gap to the leader. If you are lower down, your own row is added at the bottom. The board stays up until you start your next stage, then the normal tower takes over again. It also shows straight away if you retire.

<img src="docs/images/tower-standings.png" alt="Rally standings between stages" width="440">

The standings update every minute while they are up, as other drivers finish the stage. Before you have finished a stage in the rally, the board shows the first stage's times instead.

The game tells SimHub nothing until a stage is loaded, so the plugin can't tell which rally you are about to drive. If you want the board up before your first stage of the day, pin your club. The plugin then shows that club's open rally as soon as SimHub starts. Without a pinned club, the board first appears after you finish a stage.

With Show test tower on, the test tower ends with a made-up standings board while Rally standings is ticked, so you can check how it fits on your stream. The board lists as many drivers as Standings rows, with your own row below them, which is the tallest it can get. Ticking Rally standings or changing Standings rows shows on the test tower's next board.

## Updating and uninstalling

When a new version comes out, the plugin tells you with a Windows notification and a blue banner at the top of its screen in SimHub. Click either one to open the download page. It checks when SimHub starts and twice a day after that, and it notifies you once for each new version.

To update, download the newer zip and repeat [Copy the files into SimHub](#3-copy-the-files-into-simhub). When Windows asks, choose Replace the files in the destination. Your settings and RaceNet sign-in are kept.

To uninstall, press Sign out first if you want the RaceNet token removed too. Then close SimHub and delete the eight `WrcRivalOverlay.*` files from the SimHub folder.

## Troubleshooting

- If SimHub does not list the plugin, Windows may be blocking the files you downloaded. Close SimHub, right-click the zip, choose Properties, tick Unblock at the bottom of the General tab and press OK. Then open or extract the zip again and copy the eight files from it into the SimHub folder, replacing the old ones.
- If the sign-in window fails to open, and you are on Windows 10, install WebView2 from [Microsoft](https://go.microsoft.com/fwlink/p/?LinkId=2124703) and try again. If it still fails, or you are on Windows 11, your SimHub may be newer than the plugin expects. Report your SimHub version on the [Issues page](https://github.com/soend/wrc-rival-overlay/issues).
- If the browser source stays empty, turn on Show test tower first, because the tower hides outside a stage. If it still shows nothing, check that Tower on is ticked and that the browser source has the same address as the plugin's screen.
- If the tower stays hidden during a club stage or a Time Trial run, first check that SimHub is receiving data from the game. If it is not, see [Set up EA Sports WRC in SimHub](#set-up-ea-sports-wrc-in-simhub). Otherwise check the status line on the plugin's screen, which says why. If it reads "No open club rally has a stage you have not driven on this route with this car class.", check the club list under "Driving a club rally?". A club you pinned for an earlier rally may still be set. See [Pinning a club](#pinning-a-club).
- If the stream shows "More than one club fits this stage. Pin your club in WRC rival tower." in place of the tower, see [Pinning a club](#pinning-a-club).
- If the sign-in is stuck, close SimHub, paste `%LOCALAPPDATA%` into File Explorer's address bar and open the `WrcRivalOverlay` folder there. Delete `signin.dat` and the `browser` folder in it. Leave the other files, because your settings are in them. Then start SimHub and sign in again.

When you report a problem, it helps to include what the plugin wrote to SimHub's log. That is `SimHub.txt` in the `Logs` folder inside the SimHub folder, and the plugin's lines start with `WRC rival tower:`. They never contain your token.

## For developers

The rest of this page is for people who want to change the plugin. To use it, you only need the steps above.

### Building from source

The repo has five projects:

| Project | Target | What it is |
| --- | --- | --- |
| `WrcRivalOverlay.Core` | .NET Standard 2.0 | RaceNet client, stage identification, rival selection, gaps and the overlay page. No SimHub or Windows code. |
| `WrcRivalOverlay.Web` | .NET Standard 2.0 | The local web server that serves the page and pushes the tower state to it |
| `WrcRivalOverlay.Host` | .NET Standard 2.0 | The plugin's code that needs neither SimHub nor WPF: running the tower, settings, RaceNet sign-in, the status line and the update check |
| `WrcRivalOverlay.Plugin` | .NET Framework 4.8 | The SimHub plugin, its settings screen and the sign-in window |
| `WrcRivalOverlay.Replay` | .NET 10 | Development tool. Plays a saved SimHub recording and saved RaceNet responses through the core and serves the tower in a browser, without the game. The tests use it. |

The plugin compiles against six of SimHub's own DLLs, which this repo does not include. Copy them from your SimHub folder into `lib/simhub` first. `tools/install-from-source.ps1` below does that for you. [lib/simhub/README.md](lib/simhub/README.md) lists the files and the versions releases are built against. Build and test with the .NET 10 SDK:

```
dotnet build
dotnet test
```

The tests need none of SimHub's DLLs, so on a fresh clone without them you can run the test project on its own:

```
dotnet test tests/WrcRivalOverlay.Core.Tests
```

The plugin builds on Linux too, settings screen included. Its code that needs neither SimHub nor WPF lives in `src/WrcRivalOverlay.Host` and is tested on Linux. On a Windows PC with SimHub, `tools/install-from-source.ps1` pulls, builds and copies the plugin into SimHub in one go. It is for working on the plugin. To just use it, install a release as above.

```powershell
powershell -ExecutionPolicy Bypass -File tools\install-from-source.ps1
```

### Docs

- [docs/spec.md](docs/spec.md) is the build spec.
- [GLOSSARY.md](GLOSSARY.md) defines the terms used in issues and code, such as rival, stage gap and overall gap.
- [docs/adr](docs/adr) records the architecture decisions.

### Making a release

Push a tag that starts with `v`, for example `git tag v0.1.0 && git push origin v0.1.0`. The [release workflow](.github/workflows/release.yml) builds the plugin on Windows against SimHub's own installer, zips it and attaches the zip to a GitHub release for that tag. The tests run first, on Linux. The plugin's screen shows the commit it was built from.

## License

Licensed under the [MIT License](LICENSE). The overlay font is Titillium Web, under the [SIL Open Font License](src/WrcRivalOverlay.Core/Overlay/fonts/OFL.txt).
