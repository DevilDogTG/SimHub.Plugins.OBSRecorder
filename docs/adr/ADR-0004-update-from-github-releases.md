# ADR-0004: Update the plugin from its GitHub releases

**Date:** 2026-12-26
**Status:** accepted
**Deciders:** DevilDogTG (project owner)

## Context
Every DevDogs plugin updates itself from its page in SimHub. This repo is public, so its releases can be read without
signing in. SimHub locks the DLLs it has loaded.

## Options Considered

### Option A: a link to the release page
- **Pros:** No code.
- **Cons:** Close SimHub, unzip, copy, start again, for every version.

### Option B: check and install from the page, as DevDogs Web Devices does
- **Pros:** Tried in the other plugins; the code is taken over from there.
- **Cons:** The plugin writes into the SimHub folder.

## Decision
Option B. The page looks for a newer release the first time it opens in a SimHub session (a setting) and on **Check now**, on
the *Stable* or *Pre-release* channel. It installs only on a click: download, check the size and SHA-256 that GitHub gives,
take only the files named in `UpdatePackage.AllowedFiles`, and swap them in by renaming, with a way back when one fails. The new
version runs after **Restart SimHub**.

## Consequences
**Easier:** One click per version.
**Harder:** A file added to the package must be on the list in the release before it, or that release installs by hand.
**Follow-up:** The first version is installed by hand.
