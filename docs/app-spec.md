# App spec

This is the build spec for the app: a standalone Windows program that serves the rival tower without SimHub. It also describes what changes in the SimHub plugin so the two can share one PC. The alpha of the app and of the plugin's changes is built. Still open on the gaming PC are driving the plugin once after the move to Host, the [checklists](#checklists-on-the-gaming-pc) and the [drives to capture from the app](#drives-to-capture-from-the-app). The alpha itself stands in for the Windows probe in the [order of work](#order-of-work).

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
| Host library, new | .NET Standard 2.0 | Everything both hosts use that has no WPF or WebView2 dependency: the class that runs the tower, the settings and the shared settings file, the sign-in session with its renewal and token store, the status line, the update check, the hand-over logic. |
| SimHub plugin | .NET Framework 4.8 | Reading SimHub's telemetry, its thin WebView2 sign-in adapter against SimHub's WebView2, its own settings screen, sign-in window and preview window, and the SimHub action that toggles the tower. |
| App, new | .NET Framework 4.8, x64 | The telemetry listener and packet decoder, the game's telemetry config, its thin WebView2 sign-in adapter against NuGet WebView2, its own window, sign-in window, modal exit dialog, tray icon, notifications and log files. Builds `WrcRivalOverlay.exe`. |
| Replay host | Current .NET, console | As today, and it also reads telemetry saved by the app (plain text and `.gz`). |

- The Host library targets `.NET Standard 2.0`, like Core and Web, with no WPF or WebView2 dependency. Its project is `src/WrcRivalOverlay.Host`. That lets `WrcRivalOverlay.Core.Tests` reference Host directly on Linux, avoids a strong-named WebView2 version mismatch inside SimHub, and lets the Linux test job build the app without `lib/simhub`.
- The app targets `.NET Framework 4.8` and `x64`. Windows 10 (from 1903) and Windows 11 include .NET Framework 4.8, and Windows 11 22H2+ runs 4.8 binaries on its built-in 4.8.1 runtime, so nothing is installed with it.
- The app's windows are WPF with the [WPF UI](https://github.com/lepoco/wpfui) library, 4.3.0 or later, for the current Windows look, and its tray package for the tray icon.
- The app brings its own copies of WebView2's files (including the native `win-x64` `WebView2Loader.dll`), Newtonsoft.Json and WPF UI. The plugin goes on using SimHub's copies of WebView2 (`1.0.3595.46`) and Newtonsoft.Json.
- The app is one file, `WrcRivalOverlay.exe`. Every DLL it brings is inside the exe as a resource. .NET Framework cannot load a native DLL from memory, and WebView2 finds its loader by the folder its own DLL came from, so the exe unpacks all of them into `%LOCALAPPDATA%\WrcRivalOverlay\lib\<build>` the first time it starts and loads them from there. It rewrites a file that is missing or differs from its own copy, and removes the folders of earlier builds once it knows no other copy of the app runs. When unpacking fails the app says so in a message box, since its log needs one of those DLLs.
- The logic behind the windows is one copy in Host. Each host has its own windows and compiles its own thin `WebViewSignInBrowser` adapter against its own WebView2 reference, while the sign-in session, page watch and cookie watch live once in Host.
- Every project builds on the Linux development machine, and the logic tests run there.

```
game --UDP--> app ------samples--> Host --> core --state--> local web server --push--> overlay page in Streamlabs
game --UDP--> SimHub --> plugin --samples--^
```

Only one of the two paths is live at a time. See the next section.

