# Rival overlay spec

This is the build spec for the rival overlay. Terms such as rival, stage gap and overall gap are defined in [GLOSSARY.md](../GLOSSARY.md).

A standalone app that serves the tower without SimHub is specified in [app-spec.md](app-spec.md). Its alpha is built.

The plugin already makes way for it, as [Sharing one PC with the plugin](app-spec.md#sharing-one-pc-with-the-plugin) describes. It looks for the app every two seconds. While the app runs, the plugin stands down: it serves no page, follows no stage, makes no RaceNet calls and does not renew the token. Its screen shows "The WRC rival tower app is running and serves the tower. Change settings and sign in there. Close the app to hand the tower back to SimHub." above everything else, its status line reads "The WRC rival tower app serves the tower.", its settings, sign-in and test tower are greyed out, and the SimHub action that toggles the tower does nothing. Standing down closes the preview window and any sign-in window. Within a few seconds of the app closing, the plugin takes the tower back, reading the settings and the sign-in again because the app may have changed them.

## What it does

While the Driver drives a club rally stage in EA Sports WRC, a timing tower on the stream compares the Driver against rivals who have already finished that stage. For each rival it shows the stage gap at the last split and the overall gap in the rally. The data comes from RaceNet and from the game's telemetry through SimHub. The tower is shown by Streamlabs Desktop as a browser source.

One PC runs the game, SimHub and Streamlabs Desktop. The tower is for viewers only and never appears on the Driver's own screen.

The tower also follows Time Trial runs, comparing the Driver against RaceNet friends or against every player. That mode was added after the club rally design and is described in its own section, [Time Trial](#time-trial). Everything else in this spec is about club rallies unless it says otherwise.

Out of scope: any mode other than clubs and Time Trial, a display for the Driver, and a second streaming PC.

## Parts

Recorded in [ADR 0001](adr/0001-overlay-is-a-web-page-served-by-the-plugin.md).

| Part | Target | Owns |
| --- | --- | --- |
| Core library | .NET Standard 2.0 | RaceNet client, stage identification, rival selection, gap calculation, the overlay state. No SimHub or Windows dependency. |
| SimHub plugin | .NET Framework 4.8 | Feeding telemetry into the core, settings and their screen, RaceNet sign-in and token storage, the local web server that serves the page and pushes state. |
| Overlay page | Plain HTML, CSS and JavaScript, no build step | Drawing the state it is sent. No rally logic. |
| Replay host | Current .NET, console | Running the same core and page from a SimHub recording and saved RaceNet responses, on Linux or Windows. |

The core takes its inputs through three narrow interfaces so the plugin and the replay host can both drive it: a telemetry sample, an HTTP transport for RaceNet, and a clock. Everything that decides what the tower shows is in the core and is tested there.

```
game --UDP--> SimHub --samples--> plugin --> core --state--> local web server --push--> overlay page in Streamlabs
                                              ^
                                    RaceNet web API (HTTPS)
```

## Telemetry in

The plugin reads the game's raw `SessionUpdate` object from SimHub on every data update and hands the core one sample with these channels:

| Channel | Use |
| --- | --- |
| `packet_uid` | Skip samples that repeat the previous packet. |
| `game_mode` | 7 means clubs and 0 means Time Trial. Any other value keeps the tower hidden. |
| `stage_shakedown` | A shakedown run keeps the tower hidden. |
| `route_id` | Equals RaceNet's `routeID`. Used to identify the stage. |
| `vehicle_class_id` | Matched against the rally's car class. |
| `stage_current_time` | Stage clock. A drop means a fresh run. |
| `stage_progress` | 0 to 1 along the stage. Splits sit near equal fractions, but not on them, and how far off varies by stage. Not used for splits. |
| `stage_previous_split_time` | Duration of the split just completed, exact to the millisecond. |
| `stage_result_status` | 0 running, 1 finished, 3 terminal damage, 4 retired, 5 disqualified. |
| `stage_result_time` | The Driver's stage time once finished. |

The core derives these events:

- **Stage start.** A new session start, or `stage_current_time` falling back. Any splits held for the Driver are discarded. A restart looks the same and is handled the same. The tower does not follow a run first seen with `stage_current_time` already above zero, as when SimHub starts or the game's data first arrives mid-stage. It can't know how many splits the Driver passed before that, so it would number the later ones wrong. The tower stays hidden until the next run, which starts with the clock at zero or with a new session start.
- **Split crossed.** N is the number of splits in the rivals' RaceNet results for this stage, 4 or 8 in everything seen so far. Split k is crossed when `stage_previous_split_time` takes its k-th new value of the run, and that value is its duration. The value in the run's first packet never counts, since some runs start with the previous run's. Progress plays no part, because where the game's split points sit along it varies by stage. A split the game sends no time for is not reported. Only splits 1 to N-1 come from here. The packet that ends the run carries the last split's time, and the finish comes from `stage_result_time`.
- **Finish.** `stage_result_status` becomes 1. The Driver's stage time is `stage_result_time`.
- **Retired.** `stage_result_status` becomes 3, 4 or 5. The tower hides. A restart from the pause menu also sets 3, and a new run follows on the same route.

A pause changes nothing. Nothing is sent between stages.

The log gets the split times the game sends in every run the tower follows, so a stage the game times oddly shows up there. Each new value of `stage_previous_split_time` is logged as it comes, counted the same way as splits but whether or not N is known, up to and including the one sent with the finish. At the finish the log says whether they add up to `stage_result_time`, as they did on every stage recorded so far, and warns when they do not, or when their count differs from N. The shakedown and runs the tower does not follow log nothing.

## RaceNet

All calls are GET requests to `https://web-api.racenet.com/api/` with `Authorization: Bearer <access token>`. The API is unofficial and can change without notice, so the client lives in one place and every response is parsed defensively.

| Purpose | Call | Fields used |
| --- | --- | --- |
| The Driver's clubs | `wrc2023clubs/memberships/active?take=20&skip=0&includeChampionship=true` | `activeMemberships[].clubID`, `clubName`, `currentChampionshipSummary.isActiveNow` |
| A club's rallies and stages | `wrc2023clubs/{clubId}?includeChampionship=true` | `currentChampionship.events[]` with `status` (0 upcoming, 1 open, 2 closed), `eventSettings.vehicleClassID`, and ordered `stages[]` with `leaderboardID` and `stageSettings.routeID` |
| Stage results | `wrc2023clubs/{clubId}/leaderboard/{leaderboardID}?SortCumulative=false&MaxResultCount=20&FocusOnMe=false&Platform=0` | `entries[]` with `displayName`, `wrcPlayerId`, `rank`, `time`, `timeAccumulated`, `playerEntry`; `isPlayerInLeaderboard`; `next` cursor for paging |
| Overall standings after a stage | The same call with `SortCumulative=true` | The same fields, ranked by `timeAccumulated` |
| A driver's splits on a stage | `wrc2023Stats/performanceAnalysis/ghost?LeaderboardId={leaderboardID}&WrcPlayerId={wrcPlayerId}` | `data.player.performanceAnalysisMetadata.sectorTimes[]`, strings such as `00:56:676` meaning minutes, seconds, milliseconds |

Facts the design relies on:

- `sectorTimes` are per-split durations. Their sum equals the board time to the millisecond.
- A board lists only drivers with a result on that stage, in both sort orders. A driver who stopped earlier in the rally is usually absent.
- A board can also hold an entry with `leaderboardId` and `wrcPlayerId` both `null`, no splits, and a `time` equal to its `timePenalty`. Rally Scandia has two, of 25:00 and 16:00, for a driver who seems not to have driven those stages. The client skips such entries for rivals and for the position line. `time` includes `timePenalty`.
- A splits response is about 400 KB and takes under a second. Only `sectorTimes` is kept from it.
- Times on the board are strings such as `00:07:44.5240000`.

### Calling rules

- One request at a time, at most two per second.
- A failed request is retried with a growing wait, from 2 seconds up to 30, while a stage is under way. Retrying stops at the finish. Calls that are not for the stage, such as the settings screen loading the clubs, try once.
- A response saying the token is invalid triggers one renewal and one retry. A second failure is a sign-in failure.
- If RaceNet asks the client to slow down, the client waits as long as it is told.
- Club and rally lists are held in memory for ten minutes.
- Splits are kept on disk, keyed by leaderboard and driver, until the rally closes. A finished result never changes.

## Sign-in

RaceNet signs in through EA's OAuth code flow with client id `RACENET_1_JS_WEB_APP` and redirect `https://racenet.com/oauthCallback`. The site then holds a refresh token in the `RACENET-REFRESH-TOKEN` cookie and exchanges it at `POST identity/refresh-auth` for an access token.

- The access token lasts 4 hours. The refresh token lasts 24 hours from issue, and every refresh returns a new one.
- The settings screen has a "Sign in to RaceNet" button. It opens EA's login page in a WebView2 window owned by the plugin, with its own browser profile in `%LOCALAPPDATA%\WrcRivalOverlay\browser`. The page is the one RaceNet's own Sign in button opens: `accounts.ea.com/connect/auth` with RaceNet's client id and redirect. When racenet.com has loaded signed in, past `/oauthCallback`, and its refresh cookie has stayed the same for two seconds, the plugin leaves the page and renews once with that cookie. If RaceNet accepts it, the window closes. The Driver's password never passes through plugin code.
- The window uses the WebView2 that SimHub ships, 1.0.3595.46 in SimHub 9.13.8. The plugin compiles against those files and does not bring its own.
- The plugin renews in the background every 3 hours while SimHub runs, an hour before the refresh token's `exp` if that comes sooner. That keeps both tokens alive and keeps the on-demand renewal out of a stage. When RaceNet cannot be reached, the token is kept and renewal is retried after 1, 2, 5 and 10 minutes, then every 15.
- When RaceNet refuses the refresh token, usually because it has lapsed, the plugin first loads the same EA page in the same profile in a WebView2 that is never shown. EA's own session lasts longer and may sign RaceNet in again with no typing. It gives up after 45 seconds, or after 12 seconds on an EA page, which means EA wants the password. Only then does the Driver need to act. This path is unproven and is the first thing to test on the PC.
- The window is the only way to sign in. A cookie RaceNet refuses leaves the current sign-in as it was. Without SimHub running to renew it, the refresh token lapses after a day.
- Only the refresh token is stored between runs. It is encrypted with Windows data protection for the current Windows user and kept in `%LOCALAPPDATA%\WrcRivalOverlay\signin.dat`, apart from the settings. Each rotated token replaces it. Access tokens stay in memory. No token is written to logs, to the settings file, or to the overlay state.
- The plugin tests the sign-in when SimHub starts, with one real renewal, and whenever renewal fails. When only the Driver can fix it, it raises one Windows notification and the settings screen shows "Sign in again". A network failure only changes the screen's line. Nothing appears on stream.
- The settings screen shows the signed-in account's name and a sign-out button that deletes the stored token and clears the profile's cookies and site data. While signed in, the name sits in a green banner and the sign-in button is hidden. While signed out, the sign-out button is hidden.
- SimHub's log has a line for every sign-in step, starting `WRC rival tower: Sign-in:`, `WRC rival tower: WebView2:` or `WRC rival tower: Notification:`.

## Identifying the stage

When a stage starts in clubs mode and is not a shakedown:

1. Take the Driver's clubs whose championship is active now. If a club is pinned in settings, take only that club.
2. In each club, take the rallies with status open.
3. In each rally, take the first stage in order that the Driver has no result on and whose `routeID` equals the telemetry `route_id`. The rally's car class must equal the telemetry class.
4. A stage the core saw the Driver finish in this run of SimHub counts as driven even if RaceNet does not list the result yet.
5. One candidate is the match. With several:
   1. Drop a candidate whose previous stage in its rally the Driver has no result on, unless the core saw the Driver finish it. A club rally's stages are driven in order, so the Driver cannot be on it yet. A board that fails to load keeps the candidate. If this would drop every candidate, RaceNet may be slow to list a result, so keep them all.
   2. Prefer the rally matched last, then the club matched on the previous stage. Otherwise there is no match.
6. The rally matched last outlives SimHub: the plugin saves its club and rally ids in its settings, not shown on the screen, and hands them back at start. A rally that has closed is never a candidate, so an old value settles nothing.
7. After the finish of a stage with no match because several fitted, the core asks each candidate's stage board once. When exactly one lists the Driver, that stage counts as driven and its rally becomes the rally matched last.

With no match the tower stays hidden and the status line gives the reason. When several candidates fitted, the page also shows a notice in the tower's place from the moment the search ends until the stage ends, by a finish or a retirement: "More than one club fits this stage. Pin your club in WRC rival tower." It shows on every such stage, and not while Tower on is off.

A change of pinned club during a club rally stage, before the finish or a retirement, applies at once. The stage is searched again with the new pin, and the comparison catches up with the splits already passed, as it does when rival splits arrive late. After the finish a change waits for the next stage.

A pinned club lasts one run of the program. It is a choice for one session, and left over from the last one it would keep the tower on that club while the Driver races in another. So the first time a host takes charge of the tower in a run of SimHub, or of the app, it forgets the pinned club and saves that. A new plugin object after a game change is the same run of SimHub and forgets nothing. A plugin that started while the app had the tower keeps the club pinned in the app when it takes the tower back. The app forgets only once the web port is its own, since `settings.json` may be another program's until then.

## Picking rivals

1. On the first stage of a rally, the candidates are the drivers on the stage board in order of stage time. On any later stage, they are the drivers in the overall standings after the previous stage, ordered by distance from the Driver's own place.
2. A candidate is eligible only with a result on the current stage that has splits. Drivers absent from the stage board or without `sectorTimes` are skipped.
3. On the first stage, take the fastest `2 x rivals per side` eligible drivers. Later, take `rivals per side` eligible drivers ahead of the Driver and the same number behind, walking outward with no distance limit.
4. When one side runs out, take the remainder from the other side.
5. With fewer eligible drivers than wanted, use those. With none, the tower stays hidden for the stage.
6. Rivals are picked from the data held when the stage starts and stay fixed until the finish. If the standings are not held at the start, rivals are picked when they first arrive and are fixed from then.

There are no pinned rival names.

## Calculating gaps

All times are whole milliseconds. A gap is the Driver's time minus the rival's, so a negative gap means the Driver is ahead.

- A rival's cumulative time at split k is the sum of their first k `sectorTimes`.
- The Driver's cumulative time at split k is the sum of the k split durations the game has reported. At the finish it is `stage_result_time`.
- **Stage gap** at split k = Driver's cumulative time at k minus the rival's cumulative time at k. Before the first split it is blank.
- **Overall gap** = Driver's `timeAccumulated` after the previous stage minus the rival's, plus the stage gap. Before the first split it is the going-in difference alone. On the first stage of a rally both accumulated times are zero.
- Gaps change only when a split is crossed. Nothing is estimated between splits.
- If a rival's number of splits differs from N, that rival's stage gap stays blank until the finish, where it is the difference of the two stage times.

### Position line

The Driver's projected rally total is their accumulated time going in plus a projected stage time. For each rival shown with a stage gap, the Driver's time so far divided by that rival's time to the same split, times the rival's stage time, projects the Driver's stage time at the same relative pace. The projected stage time is the median of those projections. Adding the gap to a rival's stage time instead would make a Driver who leads a slow rival as slow as that rival.

The projected position is one plus the number of drivers ahead. The rivals shown are ahead when their row is above the Driver's, so the line never contradicts the tower. Every other driver on the current stage's overall standings is ahead when their `timeAccumulated` is lower than the projected total. All drivers who have finished the stage count, not only the rivals shown.

Before the first split the line shows the going-in position. If the standings needed are not held, the tower shows without the line.

### Finish

Final gaps use `stage_result_time` and appear at once. While the tower is still showing, the plugin fetches the Driver's own entry from the stage board. If RaceNet's time differs, gaps and position are recalculated from it.

## Time Trial

Added on request after the first build, from one research pass against RaceNet with the Driver's account on 29 November 2026. The board of everyone was added on 2 December 2026, from the RaceNet site's own code and calls made with the Driver's account.

When a run starts with `game_mode` 0, is not a shakedown, has a route id, and the Time Trial tower setting is on, the tower compares the run against the Driver's RaceNet friends on that stage, or against every player when the Time Trial rivals setting says so.

### RaceNet calls

| Purpose | Call | Fields used |
| --- | --- | --- |
| Friends' best times | `wrc2023Stats/leaderboard/{routeId}/{vehicleClassId}/{surface}/friends?platform=0&MaxResultCount=20` | `entries[]` with `displayName`, `wrcPlayerId`, `time`, `playerEntry` and `splits[]` |
| Everyone's best times | `wrc2023Stats/leaderboard/{routeId}/{vehicleClassId}/{surface}?maxResultCount=20&focusOnMe=true&platform=0` | the same fields and `rank` on each entry, `totalEntrantCount`, `next` |
| Route names | `wrc2023Stats/values` | `routes`, an object of route id to name |

- `surface` is 0 for dry and 1 for wet. Telemetry does not say which the Driver is on, so it is a setting.
- The board lists every friend with a time on that route, car class and surface, fastest first, and the Driver's own best with `playerEntry` true. It is one page. `MaxResultCount` must be 1 to 20 and does not limit the answer: a request for 2 returned all 6. Whether more than 20 friends are all returned is unknown.
- `splits` are per-split durations in board time format, and their sum equals `time`, penalty included. No ghost call is needed.
- The board of everyone is paged. `maxResultCount` above 20 is refused with a 400, so one call gives 20 entries. With `focusOnMe=true` the page is centred on the Driver's best: on Bergsøytjønn, WRC2, dry the Driver was 27th and the page held places 17 to 36 of 2,369. With no time of the Driver's own, the page is the fastest 20. `rank` is the place on the whole board. On the friends board it is the place among friends.
- Some entries on the board of everyone have `wrcPlayerId` `null` but a real time and splits. The client gives each such entry on either Time Trial board an id made from its place, such as `rank19`, since rivals are keyed by id.
- A board nobody is on answers 204 with no body. The client reads that as an empty board.
- Each board is held in memory for two minutes, so quick restarts ask once. A finish drops both, because the run may be a new best.

### Rules

- **Rivals** are the drivers nearest the Driver's own best on the board held: `rivals per side` faster and the same number slower, filled from the other side when one runs out. With no time of the Driver's own, the Driver counts as below everyone on it, so the slowest are picked. Against everyone that means places 17 to 20 of the fastest 20. A driver whose entry has no splits is skipped. Rivals stay fixed for the run.
- **Gap** at split k is the Driver's cumulative time minus the rival's, as in a club rally. At the finish it is the difference of the two times. There is no overall gap.
- **Rows** are ordered by gap, so the rival furthest ahead at that split is on top and the Driver sits between the rivals ahead and behind. Before the first split they are in board order. Row positions are the `rank`s of the drivers shown, handed out again in display order, so against everyone they read P25 to P29 rather than P1 to P5. A Driver with no time takes one more than the lowest rank on the page.
- **Position line.** The projected stage time is worked out as in a club rally. The place is one, plus the drivers ranked above the page held, plus the rivals shown above the Driver's row, plus the other drivers on the page with a faster time. The Driver's own best does not count, and its place is the going-in place. The number of drivers is `totalEntrantCount`, plus one when the Driver has no time there.
- **Bounds.** Against everyone, a time faster than the whole page is "or better" when drivers are ranked above it, and a time slower than the whole page is "or worse" when the board has a `next` page. The friends board is whole, so its place is always exact.
- **Wording.** Against friends the line reads "Your best: P2 of 6 friends" before the first split, "On pace for P3 of 6 friends" while running and "This run: P5 of 6 friends" at the finish. Against everyone it reads "On pace for P24 of 2,369", with " or better" or " or worse" after a bound.
- **Label.** The header reads "TT" and the route name, or "Time Trial" until the names are held.
- A restart or retirement hides the tower until the next run, as in a club rally. Nothing is fetched after the finish.
- With nobody on the board the tower stays hidden and the status line says so.

### Not built

- A row for the Driver's own best. The game already shows that delta.
- Detecting dry or wet.
- Friends chosen by name.
- Fetching more pages of the board of everyone to turn a bound into an exact place.

## Overlay state

The core produces one state object. The plugin serialises it as JSON and pushes the whole object whenever anything in it changes. The page keeps nothing between pushes except what it needs to animate.

```json
{
  "version": 1,
  "phase": "running",
  "source": "live",
  "stage": { "label": "SS2 Metsalaane", "splitsTotal": 8, "splitsDone": 3 },
  "rows": [
    { "position": 1, "name": "Rival12", "isDriver": false, "stageGapMs": 412, "overallGapMs": 2569 },
    { "position": 2, "name": "Driver", "isDriver": true, "stageTimeMs": 171204 },
    { "position": 3, "name": "Rival23", "isDriver": false, "stageGapMs": -1033, "overallGapMs": -2521 }
  ],
  "positionLine": { "position": 2, "goingIn": 2 },
  "splitSeq": 3,
  "appearance": {
    "corner": "top-right", "offsetX": 40, "offsetY": 40, "scale": 1.0,
    "aheadColor": "#3ddc84", "behindColor": "#ff5a4d", "highlightColor": "#f84800", "panelOpacity": 0.88,
    "textSizes": { "title": 1.0, "headings": 1.0, "names": 1.0, "positions": 1.0, "times": 1.0, "bottomLine": 1.0 }
  }
}
```

- `phase` is `hidden`, `before-first-split`, `running`, `finished` or `standings`. In `hidden` the other fields may be absent and the page draws no tower.
- `standings` comes only with the `standings` phase, which has no `rows` or `positionLine`. `standings.of` is `rally` for rally totals or `stage` for the first stage's times, and `standings.rows` lists `position`, `name`, `isDriver`, `timeMs` and `gapMs`, the gap to the leader, which is `null` on the leader's row. `stage.label` is then the rally's location, or `SS1` and the route name for the first stage's times, and `stage.splitsTotal` and `stage.splitsDone` count the rally's stages and those the Driver has finished.
- `notice` comes only with `hidden`, together with `appearance`. The page draws it where the tower would be, in the tower's panel under a "Rival tower" header. A new line in it starts a new line. It is absent when there is nothing to say, and a page that predates it draws nothing.
- `source` is `live` or `test`.
- `mode` is `time-trial` in a Time Trial and absent in a club rally. In a Time Trial the page draws one gap column headed "Gap", ignores `overallGapMs`, and words the position line for the board. `positionLine.outOf` is then the number of drivers the place is among, `positionLine.among` is `everyone` against every player and absent against friends, and `positionLine.bound` is `or-better` or `or-worse` when the place is only a limit, absent when it is exact.
- `order` is `stage` when a club rally tower's rows are sorted by stage gap, and absent in rally order and in a Time Trial.
- `rows` are already in display order, ordered by overall gap with the Driver's row placed among the rivals. `position` is the place in the rally implied by that order and the going-in standings. With Tower order set to stage time, rows are ordered by stage gap and `position` is each driver's own place going in.
- A blank gap is `null`.
- `splitSeq` rises by one at every split crossing. The page flashes the changed numbers when it sees a new value.
- `appearance.textSizes` holds the six text sizes as factors, 1.0 for the default look. A page that predates them, or a missing or out-of-range value, uses 1.0, within 0.5 to 2.
- Names come from RaceNet and are inserted as text, never as HTML.

## Local web server

The plugin serves on `127.0.0.1` only, on the configured port, default 8889.

| Path | Answer |
| --- | --- |
| `/` | The overlay page, with its CSS and script inline. |
| `/events` | A server-sent event stream. One `page` event with a hash of the page being served, then one `state` event with the full state on connect and one on every change. A comment line every 15 seconds keeps the connection open. |
| `/state` | The current state as JSON, for debugging. |

The page connects with `EventSource`, which reconnects by itself. Streamlabs keeps the page open while SimHub restarts, so the page remembers the first `page` hash it is sent and reloads itself when a later connection sends a different one. That is how a plugin update reaches the stream without a manual refresh. If Streamlabs loads the page before SimHub is running, the load fails and the source shows an error page. The page cannot recover from a load that never happened, but Streamlabs retries the failed load itself, so the source recovers within about 15 seconds of SimHub starting. The settings screen tells the Driver this. Refreshing the browser source is the fallback if it does not recover.

Whether the plugin can listen on this port without administrator rights is also part of the PC checks. If `HttpListener` needs a permission the Driver does not have, the server uses a plain TCP listener with a minimal HTTP reader for these three paths.

## Tower design

- The page is a transparent 1920 by 1080 canvas scaled to the browser source. The tower sits in the configured corner, top right by default, clear of the game's progress bar, pace notes and speedometer.
- A header shows the stage label and progress, such as "Split 3 of 8", "Split 1 not reached" or "Finish".
- One row per rival and one for the Driver, in rally order, or in stage order when Tower order is set to stage time. A rival's row has position, name, a Stage column and a Rally column. The Driver's row is highlighted and shows the Driver's own time at the last split.
- Gaps are signed and shown to the thousandth, such as −1.033 or +0.412. Negative uses the ahead colour, positive the behind colour. A blank gap is a dash.
- Rows change order when an overall gap changes sign.
- With Tower order set to stage time, the rows on a club rally stage after the first are sorted by stage gap instead and change order when a stage gap changes sign. Before the first split, and for a rival whose stage gap is blank, the going-in order holds. Each row shows its driver's own place going into the stage, so the positions need not run in order. The position line still counts rivals as ahead or behind by their rally order. On a first stage and in a Time Trial both orders are the same.
- A small arrow in the highlight colour sits before the heading of the column the rows are sorted by: Rally in rally order, Stage in stage order, and Gap in a Time Trial.
- A footer line reads "Up to P2 in the rally", "Down to P4 in the rally" or "Holding P3 in the rally", comparing the projected position with the going-in position.
- The tower is visible from stage start to the finish. When a split is crossed, the numbers that changed flash once: a gap flashes green if the Driver gained time on that rival since the last split and red if they lost time, and the footer flashes in the colour of its move. A gap with nothing before it, as at the first split, takes the colour of its sign. The Driver's own time flashes white.
- After the finish it holds the final state for the configured time, 15 seconds by default, then hides until the next stage. With Always show on it stays until the next stage instead. With Rally standings on, the standings board takes its place after the hold, see [Standings board](#standings-board).
- When data arrives late, the tower appears as soon as one rival's splits are held, already filled for the splits passed. A rival whose splits arrive before the Driver's first split joins at once. One whose splits arrive later joins at the next split.
- The look follows the WRC television graphics, taken from a Rally.TV frame of the 2026 Rally de Portugal: a navy panel, the stage label in an orange block, each position in a white chip cut on a slant with a slash in the highlight colour after it, text in capitals, and an orange line closing the panel. The Driver's row is filled with the highlight colour from the slash to the edge, the way television fills the car on stage. Its text is white, or navy when the highlight colour is too pale for white.
- The typeface is Titillium Web, the nearest open match to the squared sans on television, with tabular figures. It is bundled with the page so the tower does not depend on a network font.
- The page respects a reduced-motion preference by dropping the flash.

## Standings board

With Rally standings on, a board in the tower's panel shows the rally between club rally stages.

- It shows after the result hold of a club rally stage the Driver finished, and at once after a retirement. It stays until the next run the tower follows starts. A shakedown or another game mode leaves it up, and a Time Trial run puts it away.
- It lists the top `standings rows` drivers of the overall standings after the last stage the Driver finished, with each one's rally total and gap to the leader. When the Driver is lower, the Driver's own row follows them, set apart. A board that does not list the Driver yet gets the Driver from the tower's own finish, as the standings going into a stage do.
- While the Driver has finished no stage of the rally, as after retiring on the first stage, it lists the first stage's times instead.
- Before the tower has followed a club rally stage in this run of SimHub, the board comes from the pinned club. Its open rally is the one matched last if that is open, else its only open rally. The stages the Driver has finished are those up to the first stage whose board does not list the Driver. Without a pinned club, or with several open rallies and none matched last, nothing shows. Unpinning the club puts that board away.
- The board is fetched when it first can show and every 60 seconds while it can, since other drivers keep finishing. A failed fetch waits as long before the next try.
- The header shows the rally's location, or the first stage's label, and the segments under it count the rally's stages, filled for those the Driver has finished. The line under them reads "Standings after SS2 of 6", "Final standings" after the last stage, or "Stage times", in brighter type than the tower's, so viewers can tell the board from the tower. The columns are Time and Gap, with the sort arrow on Time.
- The test tower ends with a made-up standings board while Rally standings is on. It lists the top `standings rows` drivers and the Driver set apart below them, the tallest board there can be. The test tower reads both settings at every step, so a change shows on the board of the pass that is running.

## Settings

Settings are edited on the plugin's screen in SimHub, apply at once, and are saved in `%LOCALAPPDATA%\WrcRivalOverlay\settings.json`, which the app shares. The first start that finds no such file fills it from the settings SimHub saved for the plugin. After that SimHub's copy is not written again. Settings the plugin does not know, saved by a newer app, are kept.

| Setting | Default | Range or values |
| --- | --- | --- |
| Tower on | On | On, off. Also flipped by the SimHub action `ToggleRivalTower`, which the screen offers to bind as "Button to show or hide the tower". Off hides the test tower too. |
| Rivals per side | 2 | 1 to 3 |
| Tower order | Rally time | Rally time, stage time. What a club rally tower's rows are sorted by. See [Tower design](#tower-design). |
| Pinned club | Any of my clubs | Any of my clubs, which pins none, or one of the Driver's clubs. Goes back to Any of my clubs each time SimHub or the app starts. |
| Time Trial tower | On | On, off. Applies from the next run. |
| Time Trial surface | Dry | Dry, wet. The board to compare against. |
| Time Trial rivals | Friends | Friends, all players. Applies from the next run. |
| Corner | Top right | Four corners |
| Distance from edges | 40 and 40 | Pixels on a 1920 by 1080 canvas |
| Size | 100% | 50% to 200% |
| Ahead colour | `#3ddc84` | Any colour |
| Behind colour | `#ff5a4d` | Any colour |
| Highlight colour | `#f84800` | Any colour |
| Panel opacity | 88% | 0% to 100% |
| Title, Headings, Names, Positions, Times and Bottom line text | 100% each | 50% to 200%. Font sizes for the title; the line under it with the column headings; driver names; place numbers; times and gaps; and the position line and notices. Rows, columns and the panel grow or shrink with them, and the panel widens to fit the headings line. Size scales the result. |
| Result hold | 15 s | 0 to 120 s |
| Always show | Off | On, off. Keeps the final state up until the next run. |
| Rally standings | Off | On, off. See [Standings board](#standings-board). |
| Standings rows | 10 | 3 to 20 |
| Port | 8889 | 1024 to 65535 |
| Save RaceNet data | Off | On, off. Under Advanced. See below. |
| Show test tower | Off | On, off. Never saved as on. Turns off when the tower starts following a run: a club rally stage, or a Time Trial run with Time Trial on. |

**Save RaceNet data** is for making test fixtures. While it is on, every RaceNet answer with status 200 or 204 is kept under `%LOCALAPPDATA%\WrcRivalOverlay\racenet-saves`, in one folder per run of SimHub named by the time of the first answer saved. Each answer with a body goes into a numbered file, and `requests.jsonl` lists every answer in order with its time, path, status and file, so a path asked twice is kept twice. The access token is never saved, and a write that fails is logged once and changes nothing else. After each club stage it also fetches the Driver's own splits once the stage board lists the Driver, asking the board again every 30 s, up to 10 more times. Starting the next stage does not stop it, since RaceNet can take until then to list the result. The log then says whether they match the split times the game sent, and lists both when they differ. An "Open folder" button next to it opens the folder. The saved answers hold real names and ids, so they are anonymized before any of them is committed.

The screen also has:

- a line at the top saying the tower is for EA Sports WRC only, in club rally stages and Time Trial
- two cards side by side under Status, above the other settings, each opening with the question that says when it matters. "Driving a club rally? Pick your club." holds the club list, Load my clubs, and the line Load my clubs answers with. "Driving a Time Trial? Pick the surface and the rivals." holds two pairs of buttons, Dry and Wet, then Friends and All players, with the choice in use highlighted. With Time Trial tower off, the Time Trial card is hidden and the club card takes the whole width. Under Time Trial tower, the note tells the Driver to choose the surface and the rivals at the top of the screen
- the RaceNet sign-in button, the signed-in account name and a sign-out button
- the browser source address with a copy button
- a "Reset appearance" button
- a "Preview" button. It opens a window of the plugin's own with the browser source page at half size on a dark background, in a WebView2 profile kept apart from the sign-in window's. The window turns the test tower on while it is open, if it was off, and turns it off again on closing. The test tower also goes out on the browser source meanwhile. The window loads only the plugin's own page and follows a port change.
- a status line
- a banner at the top when a newer release is out, with a link to its page
- an Advanced section, closed each time the screen opens, holding the web server's port
- an About section with links to the GitHub page and its Issues page, the README's not-affiliated note, links to the MIT and SIL Open Font licenses, and the installed version, with the commit it was built from
- a question mark after each setting's name, whose tooltip says what the setting does

The status line states one of: the matched club, rally and stage with the rivals chosen; that the game is not in a club stage or a Time Trial; the Time Trial stage and surface, and "all players" against everyone, with the rivals chosen; that no friend has a time there; that nobody has a time there; that sign-in is needed; that no open rally uses this route; that the match is ambiguous and a club should be pinned; that no driver has finished this stage yet; or the last RaceNet error.

The test tower feeds the page a canned sequence through the same state object: before the first split, each split in turn, the finish, then a pause and repeat. Three made-up rivals are ahead of the Driver going in and three are behind. The rows are the nearest `rivals per side` of them on each side, sorted by Tower order as on a club rally stage after the first. The test tower reads both settings at every step, so a change shows from the next step on.

## Replay host

`replay <recording> <fixtures folder> [--port 8889] [--speed 1]` plays a SimHub recording through the core at the chosen speed, answers RaceNet calls from saved responses in the fixtures folder, and serves the same page and event stream as the plugin. It reads trimmed recordings produced by `fixtures/trim_recording.py`.

It serves two uses: developing the page without the game, and showing the Driver a change before it reaches the gaming PC.

Fixtures are RaceNet responses for one complete rally the Driver drove with SimHub recording, saved from a signed-in browser or by the plugin's Save RaceNet data setting. Splits responses are trimmed to their metadata before they are committed. The repo is public, so before a response is committed every player's display name, `wrcPlayerId` and `ssid`, the club owner's avatar URL, and all club names, club ids, championship ids, event ids, stage ids and leaderboard ids are replaced with placeholders: the Driver is `Driver` and `driverId`, everyone else `Rival07` and `player07` with the same number, and clubs are `Club 01` with numeric placeholder ids such as `10001`. Ids stay letters and digits, as RaceNet's are. Paging cursors are replaced too, since they encode a player id.

## Build, install, update

- The repo holds one solution with the core, the plugin, the replay host and the tests.
- The DLLs the plugin compiles against go in `lib/simhub/`, which git ignores. Its README lists them with their versions and hashes. They come from the official SimHub 9.13.8 installer. If the Driver's SimHub is a different version, the plugin is rebuilt against that SimHub's own files.
- Every change is compiled and tested on the Linux development machine before it is pushed. The plugin project builds there against reference assemblies. Its settings screen and sign-in window run only on Windows.
- `tools/install-from-source.ps1` builds from a clone and installs. Release zips from GitHub are the install path for everyone else. It stops if SimHub is running, pulls the latest code, builds the plugin in release mode, and copies the plugin's files into the SimHub folder. It finds that folder itself and takes a parameter to override it.
- The plugin's version is the git commit it was built from. The release workflow also stamps the tag, such as `v1.0.2`, as its release version. A build from source has no release version.
- A release build asks GitHub for the latest release when SimHub starts and every 12 hours after that. When the latest tag is newer than its own, it raises one Windows notification for that tag, and the settings screen shows a banner with a link to the release page until the Driver updates. Clicking the notification opens the release page too. The tag notified last is kept in `update-notified.txt` in the plugin's data folder, so a SimHub restart does not repeat the notification. A failed check only writes a log line starting `WRC rival tower: Update check:`. Nothing appears on stream. A build from source never checks.

## Testing

- Core logic is written test-first. Stage identification, rival selection and gap calculation are tested against the saved fixtures, including a first stage, a leader, a last-placed driver, a rival without splits, a late-arriving rival and a mismatched split count.
- The RaceNet client is tested against saved responses and against malformed ones.
- The page is checked in a browser against the test tower sequence.
- The plugin shell, sign-in window and install script are checked on the gaming PC.

## Open points

These do not block the start of the build.

| Open point | Settled by |
| --- | --- |
| Whether SimHub is licensed, the plugin's update rate, port permission, Streamlabs transparency and retry behaviour | SimHub and Streamlabs checks on the Driver's PC |
| How restart, pause, penalty and retirement appear in telemetry | Telemetry test recording |
| Whether the sign-in window can renew silently after 24 hours, and whether its session disturbs the Driver's browser or game | The Driver's first day with the sign-in window |
| How soon a result and its splits appear on RaceNet after a finish | The first live trial |
| Whether a board time includes the time penalty | The first live trial with a penalty |
