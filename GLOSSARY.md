# WRC Rival Overlay

Language for a stream overlay that compares a driver's live club rally stage, or Time Trial run, against rivals' finished results from RaceNet.

## Language

**Driver**:
The person driving and streaming, whose live run the overlay follows.
_Avoid_: Player, user

**Club rally**:
An event run inside a RaceNet club, made up of several stages, with one result per driver per stage.
_Avoid_: Championship, event

**Stage**:
A complete timed route within a club rally.

**Split**:
A timed section boundary within a stage, at which RaceNet records each driver's cumulative time.
_Avoid_: Sector, checkpoint

**Overall standings**:
The ranking of drivers in a club rally by cumulative time over the stages completed so far.
_Avoid_: Leaderboard, classification

**Rival**:
A driver the Driver is compared against on the current stage: one of the nearest drivers in the overall standings going into the stage who already has a result with split times on it. On a rally's first stage, one of the fastest drivers on that stage so far. In a Time Trial, one of the drivers nearest the Driver's own best on the friends board or the board of everyone.
_Avoid_: Close-by driver, opponent, neighbour

**Time Trial**:
The game mode where the Driver drives one stage alone for a best time, kept by RaceNet per route, car class and surface.

**Friend**:
A driver on the Driver's RaceNet friends list. In a Time Trial the rivals are friends unless the board of everyone is chosen.

**Friends board**:
RaceNet's list of the best Time Trial times of the Driver and their friends on one route, car class and surface, each with its splits.
_Avoid_: Friends leaderboard

**Board of everyone**:
RaceNet's list of every player's best Time Trial time on one route, car class and surface. The tower holds one page of 20 from it, around the Driver's own best.
_Avoid_: Global leaderboard, world board

**Stage gap**:
The Driver's time minus a rival's recorded time at the same split of the current stage. Negative means the Driver is ahead.
_Avoid_: Delta, split difference

**Overall gap**:
The gap to a rival in the overall standings before the current stage, plus the current stage gap. Signed the same way as the stage gap.
_Avoid_: Rally gap, total gap

**Field**:
The drivers the Driver is placed among on the current stage: the overall standings going into a club rally stage, nobody on a rally's first stage, or the Time Trial board. Every place the tower shows comes from it, and the Driver goes ahead of anyone level with them.
_Avoid_: Standings (when the Time Trial board is meant too), grid
