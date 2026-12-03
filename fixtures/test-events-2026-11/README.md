# Test events recording

The Driver drove this on 29 November 2026 to see how pauses, a restart, penalties and a retirement appear in telemetry. It is one Rally Japan stage, Hokono Lake, route 317, in a Toyota GR Yaris Rally2, driven outside a club, so `game_mode` is 2 throughout. Tests set it to 7.

`samples.csv.gz` is a SimHub recording cut down by `../trim_recording.py`, source SHA-256 `b22ba44f5f588ff695143ca8b9cd2335514069d51e97b0115c9bf7f63123a8fa`. It has the same columns as the Scandia recording and keeps all 25,016 samples.

What it shows, with stage times from `stage_current_time`:

- A pause sends no packets at all. The recording jumps 23 s at 0:37 on the first run, and 14 s at 3:17 and 34 s at 3:41 on the second. The stage clock does not move during a pause.
- A restart from the pause menu sets `stage_result_status` to 3 at 3:49, the value the spec lists for terminal damage. A new `session_start_uid` follows about 8 s later, and the stage clock starts again from 0. The restart is a fresh run on the same route.
- A time penalty is added at once to `stage_current_time`, `stage_result_time` and `stage_result_time_penalty`. The second run got 90 s at 0:53 while the car stood still, then 11 s more at 3:24. The first split after the 90 s penalty, 164.250 s, includes it.
- Retiring from the pause menu sets `stage_result_status` to 4 at 3:41, after the 34 s pause.
- The game sets `stage_previous_split_time` 3 to 5 packets after `stage_progress` passes the split.
