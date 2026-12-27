# DevDogs OBS Recorder

A [SimHub](https://www.simhubdash.com/) plugin that records Euro Truck Simulator 2 and American Truck Simulator jobs in
[OBS Studio](https://obsproject.com/): it starts, pauses and stops the recording and switches scenes as you drive.

> **In development.** Only test builds so far, on the [releases page](https://github.com/DevilDogTG/SimHub.Plugins.OBSRecorder/releases).

## What it does

| You are | Scene | Recording |
|---|---|---|
| driving on a job | Driving | on |
| on a job, paused, in a menu or loading | Paused | paused |
| driving without a job | Driving | off |
| paused without a job | Paused | off |
| not in a truck game | Nothing to record | off |

- **It corrects itself.** When OBS was closed, restarted or out of reach, the plugin connects again and brings it to what it
  should be doing. SimHub never waits for OBS.
- **It leaves your own recordings alone.** One that you start in OBS is never paused or stopped. One that you stop during a job
  starts again only with the next job.
- **It pauses as soon as the game does**, and goes on once the game has run for 0.3 seconds: loading screens and menus let the
  game run for an instant, which does not belong in the video.
- **Without a game it does nothing.** When you quit the game it goes to the *Nothing to record* scene once, and then OBS is yours.
- **When SimHub closes during a job, the recording goes on,** and the plugin takes the same one up again when SimHub is back.
  SimHub needs some seconds to find the game and hears nothing from a paused one, so until then no recording is started or
  stopped. When the game was closed meanwhile, the recording is stopped after half a minute.

## You need

- SimHub 9.x
- OBS Studio 28 or later (its WebSocket server is built in), on this PC or another one
- [DevDogs Truck Simulator](https://github.com/DevilDogTG/SimHub.Plugins.TruckSimulator), which tells whether a job is under way

## Install

1. Close SimHub.
2. Download `DevDogs.ObsRecorder-<version>.zip` from the
   [releases page](https://github.com/DevilDogTG/SimHub.Plugins.OBSRecorder/releases) and extract it into the SimHub folder,
   usually `C:\Program Files (x86)\SimHub`.
3. Start SimHub and enable **DevDogs OBS Recorder** when it asks.

## Set up

1. In OBS, open **Tools > WebSocket Server Settings**, tick **Enable WebSocket server**, and copy the port and the password.
2. In SimHub, open **OBS Recorder** in the left menu. Enter the PC that runs OBS (`127.0.0.1` for this one), the port and the
   password, and click **Save and connect**. The plugin asks OBS first: with a wrong password nothing is saved and the line below
   says so. When OBS is closed they are saved and checked later. To change them, click **Change**; an empty password keeps the
   saved one.
3. Enter the names of your three scenes, spelled as in OBS. The page says so when OBS does not have one.
4. **Watch only** is on in a new installation: the plugin sends OBS nothing. Drive a little and look at **OBS should be** on the
   page. When that is right, switch **Watch only** off.

If another plugin or SimHub rule controls the recording already, switch it off before you switch **Watch only** off.

**Two PCs:** if a program on the game PC sends the picture to the recording PC, switch on **Only while a program runs here** and
enter its process name without `.exe`, for example `obs64`. Without that program the plugin goes to *Nothing to record*.

### Watch only

While it is on, SimHub's log (`Logs\SimHub.txt` in the SimHub folder, lines with `[OBSRecorder]`) says what the plugin would do and,
three seconds later, whether OBS did the same. The page counts both. That is a safe way to compare it with what you use today.

## When the page says

- **OBS's pause is stuck.** OBS keeps saying *paused*, and neither pauses nor resumes. It can happen when a pause reaches OBS
  while a recording is still stopping, and OBS does not get out of it by itself; its own *Unpause* does not help either. The
  recordings should still run, with the pauses in them. To fix it, restart the OBS that records while no recording runs. The
  message goes when OBS is back.
- **OBS has a recording open that this plugin did not start.** The plugin leaves it alone and records nothing itself. Stop that
  recording in OBS if the plugin should record the job: it starts its own when the game next pauses or goes on.

SimHub's log has both too.

## Properties

| Property | Type | Meaning |
|---|---|---|
| `DDObsRecorderPlugin.Connected` | bool | There is a link to OBS |
| `DDObsRecorderPlugin.Recording` | bool | OBS is recording, not paused |
| `DDObsRecorderPlugin.RecordingPaused` | bool | OBS has a paused recording |
| `DDObsRecorderPlugin.Scene` | text | OBS's scene |
| `DDObsRecorderPlugin.Wanted` | text | What OBS should be doing, for example `Recording on Driving` |
| `DDObsRecorderPlugin.WatchOnly` | bool | *Watch only* is on |
| `DDObsRecorderPlugin.Problem` | text | What is wrong; empty when all is well |

## Password and network

- The password is stored encrypted for your Windows user (Windows DPAPI). It is never shown again and never logged. On another PC
  or for another user you enter it again.
- OBS's WebSocket link itself is not encrypted, though the password is never sent as such. Use it in your own network only.

## Updates

The page looks for a newer release on GitHub the first time it opens in a SimHub session (*Check for updates when this page
opens*) and when you click **Check now**. **Install** downloads it, checks it against GitHub's SHA-256 and replaces the plugin's
files; it runs after **Restart SimHub**. The *Pre-release* channel also offers test builds.

## Build

Needs the .NET 10 SDK, and SimHub installed for the plugin project.

```powershell
dotnet build -c Release
dotnet test tests/DevDogs.ObsRecorder.Core.Tests
./build/New-ReleasePackage.ps1 -Version 1.0.0-dev.1
```

Why things are as they are: [docs/adr](docs/adr).

## Licence

[MIT](LICENSE). Not affiliated with the OBS Project or with SimHub.
