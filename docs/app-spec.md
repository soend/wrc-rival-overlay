# App spec

This is the build spec for the app: a standalone Windows program that serves the rival tower without SimHub. It also describes what changes in the SimHub plugin so the two can share one PC. Nothing in it is built yet.

It builds on [spec.md](spec.md), which describes the plugin as it is. Everything spec.md says about RaceNet, stages, rivals, gaps, the overlay state, the page and the tower's design holds for the app unchanged and is not repeated here. Once the app is built, this document is folded into spec.md.

Names used here: **the app** is the new program, **the plugin** is the SimHub plugin, and **host** means either when the difference does not matter. Other terms are in [GLOSSARY.md](../GLOSSARY.md).

Each section ends with the ticket that settled it. The tickets hold the reasoning and the measurements.

## What it is

The app does what the plugin does, with the game's telemetry read straight from the game. The Driver starts it by hand, it shows a window with the tower's settings and status, and it serves the same page on the same address to Streamlabs Desktop or OBS.

The reason for the app is that it is easier to hand to other drivers later: no SimHub to install and no files to copy into SimHub. This first version is for the Driver's own gaming PC. SimHub still runs there some of the time, so the app has to work next to it.

The plugin stays. Both hosts are kept and released together.

## Parts

Recorded in [ADR 0002](adr/0002-the-app-is-csharp-on-net-framework-with-wpf-ui.md).

| Part | Target | Owns |
| --- | --- | --- |
| Core library | .NET Standard 2.0 | Unchanged. See spec.md. |
| Web library | .NET Standard 2.0 | Unchanged. The local web server and the page. |
| Host library, new | .NET Framework 4.8 | Everything both hosts use that is not in Core or Web: the class that runs the tower, the settings and the shared settings file, the sign-in with its renewal and token store, the status line, the update check, the hand-over between hosts. |
| SimHub plugin | .NET Framework 4.8 | Reading SimHub's telemetry, its own settings screen, sign-in window and preview window, and the SimHub action that toggles the tower. |
| App, new | .NET Framework 4.8.1 | The telemetry listener and packet decoder, the game's telemetry config, its own window, sign-in window, tray icon and log files. Builds `WrcRivalOverlay.exe`. |
| Replay host | Current .NET, console | As today, and it also reads telemetry saved by the app. |

- The Host library is on .NET Framework 4.8 because the plugin loads it inside SimHub. Its project is `src/WrcRivalOverlay.Host`.
- The app targets .NET Framework 4.8.1, which Windows 11 includes from 22H2 on, so nothing is installed with it.
- The app's windows are WPF with the [WPF UI](https://github.com/lepoco/wpfui) library, 4.3.0 or later, for the current Windows look, and its tray package for the tray icon.
- The app brings its own copies of WebView2's files, Newtonsoft.Json and WPF UI. The plugin goes on using SimHub's copies of WebView2 and Newtonsoft.Json.
- The logic behind the windows is one copy in Host. Each host has its own windows. For the sign-in, the shared code drives WebView2 and each host supplies the window it sits in.
- Every project builds on the Linux development machine, and the logic tests run there.

```
game --UDP--> app ------samples--> Host --> core --state--> local web server --push--> overlay page in Streamlabs
game --UDP--> SimHub --> plugin --samples--^
```

Only one of the two paths is live at a time. See the next section.

