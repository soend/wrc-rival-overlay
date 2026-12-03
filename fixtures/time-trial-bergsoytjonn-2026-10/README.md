# Time Trial fixtures, Bergsøytjønn

One Time Trial run by the Driver and the friends board for the same stage, for the Time Trial tests and the replay host.

## recording/

`samples.csv.gz` is a SimHub recording from 10 October 2026, source SHA-256 `a987f85a2374f08baad097afb588f5631b57d77933b620a005ebadd3fa716157`, cut down by `../trim_recording.py`. It keeps all 16,280 samples.

It is one clean run of Rally Scandia, Bergsøytjønn, route 98, in a Toyota GR Yaris Rally2, class WRC2 (21). `game_mode` is 0 throughout. There is one session start, no restart and no penalty. The splits are 79.590, 48.827, 65.446 and 62.100 s, and `stage_result_time` is 255.963.

## racenet/

Saved on 29 November 2026 from a browser signed in as the Driver. `manifest.json` maps each request path to its file.

- `friends-98-21-dry.json` is the friends board for route 98, WRC2, dry: six entries, the Driver second. Only the player details below were changed.
- `values.json` is RaceNet's values call, used for route names.
- `everyone-98-21-dry.json` is the board of everyone for route 98, WRC2, dry, asked for with `focusOnMe=true` on 2 December 2026: places 17 to 36 of 2,369, the Driver 27th. Player19 and Player24 came with `wrcPlayerId` null but with splits.
- `everyone-98-19-dry.json` is the same call for class 19, WRC, where the Driver has no time: the fastest 20 of 4,778. It is not in the manifest, so tests hand it to the fake transport themselves.
- The paging cursors `next` and `previous` in both are replaced with `next-cursor` and `previous-cursor`, since RaceNet's encode a player id.

The board is seven weeks newer than the recording. The Driver's best on it is 4:00.083 in a Ford Fiesta Rally2, so the recorded 4:15.963 is an older, slower run and never matches the Driver's entry.

## Checked

- Every entry's `splits` sum to its `time` to the millisecond, including Rival07's, which carries a 10 s penalty.
- The wet board for the same route and class answered 204 with no body.
- `MaxResultCount=100` was refused with a 400 saying it must be between 1 and 20. With 2 the call still returned all six entries.

Every player's display name, `wrcPlayerId` and `ssid` is replaced with a placeholder, as the spec describes.
