# ADR-0002: Talk to OBS with a small client of our own

**Date:** 2026-12-26
**Status:** accepted
**Deciders:** DevilDogTG (project owner)

## Context
OBS Studio 28 and later has a WebSocket server built in (obs-websocket, protocol version 5). The plugin needs nine of its
requests and one event. Everything it ships lands in the SimHub folder, next to the files of other plugins.

## Options Considered

### Option A: a client library from NuGet
- **Pros:** The whole protocol, maintained by others.
- **Cons:** Its DLLs and theirs go into the SimHub folder, where another plugin may bring a different version of the
  same file. How it waits, times out and reconnects is out of our hands, and that is the hard part here.

### Option B: our own client on .NET's `ClientWebSocket`
- **Pros:** No extra DLL. Every request has a time limit, and a broken link ends all that is waiting at once.
- **Cons:** We follow protocol changes ourselves.

### Option C: control another SimHub plugin's OBS actions
- **Pros:** No client at all.
- **Cons:** Fire and forget: no answer, no order, and no way to know what OBS really does.

## Decision
Option B, written from OBS's published protocol. It covers only what the plugin uses and subscribes only to output events.

## Consequences
**Easier:** Two DLLs to install. A hanging OBS costs a time limit, not a thread.
**Harder:** A future protocol version 6 needs work here.
