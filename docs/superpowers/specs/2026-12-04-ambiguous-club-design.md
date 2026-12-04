# Ambiguous club rally: fewer ties, and a warning on stream

## Why

When two or more of the Driver's clubs have an open rally that fits the stage, the tower stays hidden and only the status line on the plugin's screen says why. A streamer is in the game, not on that screen, and an empty corner of the stream looks the same as any moment outside a stage. Most Drivers never find out a club needs pinning.

## Goals

- Leave fewer stages ambiguous, so the warning is rarely needed.
- When one is ambiguous anyway, put a short notice on stream where the tower would be, so the streamer or chat notices, and let a pin fix the current stage.

## Non-goals

- No Windows notification and no SimHub property for dashboards. A fullscreen game hides the first, and few Drivers would set up the second.
- No notice for other reasons the tower hides (sign-in, RaceNet errors, no open stage). The state field can be general enough to carry them later, but this change sends only the ambiguous case.
- No guessing. If the plugin cannot tell the club, it still shows no tower rather than one from the wrong club.

## Anti-goals

- A tie-break that picks the wrong club while the tower looks normal.

## Approaches

The user chose to fix matching first, then add the on-stream card. Two other ways were considered:

- Off-stream alerts only, through a Windows notification and a SimHub property. Viewers see nothing, but the streamer may miss them too, which is the problem.
- An on-stream notice behind a setting. The Drivers who need it most would not know to turn it on.

## Design

### 1. Drop candidates the Driver cannot be on (spec rule 3)

The game makes a Driver drive a club rally's stages in order. **This needs checking in the game before building.** Rule 3 today picks the first stage on the route the Driver has no result on, even when earlier stages of that rally are undriven too.

New tie rule: when several candidates fit, drop any candidate whose previous stage (index - 1) has no result for the Driver on RaceNet and is not in the stages seen finished this run. A result on the previous stage implies all earlier ones, so one board call per candidate is enough. A stage-1 candidate always stays.

The rule applies only when there is a tie, so a single match costs no extra calls. If it would drop every candidate (for example RaceNet is slow to list a result), keep the original tie and fall through to the existing tie-break.

### 2. Learn the club from an ambiguous stage, and remember it across restarts (spec rule 5)

- An ambiguous identification carries its remaining candidates.
- After the finish, `AfterFinishAsync` checks each candidate's stage board for the Driver's entry. When exactly one has it, that club becomes the previous club, and its leaderboard is recorded as finished. It polls once, with the usual retry while RaceNet catches up; no entry means nothing is learned.
- The rally matched last (club and rally id) persists in the plugin's saved settings, not shown on screen, so a SimHub restart keeps it. It is a tie-break among real candidates only, and a closed rally is never a candidate, so an old value cannot pick the wrong club. The club matched last stays in memory only, as before. Saving the club instead was rejected during the build: last week's club could settle a tie between two new rallies and show the wrong rivals with nothing looking amiss.

### 3. Notice on stream

- `OverlayState` gets an optional `notice` with a short text, sent with the hidden phase. Old pages ignore it.
- The page draws the notice in the tower's corner with the tower's appearance (corner, offset, size, panel opacity, highlight edge), as one or two lines. Header "Rival tower", then two lines: "More than one club fits this stage." and "Pin your club in SimHub."
- It shows from the moment identification returns ambiguous until the stage ends by a finish or a retirement. It shows again on each ambiguous stage. "Tower on" switched off suppresses it. The first version showed it for 10 seconds, which a streamer who looks away misses.
- A change of pinned club during a club stage searches the stage again at once, so pinning clears the notice and brings the tower up mid-stage, caught up with the splits passed. Before this a pin applied from the next stage, because the club was only matched at the start.
- The status line text stays as it is.

## Docs

- `docs/spec.md`: rules 3 and 5, the overlay state section, and the line that says nothing appears on stream (it stays true for sign-in).
- `README.md`: the "Pinning a club" section mentions the notice and that the plugin learns the club after the first stage.

## Left to the builder

- Where the previous club is stored and how `StageIdentifier` reads it at start.
- The notice's exact layout, as long as it reads at the tower's size.
- Test names and fixtures (anonymized, per the repo rule).
