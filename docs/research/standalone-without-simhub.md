# Serving the tower without SimHub

Researched on 2026-12-06. The question was what it would take to ship a standalone Windows program that serves the tower, so a streamer does not need SimHub. Nothing here is built or decided. The first half is the inventory of this repo and the work it implies. The second half, from "Outside facts" on, holds the facts from outside the repo with their sources.

## Short answer

It is a moderate job, and most of it is a new shell around code that already exists.

- The rally logic, the web server and the sign-in already run without SimHub. The replay host proves it: it serves the same tower from a plain .NET 10 console program.
- SimHub's API appears in two files. `RivalTowerPlugin.cs` is 122 lines, and `SettingsControl.xaml` uses SimHub's section, button and binding widgets.
- The game can send its telemetry straight to our own UDP port. It needs a structure file of ours in its telemetry folder and an entry in its `config.json`, and it sends to several ports at once, so SimHub and other tools keep working. Three open-source tools already do exactly this.
- The format is frozen in effect. EA ended development on 2025-04-30 and the last patch is 2.3.1.
- The real costs are outside the rally code. A downloaded exe meets the SmartScreen warning that a plugin DLL never does. The wheel-button binding that SimHub gives for free has to be rebuilt. Writing to the game's `config.json` next to other tools needs care.

Before any of it is built, about an hour of checks on the gaming PC would settle the unknowns. They are listed at the end.

## What SimHub does for the plugin today

| Job | Where it shows in the code | Without SimHub |
| --- | --- | --- |
| Decodes the game's UDP packets | `Logic/TelemetryReader.cs` reads ten channels from `DataCorePlugin.GameRawData.SessionUpdate` and the id of `SessionStart` | Our own UDP listener and decoder. See work item 1. |
| Switches the game's telemetry on | Nothing in the code. The README sends the user to SimHub's Game config screen. | The app writes its own structure file and `config.json` entry. See work item 2. |
| Runs the plugin and keeps it alive | `IPlugin`, `IDataPlugin` in `RivalTowerPlugin.cs` | An exe with a tray icon, optionally started with Windows |
| Hosts the settings screen | `IWPFSettingsV2`, and `SHSection`, `SHButtonPrimary`, `SHButtonSecondary` in `SettingsControl.xaml` | A window of our own with our own styles |
| Saves settings | `ReadCommonSettings`, `SaveCommonSettings` | A JSON file in `%LOCALAPPDATA%\WrcRivalOverlay`. `PluginSettings` is already a Json.NET class. |
| Binds a wheel button or key to show and hide the tower | `AddAction` and the `ControlsEditor` widget | A global hotkey, an HTTP endpoint, and later a DirectInput reader. See work item 5. |
| Writes the log | `SimHub.Logging.Current.Info` | A log file of our own in the data folder |
| Supplies WebView2 for the sign-in window | Two DLLs in `lib/simhub`, pinned to SimHub 9.13.8 by hash | The `Microsoft.Web.WebView2` NuGet package |
| Records drives for test fixtures | `.shreplay` files, trimmed to `samples.csv.gz` | A recorder of our own that writes the same CSV columns |
| Shows whether the game is sending data | SimHub's "Waiting for data" line | A line on our own status screen |

## What already runs without SimHub

- `WrcRivalOverlay.Core` and `WrcRivalOverlay.Web` are netstandard2.0 with no SimHub or Windows code. They hold the RaceNet client, stage identification, rivals, gaps, the page and the server.
- `src/WrcRivalOverlay.Plugin/Logic` is 2,497 lines that the tests compile on Linux without SimHub's DLLs. It holds `OverlayHost`, the sign-in session, token renewal and storage, settings, the status line and the update check. Only `TelemetryReader.cs` (95 lines) and `UpdateRate.cs` (40 lines) are shaped around SimHub.
- The rest of the plugin project is 1,681 lines of WPF, WebView2 and tray-notification code: the settings screen, the sign-in window, the preview window. It uses Windows APIs, not SimHub's, apart from the two files named above. It does assume SimHub's main window and dispatcher in a few places, for example to put the sign-in window over SimHub and to bring SimHub forward when a notification is clicked.
- `OverlayHost` takes telemetry through one call, `Push(TelemetrySample)`. A new source of samples plugs in there with no change to the tower.
- The sign-in token, the splits cache and the saved RaceNet data already live in `%LOCALAPPDATA%\WrcRivalOverlay`, not in SimHub's folder. A standalone app run by the same Windows user would pick up the existing sign-in.

## The work

Sizes are rough and relative to the existing code.

