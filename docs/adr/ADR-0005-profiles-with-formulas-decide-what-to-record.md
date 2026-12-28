# ADR-0005: Profiles with formulas decide what to record

**Date:** 2026-12-28
**Status:** accepted
**Deciders:** DevilDogTG (project owner)

## Context
1.0.0 knows Euro Truck Simulator 2 and American Truck Simulator only: which games, which value means *a job*, how a pause is
seen. The same recorder is wanted for racing games and for programs that are no games, with other scenes for other vehicles,
and set up on the page instead of in code.

## Options Considered

### Option A: events that fire OBS actions
- **Pros:** Known from SimHub's own *Controls and events*.
- **Cons:** What ADR-0003 rejected: a lost event leaves the recording wrong until someone notices.

### Option B: profiles with conditions, in SimHub's own profile classes
- **Pros:** Page, import and export exist. Users know them from other plugins.
- **Cons:** They also change the current profile by themselves, and the plugin cannot tell that from the user's pick. They are
  no documented plugin API.

### Option C: profiles with conditions, in the plugin's own list
- **Pros:** One rule for who chooses, with tests. The worker of ADR-0003 stays as it is.
- **Cons:** The page, and later import and export, are the plugin's own work.

## Decision
Option C. A profile says for which games (and which car) it is, when to record, when that is paused, and which scene to show.
What the worker brings about is still one wanted state.

- **Only SimHub's telemetry counts.** The plugin has no logic for a game. What a game lacks, another plugin adds as a property.
- **Who chooses:** the profile that the user picked for this game, else one for the game and car, else one for the game, else
  none. Without a profile nothing is recorded. Each profile says whether a pick stays or ends with the game.
- **A formula has three answers: yes, no and not known.** SimHub's engine takes a value that does not exist as empty, so *not on
  a job* and *Truck Simulator is not loaded yet* look the same, and a recording would be cut at every plugin reload. So the
  plugin first looks whether the values that a formula names exist. While the answer is not known the last one counts for ten
  seconds; after that it is no, and the page says what is missing. A formula that names a value inside `isnull(value, default)`
  says itself what a missing one means.
- **A switch of profile never ends a recording** when the new one wants to record too: the scene changes and the file goes on.
- **No game running is a choice among a profile's games.** Such a profile is in use while SimHub sees no game's process, and from
  there on it is treated like a game. Without one the plugin leaves OBS alone while no game runs, as 1.0.0 did. A game without a
  profile is still a game, so nothing is recorded by surprise. Between a game and no game the recording does end, for three
  seconds, because they are two things to watch; a profile that is for both keeps its file.
- **Without a clock a recording starts once the game goes on,** 0.3 seconds later, so that it does not begin with the paused
  scene. A profile with a clock starts as 1.0.0 did.
- **Formulas are asked in SimHub's update**, as SimHub does with its own: its engine is not made for several threads.
- **A formula cannot read files or the network.** SimHub's engine allows both unless told otherwise, and a profile may come from
  someone else.
- **Templates are copied.** The user owns the copy, and an update of the plugin never changes it.
- **1.0.0's settings become the profile *Trucks*,** with the same scenes, and *Watch only* is switched on once, so that the user
  sees that it still wants the same before it records. 1.0.0's scene settings stay in the file for the way back.

## Consequences
**Easier:** Another game is a profile, not a release. The trucks profile is tested side by side with 1.0.0's logic.
**Harder:** SimHub's formula engine and its editor are no documented plugin API either. When SimHub changes them, formulas are
reported as not working, the text field still works, and the rest of the plugin runs on.
