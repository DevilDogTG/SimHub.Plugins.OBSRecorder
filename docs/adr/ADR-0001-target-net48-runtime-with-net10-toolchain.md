# ADR-0001: Target the .NET Framework 4.8 runtime, build with the .NET 10 SDK

**Date:** 2026-12-26
**Status:** accepted
**Deciders:** DevilDogTG (project owner)

## Context
SimHub loads plugins into its own process, a 32-bit .NET Framework 4.8 program. What decides when to record, and the
talk with OBS, should be testable without SimHub, OBS or a game.

## Options Considered

### Option A: net48 plugin + netstandard2.0 Core, built with the modern SDK
- **Pros:** Core is tested on `net10.0`; one toolchain with the other DevDogs plugins; current C#.
- **Cons:** Needs the .NET Framework 4.8 targeting pack; Core is limited to `netstandard2.0` APIs.

### Option B: a single net48 project
- **Pros:** The shape of most SimHub samples.
- **Cons:** Logic that touches SimHub types is hard to test.

## Decision
Option A. The plugin project holds only what needs SimHub, WPF or Windows; everything else is in Core.

## Consequences
**Easier:** The whole recorder is tested against a stand-in for OBS in seconds.
**Harder:** Tests run on another runtime than SimHub does, so what depends on the runtime (WebSocket, threads) is also
tried on 32-bit .NET Framework before a release.
**Follow-up:** Newtonsoft.Json is compiled against but never shipped: SimHub provides it.