1. **Telemetry reader, small.** A UDP socket on `127.0.0.1` and a decoder that turns a datagram into a `TelemetrySample`. With a structure of just the ten channels the update packet is 31 bytes, little endian, fields in the order our structure file lists them. A second packet, `session_start` carrying `packet_uid`, replaces `SessionStart.header.packet_uid`. The core already treats a falling stage clock as a start, so that packet is a refinement. The decoder can be tested on Linux with byte arrays. Around 150 lines plus tests.
2. **Game setup, medium.** Find `Documents\My Games\WRC\telemetry`, write our structure file to `udp\`, and add our entries to `config.json` while leaving every other entry alone. Check on every start, since a game patch can regenerate the file. The game reads the config only when it starts, so the app has to say "restart the game" after it changes anything. It also has to handle the folder not existing yet and Documents being redirected to OneDrive. Around 200 lines plus tests. This is the part with the most unknowns.
3. **App shell, medium.** An entry point, a single-instance check, a tray icon with Open and Exit, a window for the settings screen, a settings file, a log file, and an option to start with Windows. The token lapses when nothing renews it for a day, as it does today when SimHub stays closed, so starting with Windows matters more than it looks. Around 300 to 400 lines.
4. **Settings screen, small to medium.** Replace the SimHub widgets in the 409-line XAML with plain WPF styles. The 471-line code-behind stays as it is apart from the binding editor.
5. **Showing and hiding the tower.** Three steps, in order of cost. A `/toggle` address on the existing web server is a few lines and serves stream decks and scripts. A global hotkey through `RegisterHotKey` is about 100 lines plus a "press a key" capture. A wheel or button-box button needs DirectInput in background mode through a library such as Vortice.DirectInput, plus a "press the button" capture, and is the largest of the three. `Windows.Gaming.Input` does not work for this, since it only delivers input to the focused app.
6. **WebView2 from NuGet, small.** The app ships its own copies, so the hash table in `lib/simhub/README.md` and the "SimHub is newer than the plugin expects" failure do not apply to it.
7. **Wording, small.** Several texts name SimHub: the on-stream notice "Pin your club in SimHub.", the sign-in notification, a few status and error lines, and the tests that assert them. They need per-host wording.
8. **Release, small.** The workflow builds and zips the exe. For the app alone, the step that extracts SimHub's DLLs from its installer goes away. The update check already looks at GitHub releases and works unchanged.
9. **README, medium.** Install becomes "download, unzip, run", and "Set up EA Sports WRC in SimHub" becomes "restart the game once". The price is a new section on the SmartScreen warning, and a new set of highlighted screenshots.
10. **Recorder, small.** A setting that writes received samples in the `samples.csv` column layout the replay host already reads, so new fixtures do not need SimHub either.

Items 1 to 4 plus the `/toggle` address and the hotkey make a first version that can be driven. I would not start item 2 before the gaming-PC checks.

## Decisions

**Replace the plugin or ship both.** I would ship both from one code base at first. Sim racers who already run SimHub for a dashboard gain nothing from one more tray program, and the plugin keeps working for them. The cost is two shells and two install paths in the README. The clean way to share code is to move `Plugin/Logic` and the WPF windows into one library that both the plugin and the app reference. Dropping the plugin later is then a deletion. One point in the standalone's favour: SimHub's download page now names Windows 11 as its minimum and calls Windows 10 untested.

**Runtime.** Stay on .NET Framework 4.8 for the app. It is in the box on Windows 10 from 1903 and on Windows 11, so the download is about 1 MB and nothing else is installed. The WPF code is already net48 and already builds on Linux. A self-contained .NET 10 build measured 132 MB, or 62 MB compressed, because WPF cannot be trimmed. The framework-dependent kind needs a 60 MB runtime install that a non-developer can get wrong. Sharing the windows with the plugin forces net48 in any case, as long as the plugin exists.

**Signing.** Start unsigned and say so in the README. An unsigned exe shows "Windows protected your PC" on every new release, and the user clicks More info, then Run anyway. Signing does not remove the warning at once either, since reputation builds over hundreds of installs. Azure's signing service is closed to individuals outside the US and Canada. SignPath Foundation signs open-source projects for free but wants an existing release first, so an unsigned first release is the path to it anyway. Certum's 69 EUR open-source certificate is the fallback.

**Port.** Use a port of our own for telemetry, never SimHub's. Windows gives one unicast datagram to one socket only, so two programs on one port steal packets from each other.

## Risks

- Another tool may rewrite `config.json` wholesale and drop our entry. The app re-checks at start and says so. Whether SimHub's own fix merges or rewrites is unconfirmed.
- The game's guide calls a boolean a "single bit" while working decoders read one byte. One captured packet settles it.
- A forum thread reports that some of the 1.8.0 channels broke telemetry when added to a custom structure. The thread could not be read from here. SimHub delivers those channels today, so they work in some structure.
- Global hotkeys and background wheel reads are documented to work, but nobody has tried them here with this game in focus.
- A new exe that opens a UDP and an HTTP port on `127.0.0.1` may or may not raise a Windows Firewall prompt. Microsoft's docs do not say.
- RaceNet's unofficial API stays the larger long-term risk, and going standalone does not change it.

---

# Outside facts

How to read this half. Every claim has its source next to it. "Mirror" means a copy of a file the game writes, found in a community GitHub repo, because EA does not publish those files on the web. "Measured here" means it was run on the dev machine on the day above. "Unconfirmed" means no primary source was reachable, and the last section lists what only the gaming PC can settle.

Two source problems to know about. EA's forum (`forums.ea.com`) sits behind a Cloudflare check that blocks scripted reads, so forum threads other than the one archived guide could not be read. EA also removed its 1.x patch notes from `ea.com`, so those come from the Wayback Machine and from the game's Steam announcements.

## 1. EA Sports WRC UDP telemetry format

The owning source is EA's "UDP Telemetry Guide (v1.3)", a PDF attached to a Codemasters staff post dated 2023-11-07 on EA's forum: [archived post](http://web.archive.org/web/20260326071422/https://forums.ea.com/discussions/wrc-general-discussion-en/ea-sports%E2%84%A2-wrc---how-to-use-user-datagram-protocol-udp-on-pc/8365068), [PDF](https://forums.ea.com/t5/s/tghpe58374/attachments/tghpe58374/wrc-general-discussion-en/2667/1/EA%20SPORTS%20WRC%20-%20UDP%20Telemetry%20Guide%20(v1.3).pdf). The game writes the same text to `telemetry\readme\readme.txt` ([mirror in vazhure/vAzhureRacingHub](https://github.com/vazhure/vAzhureRacingHub/blob/HEAD/Codemasters/WRC2023/telemetry/readme/readme.txt)). The guide is three years old and predates every channel the tower uses except `packet_uid` and `stage_current_time`, so the game files below matter more than the guide for channel facts.

Three mirrors of the game's files were used:

| Mirror | Mirrored on | What it has |
| --- | --- | --- |
| [vazhure/vAzhureRacingHub, `Codemasters/WRC2023/telemetry/`](https://github.com/vazhure/vAzhureRacingHub/tree/HEAD/Codemasters/WRC2023/telemetry) | 2024-04-24 | Whole folder, 66 channels, before game 1.8.0 |
| [laczbali/ag-board, `docs/config/`](https://github.com/laczbali/ag-board/tree/HEAD/docs/config) | 2024-08-04 | Whole folder, 77 channels, after game 1.8.0 |
| [strawhatboy/ztmz_pacenote, `WRC_ids.json`](https://github.com/strawhatboy/ztmz_pacenote/blob/HEAD/src/ZTMZ.PacenoteTool.Codemasters/WRC_ids.json) | 2025-03-26 | `ids.json` only, after the last content pack |

No mirror of `channels.json` or `readme/udp/wrc.json` newer than August 2024 turned up. EA's 2.x patch notes mention no telemetry change (see "Version history"), so the August 2024 files are probably current, but that is an inference.

### Folder layout

From the guide:

- `config.json` assigns a structure, an endpoint and a rate to each packet. The game generates it on first run.
- `readme\channels.json`, `readme\packets.json`, `readme\ids.json`, `readme\udp\wrc.json` and `readme\udp\wrc_experimental.json` are reference files. "These files are generated every time the application is started, and are read-only." The game does not read them back.
- `udp\<structure_id>.json` holds the structures the game loads. `udp\custom1.json` ships as an editable copy of the default. "Any number of custom packet structures can be dropped into the udp/ folder, as supplied by third parties or custom created by end users."
- `log.txt` holds status and errors. A healthy one reads `Loaded Telemetry Config.` / `Parsing file 'custom1.json'` / `Loaded upd packet structure 'custom1'` ([mirror](https://github.com/vazhure/vAzhureRacingHub/blob/HEAD/Codemasters/WRC2023/telemetry/log.txt)).

### `config.json`

The file as the game generates it, from the [ag-board mirror](https://github.com/laczbali/ag-board/blob/HEAD/docs/config/config.json) (identical in the vAzhureRacingHub mirror and in a [config a user attached to SimHub issue 1460](https://github.com/SHWotever/SimHub/issues/1460)), shortened to two of its seven entries:

```json
{
    "schema": 2,
    "udp": {
        "packets": [
            {
                "structure": "wrc",
                "packet": "session_update",
                "ip": "127.0.0.1",
                "port": 20777,
                "frequencyHz": -1,
                "bEnabled": false
            },
            {
                "structure": "wrc_experimental",
                "packet": "session_start",
                "ip": "127.0.0.1",
                "port": 20778,
                "frequencyHz": 0,
                "bEnabled": false
            }
        ]
    },
    "lcd": { "bDisplayGears": true },
    "dBox": { "bEnabled": true }
}
```

Fields per entry, from the guide:

| Field | Meaning |
| --- | --- |
| `structure` | Structure id, either built in (`wrc`, `wrc_experimental`) or a file in `udp\` |
| `packet` | Packet id: `session_start`, `session_update`, `session_end`, `session_pause`, `session_resume` |
| `ip` | "The ip4 or ip6 target end-point receiving the UDP packet" |
| `port` | Target port |
| `frequencyHz` | "-1 (no limit) / 0 (Disabled, no packets sent) / 1+ (Frequency Limit in Hz)". With -1 the game sends one update per rendered frame. |
| `bEnabled` | On or off |

Three places where the guide and the real file disagree. The guide names the flag `udp:packets:enabled`, the file says `bEnabled`. The guide puts the schema version under `versions:schema`, the file has a top-level `"schema": 2`. The shipped defaults give `session_start` and friends `"frequencyHz": 0`, which by the guide's wording would mean "Disabled", yet community configs enable those one-shot packets with 0 ([example](https://github.com/laczbali/ag-board/blob/HEAD/gameconfig/config.json)). Follow the file, and treat the meaning of 0 on one-shot packets as something to check.

Several entries can be active at once on different ports. The guide says so: "Each end-point can be targeted with a specific IP/port, and enabled or delayed independently." SimHub's author relies on it: "WRC allows multiple packets definitions and multiple sending ports, due to this it's not required to forward data" ([SimHub wiki](https://github.com/SHWotever/SimHub/wiki/Sharing-UDP-data-with-other-applications)). A mirrored config from a third tool shows the stock entries plus five of its own on port 26666 in one file ([HITAPEX mirror](https://github.com/bwj1348/HITAPEX/blob/HEAD/Assets/TelemetryConfigs/eawrc/config.json)).

The guide also advises a separate port for the one-shot packets: "To avoid socket buffer limits causing dropped/lost packets, we recommend assigning `<scope_id>_start`, `<scope_id>_end`, `<scope_id>_pause`, and `<scope_id>_resume` (which receive data infrequently) a different port than `<scope_id>_update`".

### Structure files

A structure file names the channels of each packet, in wire order. The default is `wrc`. As mirrored in [August 2024](https://github.com/laczbali/ag-board/blob/HEAD/docs/config/udp/wrc.json) it has an empty header and one packet:

```json
{
	"versions": { "schema": 1, "data": 3 },
	"id": "wrc",
	"header": { "channels": [] },
	"packets": [
		{
			"id": "session_update",
			"channels": [ "packet_uid", "game_total_time", "...", "stage_current_time", "stage_current_distance", "stage_length" ]
		}
	]
}
```

So `wrc` defines only `session_update`, 59 channels. It has no start, pause, resume or end packet. `wrc_experimental` defines all five packets and a header of `packet_4cc`, `packet_uid`, `game_total_time`, `game_frame_count` ([mirror](https://github.com/laczbali/ag-board/blob/HEAD/docs/config/udp/wrc_experimental.json)). The guide describes it as "the same data as the wrc packet structure in a format that reduces packet sizes by only sending data that changes".

Rules for a custom file, from the guide:

- `id` should equal the file name without its extension.
- `header.channels` lists channels "to include with (and prefix) every packet".
- `packets[].id` is one of the five packet ids, and `packets[].channels` is "the list of channel IDs in order of serialisation" and is "fully customisable by the end user".
- To start from the default, copy `readme\udp\wrc.json` into `udp\`, rename it, and change `id` to match.

The five packet ids and their four-character codes, from [`packets.json`](https://github.com/laczbali/ag-board/blob/HEAD/docs/config/packets.json): `session_start` SESS, `session_update` SESU, `session_end` SESE, `session_pause` SESP, `session_resume` SESR. The guide says the game has one scope, "Session", "which covers driving through a rally stage".

### Wire encoding

- Byte order is little endian and there is no padding or framing: "All data values are encoded using Little Endian format and packed in order of ID supplied in the packet structure" (guide).
- A datagram is the header channels followed by the packet's channels. Nothing else is added. The structure file fully decides the layout, so a reader must decode with the same channel list the game was given.
- There is no built-in header. `packet_uid` and `packet_4cc` are ordinary channels that appear only where the structure lists them. `packet_4cc` is type `fourcc`, described as "An automatic channel that exports the packet's 4CC code. This allows the use of packet headers to receive UDP on a single socket". `packet_uid` is `uint64`, "A rolling unique identifier for the current packet. Can be used to order and drop received packets." Both from [`channels.json`](https://github.com/laczbali/ag-board/blob/HEAD/docs/config/channels.json). The guide's `packets.json` section says the fourCC is "sent in the telemetry channel packet_uid", which contradicts the channel list. The channel list is the later file, so trust it.
- Types, from the guide: `boolean`, `uint8`, `int8`, `uint16`, `int16`, `uint32`, `int32`, `uint64`, `int64`, `float32`, `float64`, `fourcc` ("4 character string identifier (not null terminated)").
- The guide calls `boolean` a "single bit". Working decoders read it as one byte ([ztmz_pacenote marshals it as `UnmanagedType.U1` with the comment "bool: 1 bytes"](https://github.com/strawhatboy/ztmz_pacenote/blob/HEAD/src/ZTMZ.PacenoteTool.Codemasters/WRCDataStructure.cs)). One byte is the working assumption. It is unconfirmed by EA.

### The ten channels the tower uses

Types, units and descriptions are from the August 2024 [`channels.json` mirror](https://github.com/laczbali/ag-board/blob/HEAD/docs/config/channels.json) (`"versions": {"schema": 1, "data": 2}`, 77 channels). "In default" means in the `wrc` structure's `session_update`, per the [mirrored `wrc.json`](https://github.com/laczbali/ag-board/blob/HEAD/docs/config/udp/wrc.json).

| Channel | Type | Unit | In default `wrc` | Game's description |
| --- | --- | --- | --- | --- |
| `packet_uid` | uint64 | count | yes | Rolling unique identifier for the current packet |
| `game_mode` | uint8 | none | no | "Game mode unique identifier. See ids.json 'game_mode'" |
| `stage_shakedown` | boolean | none | no | "Is in a shakedown event." |
| `route_id` | uint16 | uid | no | "Route unique identifier. See ids.json 'routes'." |
| `vehicle_class_id` | uint16 | uid | no | "Vehicle class unique identifier. See ids.json 'vehicle_classes'." |
| `stage_current_time` | float32 | second | yes | "Time spent on current stage." |
| `stage_progress` | float32 | none | no | "Percentage of stage progress 0 to 1 (during race). Value is unspecified before start line and after finish line." |
| `stage_previous_split_time` | float32 | second | no | "Split time of previous sector. Value unspecified if no sector completed." |
| `stage_result_status` | uint8 | none | no | "Unique identifier for stage result status (not finished, finished, disqualified etc.). See ids.json 'stage_result_status'" |
| `stage_result_time` | float32 | second | no | "Result time. Has a small delay to update after crossing finish line, but guaranteed correct by the time the race telemetry session has ended. Does not take into account retirement or disqualification." |

Eight of the ten are missing from the default structure, so a standalone app needs its own structure file in `udp\` and its own entries in `config.json`. That is what every tool below does.

A structure holding just these ten channels makes a 31-byte `session_update` (8+1+1+2+2+4+4+4+1+4), assuming a one-byte boolean. This is my arithmetic, not a measured packet.

Times are float32 seconds. A float32 holds about seven significant digits, so millisecond precision holds up to roughly 16,000 seconds. The spec already records that split times arrive "exact to the millisecond" through SimHub, and SimHub reads the same wire values.

### Id tables

`readme\ids.json` ships all of them. Top-level keys in the [August 2024 mirror](https://github.com/laczbali/ag-board/blob/HEAD/docs/config/ids.json): `versions`, `vehicles`, `vehicle_classes`, `vehicle_manufacturers`, `locations`, `routes`, `vehicle_tyre_state`, `game_mode`, `stage_result_status`. So route and vehicle class tables do ship with the game, with names.

`game_mode`, identical in the August 2024 and [March 2025](https://github.com/strawhatboy/ztmz_pacenote/blob/HEAD/src/ZTMZ.PacenoteTool.Codemasters/WRC_ids.json) mirrors:

| id | name |
| --- | --- |
| 0 | `time_trial` |
| 1 | `quick_play_multiplayer` |
| 2 | `quick_play_solo` |
| 3 | `esports` |
| 4 | `career` |
| 5 | `test_drive` |
| 6 | `moments` |
| 7 | `clubs` |
| 8 | `championship` |
| 9 | `rally_school` |

`stage_result_status`, also identical in both:

| id | name |
| --- | --- |
| 0 | `not_finished` |
| 1 | `finished` |
| 2 | `timed_out_stage` |
| 3 | `terminally_damaged` |
| 4 | `retired` |
| 5 | `disqualified` |
| 6 | `unknown` |

These match the values `docs/spec.md` already uses (7 clubs, 0 Time Trial, 1 finished, 3, 4, 5 terminal). Value 2, `timed_out_stage`, is not handled in the spec's list.

The March 2025 mirror has `"versions": {"schema": 1, "data": {"build": 2, "major": 3, "minor": 1}}`, which lines up with game version 2.3.1, and holds 264 routes, 20 vehicle classes, 103 vehicles and 20 locations. The mirrored `ids.json` files are UTF-16 little endian with a byte order mark, while the other JSON files are UTF-8. A reader of `ids.json` has to handle that. The tower does not need `ids.json` at run time, since RaceNet supplies names.

### When the game reads the config, and what updates do to it

- The game reads `config.json` at start only. The guide's steps are to edit the file with the game closed, then "Re-launch EA SPORTS WRC, which will reload the config.json file (and check log.txt for errors)". A standalone app that adds its entry while the game runs gets no data until the game restarts.
- A game patch can replace the file: "This file is generated once when the title is first loaded and then parsed on subsequent runs, unless patched (a new config will be generated aside a backup config)." So after a patch the app's entry may be gone, with the old file kept as a backup. The backup's file name is not stated. The app should check for its entry on every start, as SimHub does.
- A corrupt file is replaced by a fresh one after the user renames it: "Rename the file to config.backup.json and launch the title."
- The folder does not exist until the game has run once to its first interactive screen (guide, "Getting Started").
- Whether the game drops entries it does not recognise when it parses the file is unconfirmed. Coexisting tools in the wild suggest it leaves them.

### Version history, and whether the format is frozen

| Game version | Date | Telemetry change | Source |
| --- | --- | --- | --- |
| 1.2 | 2023-11-07 | "Added support for User Datagram Protocol (UDP) on PC." | [Steam announcement](https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/5288974951225455066) |
| 1.3.0 | 2023-11-15 | "Fixed an issue where End, Pause and Resume telemetry channels were being re-sent every frame." | [Steam announcement](https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/5322753221338835006) |
| 1.6.0 | 2024-03-11 | Added VehicleId, VehicleClassId, VehicleManufacturerId, LocationId, RouteId | [Steam announcement](https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/5679673637667489981), [archived ea.com notes](http://web.archive.org/web/20240409173626/https://www.ea.com/games/ea-sports-wrc/wrc/news/patch-160) |
| 1.7.0 | by 2024-04-09 | "Added new UDP telemetry field to identify when a player is currently in Shakedown - stage_shakedown" | [archived ea.com notes](http://web.archive.org/web/20240409183946/https://www.ea.com/games/ea-sports-wrc/wrc/news/patch-170) |
| 1.8.0 | about 2024-05-07 | Added `game_mode`, `stage_previous_split_time`, `stage_progress`, `stage_result_time`, `stage_result_time_penalty`, `stage_result_status`, `vehicle_cluster_abs`, four `vehicle_tyre_state_*`. Changed `stage_length` to the start-line to finish-line distance. | [archived ea.com notes, Italian edition](http://web.archive.org/web/20260617161944/https://www.ea.com/it-it/news/patch-180). Date from [SimHub 9.2.13](https://github.com/SHWotever/SimHub/releases/tag/9.2.13), "EA WRC, Adding new 1.8.0 fields". |
| 1.9.0 | 2024-07-17 | None listed | [Steam announcement](https://steamstore-a.akamaihd.net/news/externalpost/steam_community_announcements/5969041959961432230) |
| 2.1.0 to 2.3.1 | 2024-10-09 to 2025-03-21 | None listed | [2.1.0](https://www.ea.com/games/ea-sports-wrc/wrc-24/news/patch-210), [2.1.5](https://www.ea.com/games/ea-sports-wrc/wrc-24/news/patch-215), [2.1.6](https://www.ea.com/games/ea-sports-wrc/wrc-24/news/patch-216), [2.2.0](https://www.ea.com/games/ea-sports-wrc/wrc-24/news/patch-220), [2.3.1](https://www.ea.com/games/ea-sports-wrc/wrc-24/news/patch-231) |

The Steam items come from the app's announcement feed, `https://api.steampowered.com/ISteamNews/GetNewsForApp/v2/?appid=1849250`. The 2.0.0 notes were not reachable.