Settled in [Runtime, UI framework and how the app shares code with the plugin](https://github.com/soend/wrc-rival-overlay/issues/27) and [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42).

## Sharing one PC with the plugin

### Who runs the tower

Only one host runs the tower at a time, and the app wins. While the app runs, the plugin stands down: it serves no page, follows no stage, makes no RaceNet calls and does not renew the token. When the app closes or crashes, the plugin takes the tower back within a few seconds, also in the middle of a stage.

The app takes over even when it is not signed in or gets no telemetry. Its status row says what is missing, and the plugin does not step back in while the app runs.

### The hand-over

- The app holds a named Windows signal for as long as it runs, created with a permissive current-user ACL so an elevated SimHub and a non-elevated app interoperate. Windows drops the signal when the app exits or crashes. The plugin looks for it every two seconds.
- When the plugin stands down, it stops renewing, finishes a renewal already under way, closes `TowerPreview` and cancels any open `SignInWindow` or silent renewal, flushes dirty settings and saves the token, and closes the HTTP port last. A free port tells the app the plugin has finished.
- When the app exits, it stops renewing, finishes any renewal under way, flushes dirty settings and saves the token, closes the HTTP port, and drops its named Windows signal last.
- A host that takes charge reads `settings.json` and unconditionally reloads `signin.dat` before anything else, because the other host may have changed them. `SignInSession` has explicit suspend and resume steps, and resume clears the in-memory tokens and account name when `signin.dat` is gone.
- Starting the app a second time signals a second named wake event (with the same current-user ACL) so the first copy restores itself from the tray and comes to the front without relying on window messages across UIPI, then the second copy exits.
- A run first seen with its clock already running is not followed, as spec.md says. So after a hand-over in the middle of a stage, the host in charge shows the tower from the next run.

### What the hosts share

Everything in `%LOCALAPPDATA%\WrcRivalOverlay`:

- the RaceNet sign-in: `signin.dat` and the sign-in browser profile in `browser`. Signing out in one host signs out both.
- one settings file, `settings.json`, with the fields the plugin saves today
- the splits cache, the saved RaceNet data and `update-notified.txt`

Each host keeps its own preview WebView2 profile folder: the plugin keeps `preview`, and the app uses `app-preview`, so the two never collide on one user data directory.

The port is one of the shared settings, 8889 by default, so the browser source address is the same whichever host runs the tower. The page reconnects by itself after a hand-over.

Settings only the app has go in a second file, `app.json`, in the same folder: the window's size and place, the time of the app's last change to the game's config, whether the tray notification has been shown, and Save telemetry.

### Where the shared settings file comes from

- It is made once, by whichever host first starts without it.
- The plugin fills it from the settings SimHub saved for it.
- The app finds SimHub's folder the way `tools/install-from-source.ps1` does, through the uninstall entries in the registry and then the two Program Files folders, and reads `PluginsData\Common\RivalTowerPlugin.Settings.json`. That file is one flat JSON object with the fields of `PluginSettings`. If the app cannot find it, it starts with defaults.
- Once the shared file exists, both hosts use it and neither overwrites it from SimHub's copy. SimHub's copy stays where it is and is not written again.

### Different versions side by side

There is no version check between the hosts. A host keeps the settings it does not know when it saves the shared file, and ignores what it does not understand. `PluginSettings` preserves unknown keys with `[JsonExtensionData]` across `Clone()` and `Normalized()`, and both hosts write `settings.json` atomically through a temp file and replace, as `TokenStore` does. A newer app next to an older plugin keeps working.

### An older plugin that does not stand down

The app waits a few seconds for the port. If the port is still taken, the status row says another program is serving on it. Until the port is free the app does not run the tower or renew the token, and disables Sign in and Sign out on the ready check so it cannot race an older plugin on `signin.dat`. It keeps trying and starts by itself once the port is free.

Changing the web server port under More -> Advanced retries immediately on the new port. If a port change while running hits a port another program already uses, the app enters the same web-port-taken state and keeps retrying until the port frees or changes.

Settled in [How the app and the plugin share one PC](https://github.com/soend/wrc-rival-overlay/issues/23), [How the app is built and gets onto the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/39) and [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42).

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
- The entries count as in place when both are there, switched on, sent to `127.0.0.1` on one port, with `frequencyHz` 0 for `session_start` and -1 for `session_update`, no other enabled entry in `config.json` uses that port, and the structure file matches what this version of the app expects. Anything else shows the button: "Move to a free port" when another enabled entry or program uses the port, or "Switch telemetry on" to add or repair without adding a second set.
- The app checks the folder when it starts, when the game starts and after each click. While waiting for a game restart, a first-run telemetry folder, or a damaged `config.json` to be fixed, it keeps re-checking on the few-second game-check timer, since the game creates the folder and rewrites `log.txt` only after EA AntiCheat and engine startup finish.

### The telemetry port

The app picks the port itself and there is no setting for it. `config.json` is the sole source of truth for the port the app listens on; the port is not duplicated in `app.json`. The window shows which port it uses. When picking a port, the app starts from 20888 and goes up one at a time while the port is used by another entry in `config.json` or cannot be opened.

If the port the entries name cannot be opened when the app starts, or another enabled entry in `config.json` also targets it, the status row says another program uses it, and its button moves the entries to the next free port.

### Writing the game's config

- Before its first change, the app saves a copy of `config.json` next to it as `config.rivaltower-backup.json`. It does not overwrite that copy later.
- The file is UTF-8 with no byte order mark. The app writes it the way SimHub does: same entries, same order, same fields, two-space indent, and the line endings the file had. It reads the file back after writing and says so if that fails.
- If `config.json` cannot be read as JSON, the app changes nothing and the status row says the file is damaged.

### Knowing the game's state

- The app looks for the game by its program name every few seconds, without opening the process. The name is expected to be `WRC.exe` and is confirmed on the gaming PC before first use.
- The game reads its config only when it starts and rewrites `log.txt` in the telemetry folder each time. The app takes that file's time as the game's start. When the game is running and the app changed its entries after `log.txt`'s time (or `log.txt` does not exist yet), the status row says to restart the game. When the game is not running, the change takes effect on the next start without asking for a restart. Receiving any valid UDP packet also clears the restart-needed state at once.
- There is no warning after a long silence. The game sends nothing between stages, so silence cannot prove a broken set-up.

Settled in [Which telemetry packets the app asks the game for](https://github.com/soend/wrc-rival-overlay/issues/25), [How the app switches on the game's telemetry](https://github.com/soend/wrc-rival-overlay/issues/26) and [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42), on the facts from [Check the game's telemetry folder on the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/21).

## From start to exit

### Starting

The Driver starts the app by hand. It never adds itself to Windows start-up. It opens its window, at the size and place it had last time.

If the sign-in lapsed because no host ran for more than a day, the app does what the plugin does: it tries a silent renewal with the saved browser profile, and if that fails the window shows "Sign in again".

### Minimising and the tray

- Minimise takes the app off the taskbar and into the tray, where it keeps serving the tower.
- The tray icon shows only while the window is minimised. A click on it brings the window back.
- The first time the Driver minimises, a Windows notification says the app is still running in the tray. It appears once.
- The Windows notification for "Sign in again" appears only while the app sits in the tray.
- Windows notifications (update available on startup, first minimise, and sign-in again while in the tray) use the plugin's temporary `NotifyIcon` balloon pattern (or native Windows toasts if verified in the Windows probe) so they work whether the window is open or minimised in the tray.

### Closing

X exits the app, and it always asks first. Exit in the tray menu asks the same question. The exit question is a small top-level modal WPF UI window (not an in-window `ContentDialog`), so embedded WebView2 views cannot paint over it and Exit from the tray works cleanly. When Windows shuts down or the Driver signs out of Windows, the app exits without asking. On every exit it flushes dirty settings and saves the token before closing the HTTP port and dropping its named Windows signal.

### Log

One text file per day in `%LOCALAPPDATA%\WrcRivalOverlay\logs`, the last seven days kept, with the lines the plugin logs today. No token or player name is written.

Settled in [What the app does from start to exit](https://github.com/soend/wrc-rival-overlay/issues/24) and [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42).

## The window

The mock-up the Driver chose from is `dev/prototype-app-window/index.html` on the `prototype/app-window` branch, variant D. It is drawn in HTML and wired to nothing. Its wording is replaced by [Texts](#texts).

The window follows Windows' light or dark setting until the switch in the title bar says otherwise. The switch is a button left of the window's own buttons, with a moon while the window is light and a sun while it is dark. A click changes the window to the other mode, and `app.json` keeps the choice as `Theme`, `light` or `dark`. A click back to the mode Windows itself is in saves nothing, and the window follows Windows again. The window has three tabs: Dashboard, Appearance and More. An earlier alpha had a Tower tab between the first two. The Driver read its settings as part of the tower's look, so they moved to Appearance, and its Time Trial switch moved to More.

### Dashboard

- A coloured status row on top, with a headline, a second line, and the one button that fixes the problem when there is one. The row shows on this tab only.
- A banner when a newer release is out, with a link to its page.
- Under those, two cards side by side, in the same two columns as the rest of the tab. Each opens with the question that says when it matters, and holds what the game does not tell the app about it. "Driving a club rally? Pick your club." holds the club list with Load my clubs, and the line Load my clubs answers with shows under it. "Driving a Time Trial? Pick the surface and the rivals." holds two pairs of buttons, Dry and Wet, then Friends and All players, with the one in use in the accent colour. A wrong choice puts the wrong rivals on stream, so these sit on the first tab and not among the other tabs' settings. Each one's help shows on hover. With Time Trial tower switched off on More, the Time Trial card is hidden and the club card takes the whole width. The club list's first entry is "Any of my clubs", and each start of the app puts the list back on it, as spec.md describes.
- On the left: Tower on, then the ready check with one line each for RaceNet, game telemetry, the game and the stage. Each line has a mark for fine, waiting or needs attention. The RaceNet line carries Sign out, and it draws the account's name larger, bolder and in the full text colour, so the Driver sees at a glance which account is signed in. The telemetry line shows the port and the control that removes the entries from the game's config.
- Under the ready check: the browser source address with Copy, and a short browser-source setup hint (1920 by 1080, transparent, recovers by itself if Streamlabs or OBS starts before WRC rival tower). Where the plugin's hint says "tick Show test tower under Tower", the app's says "turn on Show test tower", because the switch is on this tab.
- On the right: a live picture of the tower as the browser source shows it, with a subtle "Nothing showing" placeholder while hidden, and Show test tower under it. The picture is a close-up: the tower fills its 4 by 3 frame, in the frame's corner that matches the tower's corner of the page, wherever the tower sits and whatever its size. The whole 1920 by 1080 page in a frame that small draws the tower too small to read.

### Appearance

The controls on the left in five groups. What the tower shows comes first: Rivals, with Rivals per side and Tower order, then After the finish, with Result hold, Always show, Rally standings and Standings rows. How it looks follows: Place and size, Colours, and Text sizes. The live picture of the tower sits on the right and changes as the controls move. The picture does not play the test tower through. It shows one step of it and stays there until the Driver chooses another with the buttons straight under the picture: Start, which is the stage before the first split, Split 1, Split 2, Split 3, Finish, and Rally standings. The names are short so that the row and Reset appearance fit on one line at the window's opening size. It opens on Split 2, which has every rival on it. Rally standings shows the board whether or not Rally standings is switched on, so the Driver can look at it first. The choice is not saved.

The picture follows every setting on this tab but Result hold and Always show, which change nothing a single step shows. A change shows at once on the step that is up. When that step cannot show the change, the picture goes to one that can, and the buttons follow: to Rally standings when Rally standings is switched on or Standings rows changes, back to the stage step last up when Rally standings is switched off or when Rivals per side or Tower order changes during the standings, and to Split 2 when Tower order changes on Start, where both orders look the same. Reset appearance is under the picture, at the right end of the row with those buttons, and it resets the three groups about the look only.

The live picture replaces a preview window. The app has none. On Appearance, it shows a local-only test preview that never goes out to Streamlabs, so editing the look never puts a test tower on stream. The controls keep a fixed width of 360 and the picture takes the rest of the tab, so a bigger window is all picture.

This picture shows the tower at the size it has on stream. It draws one pixel of the 1920 by 1080 page on one pixel of the screen, whatever Windows' display scale is, and never larger. It keeps the tower's real distance from the page's edges, so Corner, Distance from edges and Size all show as they will on stream. The tower at 100% is 580 by about 400 of those pixels, and the window opens at 1080 by 720 so that fits. In a frame too small for actual size, such as a small window, a tower set well above 100%, or the rally standings, which are 690 tall, the picture draws as large as fits and is never cut off. A tower set smaller than 100% is then framed as if it were at 100%, so Size still shows. The line under the picture says which it is: "Actual size. One pixel here is one pixel of a 1920 by 1080 stream." or "Shown at 58% of its size on stream. Make the window bigger to see it at actual size." with the percent it drew at.

On the Dashboard the picture gets no wider than the height above Show test tower allows, so a wide, low window never pushes that card out of sight. Both live pictures use the app's own `app-preview` WebView2 profile folder.

### More

- Time Trial: Time Trial tower, and a note that ends by pointing to the Dashboard for the surface and the rivals, and says the Dashboard asks for them only while Time Trial tower is on.
- Advanced: the web server's port, Save RaceNet data with Open folder, Save telemetry with Open folder, and Open log folder.
- About: the version with the commit it was built from, and the links the plugin's About section has.

### Settings

The app has every setting in spec.md's Settings table, with the same defaults and ranges, saved in the shared file. Two differences:

- There is no "Button to show or hide the tower". The Driver shows and hides the tower in the Streamlabs source list, or with Tower on.
- Save telemetry is new and only the app has it. See [Testing](#testing).

Each setting keeps its label and its help text from the plugin.

### Tray menu

The first line is the status row's headline with its coloured mark, and it cannot be clicked. Then Open, Tower on with a tick, and Exit.

Settled in [What the app's window and tray menu look like](https://github.com/soend/wrc-rival-overlay/issues/28) and [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42).

## Texts

- The app is called "WRC rival tower" in its window title, tray and exit question, the name the plugin has in SimHub. Where the plugin has to tell the two apart it says "the WRC rival tower app".
- A text both hosts show has one wording that names the tower, not the host.
- While the game is on a stage, the status row's second line is the plugin's existing status line, so those texts stay one copy.
- Port numbers in the texts below are the ports in use.

### The status row

| When | Headline | Second line | Button |
| --- | --- | --- | --- |
| Following a stage with rivals | Showing the tower | the plugin's line, such as "Club 02, Rally Scandia, SS2. Rivals: Rival01, Rival02." | |
| Following a stage, picking rivals | Picking rivals | the plugin's line | |
| More than one club fits | More than one club fits this stage | the plugin's line | |
| No open rally on this route | No matching club rally | the plugin's line | |
| Stage ended early (retired) | Run ended early | the plugin's line | |
| On a stage, no rivals | No rivals on this stage | the plugin's line, which says why | |
| RaceNet fails | RaceNet error | the plugin's line with the error | |
| Test tower showing | Showing the test tower | A made-up stage plays on the browser source. | |
| Tower on is off | The tower is switched off | Tick Tower on to show it again. | |
| Game not running | Waiting for the game | Start EA Sports WRC. | |
| Game running, no stage | Waiting for a stage | The tower appears when a club rally stage or a Time Trial starts. | |
| Telemetry entries missing | Telemetry is not switched on | The game does not send its stage data to the app yet. One click adds it to the game's config. | Switch telemetry on |
| Entries added after the game started | Restart the game to switch telemetry on | The game reads its config only when it starts. | |
| Telemetry port taken | Another program uses port 20888 | One click moves the app's telemetry to a free port. | Move to a free port |
| Telemetry folder missing | Start the game once | The game makes its telemetry folder on its first start. Then come back here. | |
| `config.json` unreadable | The game's telemetry config is damaged | The app changed nothing. Fix or delete config.json in the game's telemetry folder. | |
| Never signed in | Not signed in | Sign in with your EA account to see your rivals. | Sign in to RaceNet |
| Sign-in ran out | Sign in again | the reason, as the plugin gives it | Sign in to RaceNet |
| Checking sign-in at start | Checking RaceNet sign-in | Checking the sign-in with RaceNet. | |
| Silent renewal under way | Renewing RaceNet sign-in | The RaceNet sign-in ran out. Renewing it out of sight. | |
| Sign-in window open | Signing in to RaceNet | Sign in with your EA account in the window that opened. | |
| Web port taken | Another program is serving on port 8889 | If SimHub is running, update the WRC rival tower plugin there or switch it off. The app starts by itself when the port is free. | |

When several apply, the row shows the first of: web port taken, sign-in (needs action or busy), telemetry, Tower on is off, test tower showing, game, stage. A retrying background renewal while signed in shows only on the ready check and does not block the status row. The ready check shows every line whatever the row shows.

### Ready check lines

| Line | Texts |
| --- | --- |
| RaceNet | Signed in as *name* · Signed in · Not signed in · Sign in again · Checking the sign-in · Renewing the sign-in · Signing in · Signed in, retrying renewal |
| Game telemetry | Switched on, port 20888 · Not switched on · Restart the game to switch it on · Port 20888 is used by another program · Start the game once · Config file is damaged |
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
- Browser-source setup hint in `SettingsControl.xaml`: says "before WRC rival tower" instead of "before SimHub".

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

Settled in [What the two hosts say in their texts](https://github.com/soend/wrc-rival-overlay/issues/37) and [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42).

## Changes to the plugin

- The shared non-UI code moves into the `.NET Standard 2.0` Host library. The plugin's zip gains `WrcRivalOverlay.Host.dll` and its `.pdb`.
- It stands down while the app runs and takes the tower back when the app is gone, as [Sharing one PC with the plugin](#sharing-one-pc-with-the-plugin) describes: closing `TowerPreview`, cancelling any open `SignInWindow` or silent renewal, flushing dirty settings and saving the token before closing the HTTP port, and unconditionally reloading `settings.json` and `signin.dat` when taking charge again.
- It saves its settings in the shared `settings.json` with unknown keys preserved and atomic writes, and fills that file once from SimHub's copy.
- While it stands down, its screen shows the notice, its settings, sign-in and test tower are greyed out, and the SimHub action that toggles the tower does nothing. Only the host in charge writes the settings file.
- The texts both hosts share change as listed under [Texts](#texts).
- The wiki's guides follow: the zip's new name, eight files to copy, and the new stream notice.

## Build, release, update

- One tag builds both hosts from the same commit, such as `v1.3.0`. The tag goes into the app as its release version, as it does into the plugin.
- The release workflow builds the app next to the plugin and attaches two zips to the GitHub release:
  - `WrcRivalOverlay-Plugin-v1.3.0.zip`, which replaces `WrcRivalTower-v1.3.0.zip` and holds eight files
  - `WrcRivalOverlay-Standalone-v1.3.0.zip`, which holds one file, `WrcRivalOverlay.exe`
- The test job on Linux also builds the app's project, so a pull request that breaks the app's build fails.
- `tools/install-from-source.ps1` stays a plugin tool and copies the two new Host files too. There is no build script for the app.
- The exe lives wherever the Driver puts it, with a shortcut made by hand. To update: exit the app and replace the exe with the new one. Settings, sign-in and logs are in `%LOCALAPPDATA%\WrcRivalOverlay`, so replacing the exe loses nothing.
- The app runs the update check spec.md describes, from the shared code: when it starts and every 12 hours after that. A newer release shows the banner on the Dashboard and raises one Windows notification. Both hosts share `update-notified.txt`, so one release notifies once. Nothing downloads or installs by itself. A build without a release version never asks.
- The README introduces both hosts and links to the wiki, which holds the guides for each.

Settled in [How the app is built and gets onto the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/39) and [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42).

## Testing

### Saving telemetry

With Save telemetry on, the app writes one text file per run of the app under `%LOCALAPPDATA%\WrcRivalOverlay\telemetry-saves`. Line 1 is `# rivaltower v1` so future structure changes do not break old fixtures. Each following line is one packet: the time since the app started in milliseconds, then the packet's bytes as hex. Packets hold no names or ids, so a capture needs no anonymizing. The replay host and the tests read these files (plain text and `.gz`), so new fixtures no longer need SimHub.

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

- the window and its three tabs, in Windows' light and dark setting, and the title bar's switch between the two
- the live picture of the tower on Dashboard and the actual-size local preview on Appearance
- minimise to the tray, the one-time notification, notification click handling and the tray menu
- the exit question (from X and from the tray, without WebView2 overlapping it)
- sign-in and sign-out
- Switch telemetry on, and removing it again
- starting a second copy of the app (both while open and while minimised in the tray)
- whether Windows Firewall asks about the two local ports
- the game's program name, expected to be `WRC.exe`

The hand-over checklist, with SimHub running:

- start the app in the middle of a stage
- close the app in the middle of a stage
- end the app in Task Manager
- sign in or renew in one host, then hand over to the other on the shared `browser` profile (including with the plugin's Preview window open when the app starts)
- check that the settings SimHub saved carried over into the shared file

The app counts as right for use on stream when the four captured drives pass and both checklists are done.

Settled in [How the app and the plugin's changes are shown to be right](https://github.com/soend/wrc-rival-overlay/issues/38) and [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42).

## Order of work

1. Move the shared non-UI code into the `.NET Standard 2.0` Host library with no behaviour change. Every existing test passes unchanged (referencing Host directly), and the plugin is driven once on the gaming PC before anything is built on top.
2. The shared settings file, standing down and taking the tower back, in the plugin.
3. Run a minimal Windows probe on the gaming PC with WPF UI 4.3.0, `WPF-UI.Tray`, Mica, light/dark switching, embedded `WebView2` and notification click handling.
4. Build the app.

## Not in this version

- Dropping the plugin.
- Public release work for the app: the SmartScreen warning, code signing, an installer, automatic updating, winget and the README's install steps.
- A hotkey, a wheel-button binding or a web address to show and hide the tower.
- Anything outside Windows.

## Where the decisions came from

The map of this effort is [Map: a spec for the app that serves the tower without SimHub](https://github.com/soend/wrc-rival-overlay/issues/20), refined before the build in [Review findings on the app spec and map](https://github.com/soend/wrc-rival-overlay/issues/42). Two investigations informed the runtime decision without becoming part of the design: [What writing the app in Rust would cost](https://github.com/soend/wrc-rival-overlay/issues/31) with [What the plugin and a Rust core would pass to each other](https://github.com/soend/wrc-rival-overlay/issues/34) and [Load a Rust library inside SimHub on the gaming PC](https://github.com/soend/wrc-rival-overlay/issues/35), and [Which UI framework and .NET version give the app a current Windows look](https://github.com/soend/wrc-rival-overlay/issues/22).
