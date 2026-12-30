# ADR-0003: One worker brings OBS to a wanted state

**Date:** 2026-12-26
**Status:** accepted
**Deciders:** DevilDogTG (project owner)

## Context
Sending OBS a command per game event ("job started: start recording") goes wrong as soon as one is lost or arrives late:
OBS closed, restarted, slow, or the network gone. The recording then stays wrong until someone notices. Waiting for OBS on
SimHub's threads can also use them up and take SimHub down.

## Options Considered

### Option A: a command per event
- **Pros:** Simple; it is what event rules in SimHub do.
- **Cons:** Never corrects itself. Every event may wait for OBS.

### Option B: a wanted state and one worker
From the game, the job and the pause follows what OBS should be doing: a scene and off, recording or paused. One worker
compares that with what OBS does and takes the next step.
- **Pros:** A lost link heals itself: after it, the comparison starts again. Commands cannot overtake each other. SimHub only
  leaves a note and never waits.
- **Cons:** Needs a rule for when the user takes over.

## Decision
Option B, with these rules:
- The worker acts when the wanted state changes and when the link comes back. In between it leaves OBS alone.
- Without a game it does nothing at a new link.
- It pauses and stops only a recording that it started. That one is remembered over a SimHub restart and known again by its
  length.
- A recording stopped in OBS during a job is not started again until the next job. When the link goes within ten seconds, OBS
  was closing: then it is.
- After a command it waits for OBS to report the change. A start or stop is not sent twice. A pause or resume that is not
  reported within a second is: OBS accepts a pause that comes too soon after a resume and drops it, because its sound has not
  caught up yet, and a second one does no harm. The worker looks at OBS before each, and gives up after ten. When OBS does an
  unreported one after all within ten seconds, the worker looks again whether it is still wanted.
- OBS reports a stop a moment before it has finished the file. Until its status agrees, it accepts a start and drops it, so the
  worker waits for that before it starts the next recording.
- OBS's pause can get stuck: a pause that comes while a recording is stopping sets a flag that no later recording clears, and
  OBS says paused and refuses to resume until it is restarted. OBS shows that flag while nothing is recorded, or by refusing
  to resume what it calls paused. The worker then sends no resume, goes on starting and stopping, and says so.
- SimHub ends a plugin and makes a new one on every game switch, so the worker lives in a holder that bridges ten seconds.
- When SimHub closes, a recording goes on.
- After a SimHub start with the plugin's own recording open, "no game" and "no job" mean nothing at first: SimHub takes some
  seconds to find the game, and gets no data from a paused one. Until a job is reported, the game's clock has gone on for two
  seconds, the game has closed, or none was found in half a minute, the job counts as on, and no recording is started or
  stopped.

**Amended 2026-12-28 (ADR-0005):** the wanted state comes from the profile in use, not from truck logic. Where this text says job,
read: what the profile records.

**Added 2026-12-28, turning it off:** the page has a switch. Off, the worker ends the plugin's own recording, since nobody else
would, and closes the link; the scene and other recordings stay as they are. When OBS is out of reach it tries once and then says
that the recording may still run. Turned on again it goes by what is wanted at that moment, and without a game it leaves OBS alone.

**Added 2026-12-30, after a day of real use:**
- A recording that should be paused and is not open is not started. It starts when the game goes on. Before, a job that was loaded and
  left in the menu made a file of less than a second.
- A stop that OBS has not reported after ten seconds (usually it takes one) is stuck. OBS once did not finish one for 40 minutes and refused
  everything else, and 12 more stops did not help. The worker then sends that recording nothing more, says so, and goes on with scenes
  and sound. It takes up recording again when OBS reports the stop, says that nothing is recorded, or the link is new.

**Watch only** runs all of this but sends nothing: it logs the wanted state and, three seconds later, whether OBS is there. It
is on in a new installation.

## Consequences
**Easier:** Every row of the behaviour is a test. OBS can be closed, restarted or unreachable at any moment.
**Harder:** A SimHub that crashes and stays closed leaves the recording running.
