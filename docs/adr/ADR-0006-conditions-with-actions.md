# ADR-0006: A profile is one list of conditions with actions

**Date:** 2026-12-28
**Status:** accepted
**Deciders:** DevilDogTG (project owner)

## Context
In the first test builds of 1.1.0 a profile (ADR-0005) had one formula for recording, one for a pause, a scene for each, and a table of
additional scenes. There could be only one reason to record or to pause, a scene could be set in three places, and each new thing that
OBS can do would have needed fields of its own.

## Options Considered

### Option A: more fields, a table for each thing
- **Pros:** Least change.
- **Cons:** The same condition is typed again for the recording, the scene and what comes later. What wins over what is spread out.

### Option B: a list of events, each with commands in order
- **Pros:** Reads like a script, and does anything.
- **Cons:** What ADR-0003 rejected: a lost or missed event leaves OBS wrong. Every start needs a stop, every pause a resume.

### Option C: a list of conditions, each with the actions that hold while it is active
- **Pros:** One place, one rule. A new kind of action is a row to choose, not a new design. Still one wanted state, so it still corrects
  itself.
- **Cons:** Things that happen once, like a chapter mark, do not fit and will need a kind of their own.

## Decision
Option C.

- **For each thing that is controlled, the uppermost active condition with an action for it decides.** Recording and scene are two such
  things, and so are whether a sound source is muted and how loud it is, for each source by itself.
- **Pause is the one exception:** it only counts while a condition below it wants to record, so a pause alone starts nothing.
- **The last condition, *Otherwise*, is always active** and cannot be moved or deleted.
- **What pauses ends 0.3 seconds late**, as the pause did before: menus and loading let a game run for an instant.
- **Seconds count from when the formula begins to say yes**, and the first answer after a start is no beginning: a value that was
  there before is not news.
- **An action is saved as kind, target and value, all text.** A kind that a version does not know is kept, shown and does nothing, so
  going back to an older version loses nothing.
- **Sound is put back; a scene is not.** When no active condition decides a sound source any more, it gets back what it had before the
  plugin changed it. A scene always has a next one that is right, but a microphone that a pause muted has none, and nobody sees that it
  is still muted. What to put back is saved, so it survives a SimHub that is closed in the pause; after 12 hours it is forgotten. What
  the user has changed meanwhile is not touched.
- **What was put back is put back again when a restarted OBS lost that** (added 2026-12-30). An OBS that does not close properly can come back
  with an older state, and then the microphone is muted though the pause is long over. The plugin looks at what it has put back while the
  link is up, and forgets it when someone changes it. OBS was restarted when it has rendered fewer frames than before; when only the
  link was gone, a muted microphone was muted by the user and stays so.
- **Sound is set when what is wanted for a source changes and on a new link**, not at each change of something else, so that a hand on
  OBS's mixer wins until then. It changes with the scene: after a pause or a stop, before a start or a resume.
- **Only OBS's sound sources.** OBS's protocol has nothing for Windows' output device.
- **A profile for one car only is gone.** A condition can ask for the car.
- **Profiles of the earlier test builds are converted when they are read**, in the order that counted before: pause, additional scenes,
  record, otherwise.

## Consequences
**Easier:** Several reasons to record or to pause. More kinds of action, such as sound, without another page.
**Harder:** The order matters, and the user has to see why something wins: hence the dot at each condition and action.
**Different:** A pause without a scene of its own no longer keeps OBS's scene; the conditions below decide it.
