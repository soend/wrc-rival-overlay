# Rally Scandia fixtures

One complete club rally the Driver drove with SimHub recording, for the core's tests and the replay host.

- Club 10002, Club 02. Rally Scandia, event id `eventScandia`, class WRC2 (21), six snow stages.
- Driven on 16 October 2026 in a Toyota GR Yaris Rally2, starting at 12:23 UTC.
- The RaceNet responses were saved on 28 November 2026 from a browser signed in as the Driver, after the rally had closed.

## racenet/

`manifest.json` maps each request, as a path relative to `https://web-api.racenet.com/api/`, to the file holding its response body. The replay host can answer a request by looking up its exact path. There are 112 responses:

- `memberships.json`, the Driver's active clubs.
- `club-10002.json`, the club with its current championship and every rally's stages.
- `ss<n>-board-stage.json` and `ss<n>-board-overall.json`, each stage's board with `SortCumulative=false` and `true`. Every board fit on one page of 20.
- `ss<n>-splits-<wrcPlayerId>.json`, the splits of every driver with an id on that stage's board, 98 in all.

Three things were changed from what RaceNet returned:

- In the splits responses, every array directly under `data.player` is set to `null`. These are the 5 Hz trace channels such as `speed`, `position` and `millis`, about 400 KB per response. The API already uses `null` for channels it does not send. `performanceAnalysisMetadata` is untouched, so `sectorTimes`, `sectorMillis` and `lapTime` are all there. `data.rival` was `null` already.
- In the club response, `accessCode` is replaced with `REDACTED`. It is the club's join code.
- Every player's display name, `wrcPlayerId` and `ssid`, the club owner's avatar URL, and all club names, club ids, championship ids, event ids, stage ids and leaderboard ids are replaced with placeholders, as the spec describes. The splits and club files are named after the placeholder ids.

## recording/

`samples.csv.gz` is a SimHub recording cut down by `../trim_recording.py`. It keeps every one of the 168,983 samples at the original rate, about 50 a second, but only the channels the core reads plus `vehicle_speed`. `summary.json` lists the columns, the source file's hash, SimHub's metadata and where each stage starts.

`packet_uid` and `session_start_uid` come from the packet headers, which the converter's own `samples.csv` leaves out. 13,347 samples repeat the previous packet. They are kept, so the duplicate check gets exercised.

The recording holds a shakedown on SS1's route (`stage_shakedown` 1), then SS1 to SS6 in order. Each stage has one session start, so there are no restarts, and the Driver had no penalty or retirement. Restarts, pauses, penalties and retirements will come from the recording the PC checks ticket asks for.

`telemetry.txt.gz` is SS4 as the app would have saved it with Save telemetry on, made from `samples.csv.gz` by `../make_telemetry_save.py`:

```
python3 fixtures/make_telemetry_save.py fixtures/rally-scandia-2026-10/recording/samples.csv.gz fixtures/rally-scandia-2026-10/recording/telemetry.txt.gz --from 1848.935 --to 2374.165
```

It holds the 21,645 samples from SS4's first sample up to SS5's, as 18,204 packets: one `sess` packet with SS4's session start uid, then a `sesu` packet for each sample that does not repeat the one before. Times are the recording's, in whole milliseconds rounded up. The whole rally made 2.3 MB, so only one stage is kept. SS4 is short, at 272 KB, and the tests already have its third split worked out by hand. The save ends 11 seconds after the finish, where the recording does.

## Checked

- All 98 splits responses have `sectorTimes`, and each sum equals the driver's board `time` to the millisecond, including the 16 results with a penalty.
- The Driver's six board times equal `stage_result_time` in the recording.
- The Driver's split durations from RaceNet equal the recording's `stage_previous_split_time` values on every split of every stage.
- The long stages (SS1, SS3, SS5) have 8 splits and the short ones have 4.
- Route ids in the club response match the recording: 89, 95, 88, 96, 87, 98.

## Using these in tests

The responses show the rally as it is now, closed, not as it was while the Driver drove it.

- The event's `status` is 2, and every board lists the Driver. To replay stage identification for stage n, a test or the replay host has to set the status to 1 and drop the Driver's entry, `playerEntry` true, from boards n to 6, setting `isPlayerInLeaderboard` to false.
- The boards hold the final field of 16 to 18 drivers. When the Driver finished each stage there were 10 to 12. Rival picks from these boards will not match what a live overlay would have shown on the day.
- Rival18 has entries on SS5 and SS6 with `leaderboardId` and `wrcPlayerId` both `null`, no splits, and a `time` equal to `timePenalty`, 25:00 and 16:00. They look like times RaceNet fills in for a stage the driver did not drive. The spec says a driver who stops simply drops off later boards, and this case contradicts it. The client has to skip such entries, and they also confirm that `time` includes `timePenalty`.
- `memberships.json` is the list as of 28 November, not 16 October.