Settled in [Runtime, UI framework and how the app shares code with the plugin](https://github.com/soend/wrc-rival-overlay/issues/27).

## Sharing one PC with the plugin

### Who runs the tower

Only one host runs the tower at a time, and the app wins. While the app runs, the plugin stands down: it serves no page, follows no stage, makes no RaceNet calls and does not renew the token. When the app closes or crashes, the plugin takes the tower back within a few seconds, also in the middle of a stage.

The app takes over even when it is not signed in or gets no telemetry. Its status row says what is missing, and the plugin does not step back in while the app runs.

### The hand-over

- The app holds a named Windows signal for as long as it runs. Windows drops it when the app exits or crashes. The plugin looks for it every two seconds.
- When the plugin stands down, it stops renewing, finishes a renewal already under way, saves the token and closes the port last. A free port tells the app the plugin has finished.
- When the app exits, it does the same in the same order and drops its signal last.
- A host that takes charge reads the stored token and the settings file again before anything else, because the other host may have changed them.
- Starting the app a second time brings the first copy's window to the front and exits.
- A run first seen with its clock already running is not followed, as spec.md says. So after a hand-over in the middle of a stage, the host in charge shows the tower from the next run.

### What the hosts share

Everything in `%LOCALAPPDATA%\WrcRivalOverlay`:

- the RaceNet sign-in: `signin.dat` and the sign-in browser profile in `browser`. Signing out in one host signs out both.
- one settings file, `settings.json`, with the fields the plugin saves today
- the splits cache, the saved RaceNet data and `update-notified.txt`

The port is one of the shared settings, 8889 by default, so the browser source address is the same whichever host runs the tower. The page reconnects by itself after a hand-over.

Settings only the app has go in a second file, `app.json`, in the same folder: the window's size and place, the telemetry port, the time of the app's last change to the game's config, whether the tray notification has been shown, and Save telemetry.

### Where the shared settings file comes from

- It is made once, by whichever host first starts without it.
- The plugin fills it from the settings SimHub saved for it.
- The app finds SimHub's folder the way `tools/install-from-source.ps1` does, through the uninstall entries in the registry and then the two Program Files folders, and reads `PluginsData\Common\RivalTowerPlugin.Settings.json`. That file is one flat JSON object with the fields of `PluginSettings`. If the app cannot find it, it starts with defaults.
- Once the shared file exists, both hosts use it and neither overwrites it from SimHub's copy. SimHub's copy stays where it is and is not written again.

### Different versions side by side

There is no version check between the hosts. A host keeps the settings it does not know when it saves the shared file, and ignores what it does not understand. A newer app next to an older plugin keeps working.

### An older plugin that does not stand down

The app waits a few seconds for the port. If the port is still taken, the status row says another program is serving on it. Until the port is free the app does not run the tower or renew the token. It keeps trying and starts by itself once the port is free.

Settled in [How the app and the plugin share one PC](https://github.com/soend/wrc-rival-overlay/issues/23) and [How the app is built and gets onto the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/39).

## Telemetry in

### The structure

The app asks the game for a telemetry structure of its own, named `rivaltower`, because the game's stock structure lacks eight of the ten channels the tower reads. The structure file is `udp\rivaltower.json` in the game's telemetry folder. It has two packets, and both arrive on one port.

Every packet starts with the same two header channels: `packet_4cc`, which tells start from update, and `packet_uid`.

| Packet | Channels after the header | Length | Sent |
| --- | --- | --- | --- |
| `session_start` | none | 12 bytes | once, `frequencyHz` 0 |
| `session_update` | `game_mode`, `stage_shakedown`, `route_id`, `vehicle_class_id`, `stage_current_time`, `stage_progress`, `stage_previous_split_time`, `stage_result_status`, `stage_result_time` | 35 bytes | every frame, `frequencyHz` -1 |

A packet is the header channels, then the packet's channels, little endian, with nothing else. A boolean is one byte. The update packet carries what the plugin reads through SimHub, so Host gets the same sample from both hosts. The start packet's `packet_uid` stands in for the session start id the plugin gets from SimHub. The pause, resume and end packets are not asked for.

### Reading packets

- The app listens on `127.0.0.1` only.
- It accepts the packet code in lower or upper case. The game sends lower case, `sess` and `sesu`, and its own reference file lists capitals.
- A packet with an unknown code or the wrong length is ignored, and the log says so once per kind.
- A packet whose `packet_uid` repeats the one before is skipped, as in the plugin.
- After three seconds without packets the app counts the stage as over for its status row. The game stops about two seconds after the finish and sends nothing while paused, so a pause also shows "Waiting for a stage". The tower itself does not change on a pause.

### Switching telemetry on

- The app finds the telemetry folder through Windows' own Documents location, as `My Games\WRC\telemetry`, so a Documents folder moved to OneDrive still works. If the folder is not there, the status row says to start the game once, and there is no button.
- When its entries are missing, the status row says so and shows a "Switch telemetry on" button. One click writes the structure file and adds the app's two entries to `config.json`. Every other entry stays as it is.
- The app never changes the game's files without a click. If another tool or a game update removes or switches off its entries, the button comes back.
- Once telemetry is on, a quiet "Remove from the game's config" control deletes the two entries and the structure file. Exiting the app removes nothing.
- The entries count as in place when both are there, switched on, sent to this PC, on one port, and the structure file matches what this version of the app expects. Anything else shows the button, which then repairs and does not add a second set.
- The app looks at the folder when it starts, when the game starts and after each click. It does not watch the file all the time.

### The telemetry port

The app picks the port itself and there is no setting for it. The window shows which port it uses. It starts from 20888 and goes up one at a time while the port is used by another entry in `config.json` or cannot be opened.

If the port the entries name cannot be opened when the app starts, the status row says another program uses it, and its button moves the entries to the next free port.

### Writing the game's config

- Before its first change, the app saves a copy of `config.json` next to it as `config.rivaltower-backup.json`. It does not overwrite that copy later.
- The file is UTF-8 with no byte order mark. The app writes it the way SimHub does: same entries, same order, same fields, two-space indent, and the line endings the file had. It reads the file back after writing and says so if that fails.
- If `config.json` cannot be read as JSON, the app changes nothing and the status row says the file is damaged.

### Knowing the game's state

- The app looks for the game by its program name every few seconds, without opening the process. The name is expected to be `WRC.exe` and is confirmed on the gaming PC before first use.
- The game reads its config only when it starts and rewrites `log.txt` in the telemetry folder each time. The app takes that file's time as the game's start. If the app changed its entries after that, the status row says to restart the game.
- There is no warning after a long silence. The game sends nothing between stages, so silence cannot prove a broken set-up.

Settled in [Which telemetry packets the app asks the game for](https://github.com/soend/wrc-rival-overlay/issues/25) and [How the app switches on the game's telemetry](https://github.com/soend/wrc-rival-overlay/issues/26), on the facts from [Check the game's telemetry folder on the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/21).

## From start to exit

### Starting

The Driver starts the app by hand. It never adds itself to Windows start-up. It opens its window, at the size and place it had last time.

If the sign-in lapsed because no host ran for more than a day, the app does what the plugin does: it tries a silent renewal with the saved browser profile, and if that fails the window shows "Sign in again".

### Minimising and the tray

- Minimise takes the app off the taskbar and into the tray, where it keeps serving the tower.
- The tray icon shows only while the window is minimised. A click on it brings the window back.
- The first time the Driver minimises, a Windows notification says the app is still running in the tray. It appears once.
- The Windows notification for "Sign in again" appears only while the app sits in the tray.

### Closing

X exits the app, and it always asks first. Exit in the tray menu asks the same question. When Windows shuts down or the Driver signs out of Windows, the app exits without asking. On every exit it saves the token first.

### Log

One text file per day in `%LOCALAPPDATA%\WrcRivalOverlay\logs`, the last seven days kept, with the lines the plugin logs today. No token or player name is written.

Settled in [What the app does from start to exit](https://github.com/soend/wrc-rival-overlay/issues/24).

## The window

The mock-up the Driver chose from is `dev/prototype-app-window/index.html` on the `prototype/app-window` branch, variant D. It is drawn in HTML and wired to nothing. Its wording is replaced by [Texts](#texts).

The window follows Windows' light or dark setting. It has four tabs: Dashboard, Tower, Appearance and More.

### Dashboard

- A coloured status row on top, with a headline, a second line, and the one button that fixes the problem when there is one. The row shows on this tab only.
- A banner when a newer release is out, with a link to its page.
- On the left: Tower on, then the ready check with one line each for RaceNet, game telemetry, the game and the stage. Each line has a mark for fine, waiting or needs attention. The RaceNet line carries Sign out. The telemetry line shows the port and the control that removes the entries from the game's config.
- Under the ready check: the browser source address with Copy.
- On the right: a live picture of the tower as the browser source shows it, with Show test tower under it.

### Tower

Rivals per side, Tower order, Pinned club with Load my clubs and Show test tower. Then a Time Trial group with Time Trial tower, Time Trial surface and Time Trial rivals. Then an "After the finish" group with Result hold, Always show, Rally standings and Standings rows.

### Appearance

The controls on the left in three groups: place and size, Colours, and Text sizes. The live picture of the tower sits on the right and changes as the controls move. Reset appearance is under the picture.

The live picture replaces a preview window. The app has none. The picture shows the app's own page scaled down, and its size is left to the build.

### More

- Advanced: the web server's port, Save RaceNet data with Open folder, Save telemetry with Open folder, and Open log folder.
- About: the version with the commit it was built from, and the links the plugin's About section has.

### Settings

The app has every setting in spec.md's Settings table, with the same defaults and ranges, saved in the shared file. Two differences:

- There is no "Button to show or hide the tower". The Driver shows and hides the tower in the Streamlabs source list, or with Tower on.
- Save telemetry is new and only the app has it. See [Testing](#testing).

Each setting keeps its label and its help text from the plugin.

### Tray menu

The first line is the status row's headline with its coloured mark, and it cannot be clicked. Then Open, Tower on with a tick, and Exit.

Settled in [What the app's window and tray menu look like](https://github.com/soend/wrc-rival-overlay/issues/28).

## Texts

- The app is called "WRC rival tower" in its window title, tray and exit question, the name the plugin has in SimHub. Where the plugin has to tell the two apart it says "the WRC rival tower app".
- A text both hosts show has one wording that names the tower, not the host.
- While the game is on a stage, the status row's second line is the plugin's existing status line, so those texts stay one copy.
- Port numbers in the texts below are the ports in use.

### The status row

| When | Headline | Second line | Button |
| --- | --- | --- | --- |
| Following a stage with rivals | Showing the tower | the plugin's line, such as "Club 02, Rally Scandia, SS2. Rivals: Rival01, Rival02." | |
| Test tower showing | Showing the test tower | A made-up stage plays on the browser source. | |
| Tower on is off | The tower is switched off | Tick Tower on to show it again. | |
| On a stage, nothing to show | No rivals on this stage | the plugin's line, which says why | |
| RaceNet fails | RaceNet error | the plugin's line with the error | |
| Game not running | Waiting for the game | Start EA Sports WRC. | |
| Game running, no stage | Waiting for a stage | The tower appears when a club rally stage or a Time Trial starts. | |
| Telemetry entries missing | Telemetry is not switched on | The game does not send its stage data to the app yet. One click adds it to the game's config. | Switch telemetry on |
| Entries added after the game started | Restart the game to switch telemetry on | The game reads its config only when it starts. | |
| Telemetry port taken | Another program uses port 20888 | One click moves the app's telemetry to a free port. | Move to a free port |
| Telemetry folder missing | Start the game once | The game makes its telemetry folder on its first start. Then come back here. | |
| `config.json` unreadable | The game's telemetry config is damaged | The app changed nothing. Fix or delete config.json in the game's telemetry folder. | |
| Never signed in | Not signed in | Sign in with your EA account to see your rivals. | Sign in to RaceNet |
| Sign-in ran out | Sign in again | the reason, as the plugin gives it | Sign in to RaceNet |
| Web port taken | Another program is serving on port 8889 | If SimHub is running, update the WRC rival tower plugin there or switch it off. The app starts by itself when the port is free. | |

When several apply, the row shows the first of: web port taken, sign-in, telemetry, game, stage. The ready check shows every line whatever the row shows.

### Ready check lines

| Line | Texts |
| --- | --- |
| RaceNet | Signed in as *name* · Not signed in · Sign in again · Checking the sign-in · Renewing the sign-in |
| Game telemetry | Switched on, port 20888 · Not switched on · Restart the game to switch it on · Port 20888 is used by another program · Start the game once |
| Game | EA Sports WRC is running · Not running |
| Stage | the club, rally and stage as the plugin words it · No stage yet |

The control on the telemetry line reads "Remove from the game's config".

### Tray

- Tooltip on the icon: "WRC rival tower: *headline*"
- First minimise, shown once. Title: "WRC rival tower is still running". Text: "It keeps serving the tower from the tray. Click the icon to open it."

### Exit question

- Title: "Exit WRC rival tower?"
- Text: "The app stops serving the tower."
- Buttons: Exit, Cancel

### Texts both hosts share

- Notice on stream: "More than one club fits this stage. Pin your club in WRC rival tower." It replaces "Pin your club in SimHub."
- Two status texts lose the word "below", because the app's button is not below the text: "Sign-in needed. Use Sign in to RaceNet." and "Not signed in. Use Sign in to RaceNet."

### Sign-in notification

The title stays "WRC rival tower: sign in to RaceNet".

- Plugin, unchanged: "Open SimHub, WRC rival tower, and use Sign in to RaceNet. *reason*."
- App, only while it sits in the tray: "Open WRC rival tower and use Sign in to RaceNet. *reason*."

### Update notice

The plugin's texts, in both hosts: "WRC rival tower v1.3.0 is out" and "Click here for the download page. Your settings and RaceNet sign-in are kept when you update."

### Save telemetry

Label "Save telemetry". Help text: "Saves every packet the game sends, for making test data."

### The plugin while it stands down

- Notice on its screen: "The WRC rival tower app is running and serves the tower. Change settings and sign in there. Close the app to hand the tower back to SimHub."
- Its status line: "The WRC rival tower app serves the tower."

Settled in [What the two hosts say in their texts](https://github.com/soend/wrc-rival-overlay/issues/37).

## Changes to the plugin

- The shared code moves into the Host library. The plugin's zip gains `WrcRivalOverlay.Host.dll` and its `.pdb`.
- It stands down while the app runs and takes the tower back when the app is gone, as [Sharing one PC with the plugin](#sharing-one-pc-with-the-plugin) describes.
- It saves its settings in the shared `settings.json` and fills that file once from SimHub's copy.
- While it stands down, its screen shows the notice, its settings, sign-in and test tower are greyed out, and the SimHub action that toggles the tower does nothing. Only the host in charge writes the settings file.
- The texts both hosts share change as listed under [Texts](#texts).
- The README follows: the zip's new name, eight files to copy, and the new stream notice.

## Build, release, update

- One tag builds both hosts from the same commit, such as `v1.3.0`. The tag goes into the app as its release version, as it does into the plugin.
- The release workflow builds the app next to the plugin and attaches two zips to the GitHub release:
  - `WrcRivalOverlay-Plugin-v1.3.0.zip`, which replaces `WrcRivalTower-v1.3.0.zip` and holds eight files
  - `WrcRivalOverlay-Standalone-v1.3.0.zip`, which holds one folder, `WrcRivalOverlay`, with `WrcRivalOverlay.exe` and everything it needs beside it
- The test job on Linux also builds the app's project, so a pull request that breaks the app's build fails.
- `tools/install-from-source.ps1` stays a plugin tool and copies the two new Host files too. There is no build script for the app.
- The app lives in a folder the Driver chooses, with a shortcut made by hand. To update: exit the app and unzip the new version over the old folder. Settings, sign-in and logs are in `%LOCALAPPDATA%\WrcRivalOverlay`, so replacing the folder loses nothing.
- The app runs the update check spec.md describes, from the shared code: when it starts and every 12 hours after that. A newer release shows the banner on the Dashboard and raises one Windows notification. Both hosts share `update-notified.txt`, so one release notifies once. Nothing downloads or installs by itself. A build without a release version never asks.
- The README does not mention the app yet.

Settled in [How the app is built and gets onto the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/39).

## Testing

### Saving telemetry

With Save telemetry on, the app writes one text file per run of the app under `%LOCALAPPDATA%\WrcRivalOverlay\telemetry-saves`. Each line is one packet: the time since the app started in milliseconds, then the packet's bytes as hex. Packets hold no names or ids, so a capture needs no anonymizing. The replay host and the tests read these files, so new fixtures no longer need SimHub.

The capture from the check on the gaming PC, one Time Trial stage with a pause, is in that script's CSV layout. It is converted once and becomes the first fixture.

### Tests on the Linux machine

- Packets decode to the expected values: stage time, progress, status and the other tower channels.
- A whole captured drive, with its saved RaceNet answers, is replayed through the tower, and the test checks the moments that matter. The tower appears, the rivals are right, the result shows at the finish, a restart starts a fresh run, and a retirement hides the tower.
- Standing down, taking the tower back and the move of the settings into the shared file are tested with stand-ins for the Windows signal, the port and the files.
- Reading and writing the game's `config.json` is tested against copies of real files, with other tools' entries in them.

There is no test that compares the app's result with the plugin's on the same drive.

### Drives to capture from the app

Each is captured with Save telemetry and Save RaceNet data on, and becomes a fixture with a replay test:

- a club rally stage from start to finish
- a restart part way, driven to the finish
- a retirement part way
- starting the app while a stage is under way, which shows that a run joined part way is not followed

### Checklists on the gaming PC

The app's first-run checklist. It is run once before first use on stream and again after changes to these parts:

- the window and its four tabs, in Windows' light and dark setting
- the live picture of the tower
- minimise to the tray, the one-time notification and the tray menu
- the exit question
- sign-in and sign-out
- Switch telemetry on, and removing it again
- starting a second copy of the app
- whether Windows Firewall asks about the two local ports
- the game's program name, expected to be `WRC.exe`

The hand-over checklist, with SimHub running:

- start the app in the middle of a stage
- close the app in the middle of a stage
- end the app in Task Manager
- check that the settings SimHub saved carried over into the shared file

The app counts as right for use on stream when the four captured drives pass and both checklists are done.

Settled in [How the app and the plugin's changes are shown to be right](https://github.com/soend/wrc-rival-overlay/issues/38).

## Order of work

1. Move the shared code into the Host library with no behaviour change. Every existing test passes unchanged, and the plugin is driven once on the gaming PC before anything is built on top.
2. The shared settings file, standing down and taking the tower back, in the plugin.
3. The app.

## Not in this version

- Dropping the plugin.
- Public release work for the app: the SmartScreen warning, code signing, an installer, automatic updating, winget and the README's install steps.
- A hotkey, a wheel-button binding or a web address to show and hide the tower.
- Anything outside Windows.

## Where the decisions came from

The map of this effort is [Map: a spec for the app that serves the tower without SimHub](https://github.com/soend/wrc-rival-overlay/issues/20). Two investigations informed the runtime decision without becoming part of the design: [What writing the app in Rust would cost](https://github.com/soend/wrc-rival-overlay/issues/31) with [What the plugin and a Rust core would pass to each other](https://github.com/soend/wrc-rival-overlay/issues/34) and [Load a Rust library inside SimHub on the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/35), and [Which UI framework and .NET version give the app a current Windows look](https://github.com/soend/wrc-rival-overlay/issues/22).
