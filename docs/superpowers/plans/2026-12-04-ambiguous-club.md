# Ambiguous club rally Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** Fewer ambiguous club rally matches, and a 10-second notice on stream when one stays ambiguous.

**Architecture:** `StageIdentifier` filters tied candidates by the stage before them and remembers the last rally, which the plugin saves. `ClubRallyMode` learns the rally from an ambiguous stage after the finish and asks the tower for a notice. `OverlayState` carries the notice and the page draws it in the tower's corner.

**Tech Stack:** C# (netstandard2.0 core, xUnit tests on net10.0), the overlay page's inline JS and CSS.

**Spec:** `docs/superpowers/specs/2026-12-04-ambiguous-club-design.md`

## Global Constraints

- Notice text: head "Rival tower", body "More than one club fits this stage. Pin your club in SimHub."
- Notice time: from the ambiguous result until the stage ends. Tower on switched off suppresses it. A pin changed mid-stage searches again at once.
- Fixtures use made-up names (repo is public).
- Prose follows the repo's plain style: no em dashes.

## Review Focus

- A remembered rally from an old session must never pick a club whose rally is not among the candidates. Covered by the tie-break only choosing among candidates.
- RaceNet slow to list the previous stage's result: the filter must not drop every candidate. Test in Task 1.
- A board call failing during the filter keeps that candidate. Test in Task 1.
- The notice must disappear on time even when no telemetry events arrive. Test in Task 3.
- An old page with no notice code ignores `notice`. Hidden phase still draws no tower.

---

### Task 1: Filter ties by the stage before, remember the rally

**Files:** Modify `src/WrcRivalOverlay.Core/Stages/StageIdentifier.cs`, `StageIdentification.cs`. Test `tests/WrcRivalOverlay.Core.Tests/StageIdentificationTests.cs`.

**Produces:**
- `public sealed class PreviousRally(string ClubId, string RallyId)` in `Stages`.
- `StageIdentifier(RaceNetClient client, PreviousRally? previousRally = null)`, `event Action<PreviousRally>? PreviousRallyChanged`.
- `StageIdentification.Candidates : IReadOnlyList<StageMatch>` (set when ambiguous).
- `void StageIdentifier.Learn(StageMatch match)`: records the stage finished and makes it the previous club and rally.

Tie order: drop candidates whose previous stage has no Driver result (unless seen finished; keep on a failed call; keep all if all would go), then the previous rally, then the previous club.

Tests: a tie where one rally's previous stage is undriven resolves to the other; a tie where the filter would drop both stays ambiguous; a failed board keeps the candidate; a remembered rally settles a tie and raises nothing new; a remembered rally absent from the candidates does not match; `Learn` makes a later tie resolve; an ambiguous result carries both candidates.

### Task 2: Learn from an ambiguous stage after the finish

**Files:** Modify `src/WrcRivalOverlay.Core/Tower/ClubRallyMode.cs`. Test `tests/WrcRivalOverlay.Core.Tests/RivalTowerTests.cs`.

`AfterFinishAsync` with no match and candidates: fetch each candidate's stage board once, and `Learn` the single one that lists the Driver.

Test: drive an ambiguous stage to the finish with the Driver listed on one candidate's board; the next tie on that rally matches it.

### Task 3: Notice in the overlay state

**Files:** Modify `OverlayState.cs`, `RivalTower.cs`, `StageRun.cs`, `ClubRallyMode.cs`. Tests `OverlayStateTests.cs`, `RivalTowerTests.cs`.

**Produces:** `OverlayState.Notice : string?` (JSON `notice`), `OverlayState.WithNotice(OverlaySource, string notice, OverlayAppearance?, int splitSeq)` with phase hidden. `StageRun.ShowNotice(string text)`.

Tests: JSON of a notice state; an ambiguous stage publishes the notice with the appearance; it stays until the finish or a retirement; pinning mid-stage brings the tower up caught up with the splits passed; Tower on off gives no notice; the next stage start clears it.

### Task 4: The page draws the notice

**Files:** Modify `src/WrcRivalOverlay.Core/Overlay/overlay.html`. Test `OverlayPageTests.cs` if it checks markup.

A `.notice` card positioned by the same `applyAppearance` as the tower, orange head, body text inserted as text. Screenshot through `dev/overlay-harness` with Playwright into `docs/images/tower-notice.png`.

### Task 5: Plugin saves the rally, docs

**Files:** `PluginSettings.cs` (`LastClubId`, `LastRallyId`), `LiveOverlay.cs` (pass `PreviousRally`, expose `Identifier`), `OverlayHost.cs` (save on change), `docs/spec.md`, `README.md` pinning section.