The tower needs game 1.8.0 or later, since six of its ten channels arrived there.

All changes so far added channels. None removed or retyped one. That fits EA's stated policy in the guide: "To retain backwards compatibility in future patches, we will add new packet structures on adding new data (e.g. wrc_<version>.json). Older structures will continue to work, unless stated otherwise." In practice EA added channels without a new structure file: `wrc.json` stayed at 59 channels through the August 2024 mirror.

Development has ended. EA's [development update of 2025-04-30](https://www.ea.com/games/ea-sports-wrc/wrc-24/news/wrc-development-update) says "we've reached the end of the road working on WRC", that the Hard Chargers pack "will be our last expansion", and that the game "will continue to be available for existing and new players". The newest patch notes on EA's news page are 2.3.1 from 2025-03-21. So the format is frozen in effect. EA has not said so in those words, and a maintenance patch (for anticheat, say) could still regenerate `config.json`.

One reported bug, unconfirmed because the thread is unreadable from here. A forum thread titled "Broken UDP telemetry fields in version 1.8.0" ([link](https://forums.ea.com/discussions/wrc-technical-issues-en/broken-udp-telemetry-fields-in-version-1-8-0/8405061)) reportedly says that adding some of the new 1.8.0 channels to a structure stopped telemetry. The plugin gets these channels through SimHub today, so they work in the current build, but the thread is worth reading in a browser.

## 2. What SimHub does to the telemetry folder

SimHub is closed source, so this rests on its author's wiki, release notes and issue replies.

- SimHub uses its own structure, not the default: "Simhub uses custom tailored packets definitions only appropriate for its own usage." It offers no UDP forwarding for this game for the same reason: "it's not required to forward data, but it's more appropriate to configure the game appropriately." Both from the [SimHub wiki page on sharing UDP data](https://github.com/SHWotever/SimHub/wiki/Sharing-UDP-data-with-other-applications). The author's advice for a second app is therefore a second entry on a second port, which is the design a standalone host would use.
- SimHub's default port for this game is 29888, per a user in [SimHub issue 1460](https://github.com/SHWotever/SimHub/issues/1460) ("I reset the UDP port in SimHub to the default value of 29888"), in a thread where the author replied without correcting it. The port is user-configurable in SimHub.
- SimHub checks the game config and offers to fix it. The wiki speaks of "Simhub tries to help you by configuring the game accordingly to it's expected port" and says SimHub "complains that the game configuration is not correct" when the config does not match.
- The name of SimHub's structure file, the exact entries it adds, and its send rate are unconfirmed. No public copy of a SimHub-written `config.json` turned up. The property paths the plugin reads (`SessionUpdate.<channel>`, `SessionStart.header.packet_uid`) suggest a structure with a header holding `packet_uid` and with at least start and update packets.
- Whether SimHub's fix merges or rewrites the file is unconfirmed. Two indirect signs point to merging. The author calls overwriting unacceptable in other tools: "An other software always overwrite the game configuration without asking ... this is definitely an unethical way of doing" (same wiki page). And SimHub documents coexistence as the supported route for this game. Neither is proof. Test it on the gaming PC with a foreign entry in place.
- SimHub support for the game's native UDP arrived in [9.1.9 on 2023-11-09](https://github.com/SHWotever/SimHub/releases/tag/9.1.9), and the 1.8.0 channels in [9.2.13 on 2024-05-07](https://github.com/SHWotever/SimHub/releases/tag/9.2.13).

Other tools merge their own entry, which shows the pattern is established:

- Simucube: "Tuner will automatically patch "Documents/My Games/WRC/telemetry/config.json" and add custom telemetry packet type for itself. It uses port 27878 by default." ([Simucube docs](https://docs.simucube.com/TunerSoftware/games/EA%20Sports%20WRC.html))
- ZTMZ Pacenote parses the file, looks for the entry whose `structure` is its own id, adds or updates only that entry, and writes its structure file to `udp\` ([source](https://github.com/strawhatboy/ztmz_pacenote/blob/HEAD/src/ZTMZ.PacenoteTool.Codemasters/WRCGamePrerequisiteChecker.cs)).

So a standalone app's entry on its own port can sit next to SimHub's, by the game's design and by SimHub's own guidance. The remaining risk is a tool that rewrites the whole file, which the app handles by re-checking its entry at start.

### SimHub's free and licensed update rates

SimHub's licence page lists as a licensed benefit: "Drive all your arduinos, displays and shakers to up to 60FPS instead of 10FPS" ([simhubdash.com/get-a-license](https://www.simhubdash.com/get-a-license/)). That sentence names output devices. Whether a plugin's `DataUpdate` is also called at 10 Hz without a licence is unconfirmed: the [plugin SDK wiki page](https://github.com/SHWotever/SimHub/wiki/Plugin-and-extensions-SDKs) does not state a rate, and `docs/spec.md` already lists it as a thing to check on the Driver's PC.

A standalone reader has no such cap. It sets its own rate with `frequencyHz`.

One more SimHub fact that bears on the decision: the [download page](https://www.simhubdash.com/download-2/) for 9.13.11 (2026-12-04) says "Windows 11 x64 minimum" and "Windows 10 is no longer supported by Microsoft. SimHub should still run, but this configuration is not tested and not guaranteed."

## 3. Two processes on one UDP port on Windows

Do not share a port. Microsoft's ["Using SO_REUSEADDR and SO_EXCLUSIVEADDRUSE"](https://learn.microsoft.com/en-us/windows/win32/winsock/using-so-reuseaddr-and-so-exclusiveaddruse) (page dated 2018, still the reference):

- "The SO_REUSEADDR socket option allows a socket to forcibly bind to a port in use by another socket."
- "Once the second socket has successfully bound, the behavior for all sockets bound to that port is indeterminate."
- "the second bind call will "hijack" the port and the application will be unable to determine which of the two sockets received specific packets sent to the "shared" port."
- "The exception to this non-deterministic behavior is multicast sockets. If two sockets are bound to the same interface and port and are members of the same multicast group, data will be delivered to both sockets".

So a unicast datagram to `127.0.0.1` reaches one of the two sockets, and which one is undefined. Windows does not copy it to both. On Windows Server 2003 and later a second bind also needs the first socket to have set `SO_REUSEADDR`, unless both run under the same user account (same page, "Enhanced socket security"). A plain bind to a port another process holds fails with `WSAEADDRINUSE`, which is the useful behaviour: the app can tell the user the port is taken.

The game makes port sharing unnecessary, since each `config.json` entry has its own port (section 1).

### Windows Firewall and a loopback listener

Microsoft's [firewall rules page](https://learn.microsoft.com/en-us/windows/security/operating-system-security/network-security/windows-firewall/rules) says the prompt appears "the first time the app is launched or tries to communicate in the network" when no allow rule exists, and that inbound traffic is blocked by default.

Microsoft's docs do not say whether a socket bound only to `127.0.0.1` triggers that prompt. No Microsoft page found states that loopback traffic is exempt from the firewall either. The general experience is that a loopback-only bind raises no prompt and loopback traffic passes, and the current plugin's `HttpListener` on `127.0.0.1:8889` is a working example on the Driver's PC. Treat it as unconfirmed for a new exe and check on the gaming PC. Binding to `127.0.0.1` and not `0.0.0.0` is the right call in any case, since the app has no reason to accept packets from the network.

## 4. Runtime and packaging

### .NET Framework 4.8

- It is in the box on Windows 10 from version 1903 and on Windows 11 21H2. Windows 11 22H2 and later ship 4.8.1, which is an in-place update that runs 4.8 apps ([.NET Framework versions and dependencies](https://learn.microsoft.com/en-us/dotnet/framework/install/versions-and-dependencies), check marks mean "installed by default").
- Support has no end date of its own. ".NET Framework 4.5.2 and later follows the lifecycle policy of the underlying Windows OS on which it is installed" and "Support for .NET 4.8 follows the Lifecycle Policy of the parent OS" ([.NET Framework lifecycle FAQ](https://learn.microsoft.com/en-us/lifecycle/faq/dotnet-framework)).
- The cost is the platform, which gets fixes but no new features, plus keeping the Core and Web projects on `netstandard2.0`, which they already are.
- Download size is the app's own files, with nothing to install on any supported Windows.

### .NET 10, self-contained single file, WPF

- .NET 10 is the current LTS, released 2025-11-11, supported until 2028-11-14. .NET 11 (STS) came out 2026-11-10 with the same end date ([.NET support policy](https://dotnet.microsoft.com/en-us/platform/support/policy/dotnet-core)).
- Trimming is not available for WPF. "almost no WPF apps are runnable after trimming, so trimming support for WPF is currently disabled in the .NET SDK", and Windows Forms is disabled for the same kind of reason ([known trimming incompatibilities](https://learn.microsoft.com/en-us/dotnet/core/deploying/trimming/incompatibilities), page dated 2023). Measured here with SDK 10.0.203: `PublishTrimmed=true` on a WPF project fails with `error NETSDK1168: WPF is not supported or recommended with trimming enabled`, and with Windows Forms referenced it fails with `NETSDK1175`. So the fact still holds in late 2026.
- Single file bundles managed DLLs only by default. "the native binaries of the core runtime itself are separate files. To embed those files for extraction and get one output file, set the property IncludeNativeLibrariesForSelfExtract to true." Compression is `EnableCompressionInSingleFile`, at the cost of "startup latency" and memory ([single-file deployment](https://learn.microsoft.com/en-us/dotnet/core/deploying/single-file/overview)).
- Real size, measured here. A minimal WPF app with a `WebView2` control, a UDP socket, an `HttpListener` and a DPAPI call, published from Linux with `EnableWindowsTargeting` for `win-x64` on .NET 10.0.15:

| Publish mode | Exe size |
| --- | --- |
| Self-contained, single file, native libraries embedded, WPF only | 131.8 MB |
| The same with `EnableCompressionInSingleFile` | 61.8 MB |
| Self-contained single file, WPF plus Windows Forms (for `NotifyIcon`) | 155.8 MB |
| The same with compression | 69.7 MB |
| Framework-dependent single file | 1.0 MB, plus a 0.2 MB `WebView2Loader.dll` |

The probe was built on Linux and never run on Windows, so the sizes are real and the behaviour is untested. WPF has no tray icon type. The choices are Windows Forms' `NotifyIcon` (adds about 24 MB uncompressed, per the table), a P/Invoke to `Shell_NotifyIcon`, or a library such as [H.NotifyIcon](https://github.com/HavenDV/H.NotifyIcon) (MIT).

### .NET 10, framework-dependent

- The app is about 1 MB (table above), but the user needs the .NET Desktop Runtime. The x64 installer for 10.0.15 is 60.1 MB (`Content-Length` of [windowsdesktop-runtime-10.0.15-win-x64.exe](https://builds.dotnet.microsoft.com/dotnet/WindowsDesktop/10.0.15/windowsdesktop-runtime-10.0.15-win-x64.exe), listed in the [.NET 10 release metadata](https://builds.dotnet.microsoft.com/dotnet/release-metadata/10.0/releases.json)). Windows does not ship it.
- The audience is sim racers, not developers (the README's stated audience), so a separate runtime install is one more step where setup can fail. An installed runtime can be patched without a new app release. A self-contained build carries its runtime, so a runtime security fix needs a new release of the app.

### Windows versions

.NET 10's [supported OS list](https://github.com/dotnet/core/blob/main/release-notes/10.0/supported-os.md) (updated 2026-09-28) names Windows 11 24H2 to 26H1 and, for Windows 10, only Enterprise and IoT LTSC editions. Consumer Windows 10 is out of Microsoft support, so .NET 10 on it is unsupported though it may run. .NET Framework 4.8 is in the box on those same Windows 10 machines. If Windows 10 drivers matter, that is the one concrete argument for staying on 4.8.

### WebView2

- The package is [`Microsoft.Web.WebView2`](https://www.nuget.org/packages/Microsoft.Web.WebView2/) (1.0.4370.26 resolved here). It serves both .NET Framework and modern .NET WPF projects ([WPF getting started](https://learn.microsoft.com/en-us/microsoft-edge/webview2/get-started/wpf)).
- Runtime on Windows 11: "The Evergreen Runtime is preinstalled onto all Windows 11 devices as a part of the Windows 11 operating system." On Windows 10: "Microsoft installed the WebView2 Runtime to all eligible Windows 10 devices" ([Evergreen vs. fixed version](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/evergreen-vs-fixed-version)).
- Microsoft still advises handling its absence: "A small number of Windows 10 devices don't have the WebView2 Runtime installed. We recommend that you handle this edge case", either by running the Evergreen bootstrapper or by sending the user to the download page ([Distribute your app and the WebView2 Runtime](https://learn.microsoft.com/en-us/microsoft-edge/webview2/concepts/distribution), page dated 2024).
- Files to ship next to the exe, from the same page: `Microsoft.Web.WebView2.Core.dll`, `Microsoft.Web.WebView2.Wpf.dll` (or `.WinForms.dll`), and the native `WebView2Loader.dll` for the app's architecture. "WebView2Loader.dll is a native and architecture-specific binary". In a .NET 10 single-file publish the managed two are bundled, and the loader is bundled too when `IncludeNativeLibrariesForSelfExtract` is on (measured: the self-contained output had no loose DLLs, the framework-dependent output without that property had `WebView2Loader.dll` beside the exe).
- Today the plugin borrows SimHub's copies of these assemblies. A standalone app ships its own from the NuGet package.

### DPAPI, UDP, HTTP

`ProtectedData` is in the box on .NET Framework and comes from the `System.Security.Cryptography.ProtectedData` package on .NET 10 (10.0.15 resolved in the probe). `UdpClient` and `HttpListener` exist on both. The probe compiled all of them for `net10.0-windows`.

## 5. Shipping an unsigned open-source exe

### What SmartScreen does

From Microsoft's ["SmartScreen reputation for Windows app developers"](https://learn.microsoft.com/en-us/windows/apps/package-and-deploy/smartscreen-reputation) (dated 2026-05-04):

| Signing | First-download behaviour |
| --- | --- |
| No signature | Warning titled "Windows protected your PC". "User must choose "Run anyway" before the app can run. Enterprise policy can prevent continuation entirely." |
| Self-signed | Warning. "Same behavior as no signature" |
| Valid certificate (OV or EV) | Warning. "app flagged as unrecognized until reputation accumulates; verified publisher name is displayed" |
| Microsoft Store | No warning |

- Unsigned builds never get past it: "When a file is not signed, SmartScreen reputation must build for each new version of your files, starting with zero reputation." Every release starts over.
- Signing does not remove the first warnings either. "Even when signed, a newly created binary could still show a SmartScreen warning until its hash or publisher certificate accumulates sufficient evidence of positive reputation." Microsoft's rough scale: "it can take several weeks and hundreds of clean installs from a wide audience". A club-sized audience may never reach it.
- EV no longer helps: "EV certificates no longer bypass SmartScreen... Paying a premium for EV solely to avoid SmartScreen warnings is no longer justified."
- There is no way to submit a consumer file for review: "There is no need (or mechanism) to manually submit a file for SmartScreen reputation review for consumer endpoints."

The plugin is a DLL that SimHub loads, so no user ever launches it as a downloaded program. A standalone exe is exactly what the page above describes. That contrast is my reading, not a Microsoft statement.

### Azure Artifact Signing (formerly Trusted Signing)

- Price: Basic is 9.99 USD a month, 9.11 EUR in Azure's EUR price list, with 5,000 signatures a month included. Premium is 99.99 USD ([Azure retail prices API](https://prices.azure.com/api/retail/prices?$filter=contains(productName,'Trusted%20Signing')), [pricing page](https://azure.microsoft.com/en-us/pricing/details/artifact-signing/)). About 110 EUR a year.
- Eligibility is the blocker for an EU individual. "Public Trust certificates are available to organizations in the United States, Canada, the European Union, the United Kingdom, Australia, New Zealand, Japan, South Korea, Singapore, Switzerland, Norway, and Israel. Individual developers must be located in the United States or Canada." ([quickstart](https://learn.microsoft.com/en-us/azure/artifact-signing/quickstart), page updated 2026-11-20). An EU developer qualifies only through a registered legal entity.
- It issues no EV certificates and has no plan to ([FAQ](https://learn.microsoft.com/en-us/azure/artifact-signing/faq)), which no longer matters for SmartScreen.
- No hardware token. It signs from CI, including GitHub Actions (SmartScreen page above).

### SignPath Foundation

Free signing for open-source projects, with the certificate "issued to SignPath Foundation. This means that SignPath Foundation is the publisher of the OSS project." Conditions, from [signpath.org/terms](https://signpath.org/terms) (the page marks its code of conduct as a draft):

- An OSI-approved licence with no proprietary components. MIT qualifies.
- "The project must be actively maintained" and "must already be released in the form that should be signed." A standalone exe would need an unsigned release first.
- All team members use multi-factor authentication. Each signing request needs manual approval. "Binary artifacts must be built from source code in a verifiable way", which in practice means a CI build.
- The project page must carry a "Code signing policy" section naming the roles and stating a privacy policy, and installers must offer uninstallation.
- "Software that collects user data and transfers it to systems not specified by the user" must disclose it. The tower sends the user's RaceNet token only to RaceNet, which should pass, but the policy text needs to say so.

No country restriction is stated, and there is no fee. Acceptance is at SignPath's discretion, and how long approval takes is not stated on the page. The publisher name users see is SignPath Foundation, not the developer.

### Classic OV and EV certificates

- Since 2023-06-01 the private key must live in hardware: "CAs SHALL ensure that the Subscriber's Private Key is generated, stored, and used in a suitable Hardware Crypto Module" ([CA/Browser Forum code signing baseline requirements, v3.2.0](https://cabforum.org/working-groups/code-signing/requirements/)). That means a USB token or card, or a cloud signing service. A plain `.pfx` in CI secrets is no longer an option.
- Certificates issued from 2026-03-01 last at most 460 days (same document, section 6.3.2).
- Certum sells an "Open Source Code Signing" set to individuals for 69 EUR, including the card and reader, with the certificate carrying "natural person data" ([Certum shop](https://shop.certum.eu/open-source-code-signing.html), price read 2026-12-06). It is the cheapest route found for an EU individual. Signing needs the card plugged into the build machine, or Certum's cloud option, so it does not fit a hosted CI runner without extra work.
- SSL.com lists OV code signing at 129 USD a year, plus a 379 USD YubiKey or a cloud signing subscription ([SSL.com](https://www.ssl.com/certificates/code-signing/buy/), read 2026-12-06).
- EV costs more and buys nothing for SmartScreen (Microsoft's note above).

### Install and update tooling

- [Velopack](https://github.com/velopack/velopack), MIT. "Velopack takes your compiler output and generates an installer, updates, delta packages, and self-updating portable package in just one command." It has a C# API for in-app update checks. Actively maintained (last push 2026-12-05).
- [Inno Setup](https://jrsoftware.org/isinfo.php). Its [licence](https://jrsoftware.org/files/is/license.txt) permits use "for any purpose, including commercial applications" free of charge. The project [asks commercial users to buy a licence](https://jrsoftware.org/isorder.php), which does not apply to a free open-source tool. It makes an installer and has no updater.
- winget. A manifest goes to [microsoft/winget-pkgs](https://github.com/microsoft/winget-pkgs) by pull request and passes automated validation. Requirements include "The installer supports non-interactive modes" and "The installer comes directly from the publisher's website", and a package wrongly flagged as malware has to go to the Defender team for analysis ([submit your manifest](https://learn.microsoft.com/en-us/windows/package-manager/package/repository)). The page does not list a signature as required. Whether a winget install of an unsigned installer avoids the SmartScreen prompt is unconfirmed.

A plain zip of the published folder is the zero-tooling option. It still meets SmartScreen when the user runs the exe after downloading with a browser.

## 6. Toggling the tower without SimHub's control binding

### Keyboard: `RegisterHotKey`

[`RegisterHotKey`](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-registerhotkey) "defines a system-wide hot key". Windows posts `WM_HOTKEY` to the registering window or thread whichever app has focus. Limits from the same page:

- It "fails if the keystrokes specified for the hot key have already been registered for another hot key", so the app needs a fallback when the user's choice is taken.
- "The F12 key is reserved for use by the debugger at all times, so it should not be registered as a hot key."
- `MOD_NOREPEAT` stops key auto-repeat from firing it many times.

The page does not say whether a hotkey fires while a fullscreen game has focus. Treat this game as unconfirmed until tried. A WPF app needs a window handle and a message hook (`HwndSource`), or a small library such as [NHotkey](https://github.com/thomaslevesque/NHotkey) (Apache-2.0).

### Wheel and button-box buttons

Three Windows APIs read these devices. Only two deliver input to an app in the background.

| API | Background input | Source |
| --- | --- | --- |
| DirectInput | Yes, with `DISCL_BACKGROUND \| DISCL_NONEXCLUSIVE`. "If background access is granted, the device can be acquired at any time, even when the associated window is not the active window." Non-exclusive access "does not interfere with other applications that are accessing the same device." | [`IDirectInputDevice8::SetCooperativeLevel`](https://learn.microsoft.com/en-us/previous-versions/windows/desktop/ee417921(v=vs.85)) |
| Raw Input | Yes, with `RIDEV_INPUTSINK`: "this enables the caller to receive the input even when the caller is not in the foreground. Note that hwndTarget must be specified." | [`RAWINPUTDEVICE`](https://learn.microsoft.com/en-us/windows/win32/api/winuser/ns-winuser-rawinputdevice) |
| `Windows.Gaming.Input` | No. "A Windows application must have focus to receive input from a controller." | [`Windows.Gaming.Input` namespace](https://learn.microsoft.com/en-us/uwp/api/windows.gaming.input) (page dated 2017) |

So `Windows.Gaming.Input` is out for a tray app that must react while the game has focus. DirectInput is what wheels and button boxes present themselves through, and background non-exclusive access is its documented mode for this. It is a legacy API that Microsoft keeps working and no longer develops. Raw Input with the HID joystick and gamepad usage pages (0x01/0x04 and 0x01/0x05) also works, but the app then parses HID reports itself.

One thing the docs cannot settle is what a background non-exclusive reader sees when the game holds the wheel in exclusive mode for force feedback. SimHub reads wheel buttons beside the game today, which shows it can be done. The mechanism SimHub uses is not documented.

.NET wrappers:

- [Vortice.Windows](https://github.com/amerkoleci/Vortice.Windows), MIT, maintained (last push 2026-12-04), includes `Vortice.DirectInput`.
- [SharpDX](https://github.com/sharpdx/SharpDX), MIT, archived since 2020. Works on .NET Framework 4.8, no fixes coming.
- [RawInput.Sharp](https://github.com/mfakane/rawinput-sharp), zlib licence, maintained.
- [CsWin32](https://github.com/microsoft/CsWin32), MIT, Microsoft's P/Invoke source generator, for calling `RegisterHotKey` or `RegisterRawInputDevices` with no third-party runtime dependency.

Each also needs a "press the button you want" capture screen, which SimHub's binding editor provides today and a standalone app would have to build.

### The cheap option: an HTTP endpoint

The web host already listens on `http://127.0.0.1:8889/`. A `POST /toggle` (or a GET) there lets anything that can make an HTTP request toggle the tower, with no input code at all.

- A Stream Deck can call a URL. Elgato's help pages were not reachable from here, so whether its built-in "Website" action can fire without opening a browser window is unconfirmed. Community plugins that send plain HTTP requests exist.
- OBS has no built-in hotkey action that calls a URL, as far as its docs go, and Streamlabs Desktop likewise. Unconfirmed, since neither product documents it one way or the other in a page I could reach. A streamer would need a plugin or a script.
- The page itself can carry a toggle button for a phone or second screen, since it is a web page.

The endpoint costs a few lines and covers stream decks and scripts. It does not cover "press a wheel button", which is the binding sim racers use most, so it is a first step and not a replacement.

## 7. Prior art

Tools that read this game's UDP telemetry with their own structure file and no SimHub:

| Project | Language | Licence | Decoding code | Notes |
| --- | --- | --- | --- | --- |
| [strawhatboy/ztmz_pacenote](https://github.com/strawhatboy/ztmz_pacenote) | C# | AGPL-3.0 | [`WRCDataStructure.cs`](https://github.com/strawhatboy/ztmz_pacenote/blob/HEAD/src/ZTMZ.PacenoteTool.Codemasters/WRCDataStructure.cs), [`WRCGameDataReader.cs`](https://github.com/strawhatboy/ztmz_pacenote/blob/HEAD/src/ZTMZ.PacenoteTool.Codemasters/WRCGameDataReader.cs) | Co-driver app, maintained (last push 2026-10-20). Decodes with packed sequential structs. Ships its own [`ztmz.json`](https://github.com/strawhatboy/ztmz_pacenote/blob/HEAD/src/ZTMZ.PacenoteTool.Codemasters/ztmz.json) structure and [merges its entry into `config.json`](https://github.com/strawhatboy/ztmz_pacenote/blob/HEAD/src/ZTMZ.PacenoteTool.Codemasters/WRCGamePrerequisiteChecker.cs). The closest match to what a standalone tower would do. |
| [vazhure/vAzhureRacingHub](https://github.com/vazhure/vAzhureRacingHub) | C# | GPL-3.0 | [`Codemasters/WRC2023/packet.cs`](https://github.com/vazhure/vAzhureRacingHub/blob/HEAD/Codemasters/WRC2023/packet.cs) | Sim racing hub, maintained (last push 2026-11-12). Also the fullest mirror of the telemetry folder. |
| [majori/wrc-laptimer](https://github.com/majori/wrc-laptimer) | Go | MIT | [`pkg/telemetry/`](https://github.com/majori/wrc-laptimer/tree/HEAD/pkg/telemetry) | Lap timer with its own [`laptimer.json`](https://github.com/majori/wrc-laptimer/blob/HEAD/config/udp/laptimer.json) structure. Last push 2025-04-29. Its setup has the user copy config files by hand. |

All three use the same approach: a custom structure in `udp\`, entries in `config.json` on a port of their own, and a plain UDP socket decoding little-endian fields in structure order. The AGPL and GPL projects are references to read, not code to copy into an MIT repo. The format itself is EA's and documented, so writing a decoder from the guide and `channels.json` raises no licence question.

None of the three was run here. Their continued maintenance through 2026 is the evidence that the approach works against the current game build.

## Unconfirmed items, in one place

- The name, entries, port and rate of SimHub's own structure, and whether SimHub's config fix merges or rewrites `config.json`.
- Whether SimHub without a licence calls a plugin's `DataUpdate` at 10 Hz.
- That `boolean` is one byte on the wire (EA's guide says "single bit", decoders say one byte).
- That `channels.json` and `wrc.json` are unchanged since August 2024.
- What `frequencyHz: 0` means for the one-shot packets.
- Whether the game keeps foreign entries when it parses or regenerates `config.json`, and the backup file's name after a patch.
- Whether a loopback-only UDP or HTTP listener in a new exe raises a Windows Firewall prompt.
- Whether `RegisterHotKey` fires while this game has focus, and whether DirectInput background access reads the wheel's buttons while the game holds the device.
- The Stream Deck and OBS/Streamlabs claims in section 6.
- The contents of the EA forum threads on telemetry bugs and on tools overwriting the config.
- Game patches after 2.3.1, if any, and the 2.0.0 patch notes.

## Facts only the gaming PC can settle

1. Open `Documents\My Games\WRC\telemetry\config.json` and read SimHub's entries: structure name, packets, port, `frequencyHz`. Open the matching file in `udp\` and read its header and channel order.
2. Read `readme\channels.json`. Note `versions.data` and confirm the ten channels and their types against the table in section 1. Read `readme\udp\wrc.json` and confirm it still lacks the eight channels.
3. Check the encoding of `readme\ids.json` (UTF-16 with a byte order mark in the mirrors).
4. Add a second structure file with the ten channels and a `session_update` entry on a spare port, restart the game, and check `log.txt` for `Loaded upd packet structure '<id>'`.
5. Capture one datagram on that port and check its length is 31 bytes. That settles the one-byte boolean.
6. With both entries in place, drive a stage with SimHub running and confirm both receivers get data. Then run SimHub's game configuration check and see whether it flags or removes the foreign entry.
7. Start the game once more and diff `config.json` to see whether the game rewrote or reordered anything.
8. Enable `session_start` and `session_end` entries with `frequencyHz` 0 and see whether they arrive.
9. Run a small unsigned test exe that binds UDP and HTTP on `127.0.0.1` and note whether Windows Firewall prompts, and what SmartScreen shows when the exe arrives through a browser download.
10. With the game in focus, test a registered hotkey and a DirectInput background read of the wheel's buttons.
11. In SimHub without a licence, log the interval between `DataUpdate` calls to learn the real plugin rate.
12. Note the Windows version of the Driver's PC and of the club members likely to install this, since it decides between .NET Framework 4.8 and .NET 10.
