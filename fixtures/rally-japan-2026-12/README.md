# Rally Japan fixtures

One complete club rally the Driver drove with SimHub recording and the plugin's "Save RaceNet data" setting on, so the RaceNet answers are the ones the plugin got while the rally was being driven.

- Club 10001, Club 01. FORUM8 Rally Japan, the club's third event, `event03`, class WRC2 (21), six dry stages.
- Driven on 4 December 2026 in a Toyota GR Yaris Rally2, starting at 18:22 UTC.
- Made with `../trim_recording.py` and `../make_racenet_fixtures.py`.

## racenet/

`manifest.json` maps each request, as a path relative to `https://web-api.racenet.com/api/`, to the file holding the last answer the plugin got for it. The plugin saved 67 answers, which come to 31 different requests:

- `memberships.json`, the Driver's active clubs.
- `club-10001.json`, the club with its current championship and every rally's stages.
- `board-<lb>-stage.json` and `board-<lb>-overall.json`, each stage's board with `SortCumulative=false` and `true`.
- `splits-<lb>-<wrcPlayerId>.json`, the splits the plugin fetched: the rivals' for each stage, and the Driver's own for SS2 to SS6.

| Stage | Route | Leaderboard |
|---|---|---|
| SS1 Higashino | 316 | `lb014` |
| SS2 Tegano | 315 | `lb015` |
| SS3 Oninotaira | 310 | `lb016` |
| SS4 Habu Dam | 312 | `lb017` |
| SS5 Nenoue Plateau | 314 | `lb018` |
| SS6 Hokono Lake | 317 | `lb013` |

The leaderboard placeholders follow the order the ids first came up in the answers, not the stage order.

Every name and id is replaced as the spec describes, the club's Discord link included, and the splits answers have no trace channels.

## recording/

`samples.csv.gz` is the SimHub recording cut down by `../trim_recording.py`, source SHA-256 `3496d13ef3a8922abd0f71217fab7f8736300ef7d8d7a477d71338a4c3778467`. It keeps all 145,637 samples, 18,782 of which repeat the previous packet. `summary.json` lists the columns, SimHub's metadata and where each stage starts.

The recording holds a shakedown on SS1's route, then SS1 to SS6 in order, with no restarts, penalties or retirements.

## Checked

- The Driver's board time on each stage equals `stage_result_time` in the recording.
- On every stage, the split times the game sent, the one sent with the finish included, add up to `stage_result_time` to the millisecond. The long stages have 8 splits and the short ones 4.
- On SS2 to SS6, those split times equal the Driver's own splits from RaceNet.
- SS1 has no own splits. RaceNet listed the result the same second SS2 started, and the plugin then cancelled the fetch. It no longer does.

## Using these in tests

The boards are as they were when the plugin last asked, during the rally, with 2 to 5 drivers each. The Driver is on every one, since the plugin last asked for each board after the Driver's finish. The event's `status` is 1, still open.
