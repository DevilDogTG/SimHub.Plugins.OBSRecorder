# DevDogs OBS Recorder

A [SimHub](https://www.simhubdash.com/) plugin that records your games in [OBS Studio](https://obsproject.com/): it starts, pauses
and stops the recording, switches scenes and mutes sound sources as you play. When, you say in a profile for each game, with SimHub's values and
formulas. One for jobs in Euro Truck Simulator 2 and American Truck Simulator is ready to use.

## What it does

SimHub's game chooses the profile, and the profile says what OBS should be doing. With the *Trucks* profile:

| You are | Scene of | Recording |
|---|---|---|
| driving on a job | *Otherwise* | on |
| on a job, paused, in a menu or loading | *Paused or loading* | paused |
| driving without a job | *Otherwise* | off |
| paused without a job | *Paused or loading* | off |
| not in a game with a profile | *Nothing to record* | off |

- **It corrects itself.** When OBS was closed, restarted or out of reach, the plugin connects again and brings it to what it
  should be doing. SimHub never waits for OBS.
- **It leaves your own recordings alone.** One that you start in OBS is never paused or stopped. One that you stop yourself
  is not started again before the next one is due, for example with the next job.
- **A file begins when you drive.** A job that you take or load in a menu is recorded from when the game goes on. Leave it in the menu, and
  there is no file.
- **It pauses as soon as the game does**, and goes on once the game has run for 0.3 seconds: loading screens and menus let the
  game run for an instant, which does not belong in the video.
- **Without a game that has a profile it does nothing.** When you quit the game it goes to the
  *Nothing to record* scene once, and then OBS is yours. If you want more, add a profile for *No game running*.
- **When SimHub closes, the recording goes on,** and the plugin takes the same one up again when SimHub is back.
  SimHub needs some seconds to find the game and hears nothing from a paused one, so until then no recording is started or
  stopped. When the game was closed meanwhile, the recording is stopped after half a minute.

## You need

- SimHub 9.x
- OBS Studio 28 or later (its WebSocket server is built in), on this PC or another one
- For the *Trucks* profile: [DevDogs Truck Simulator](https://github.com/DevilDogTG/SimHub.Plugins.TruckSimulator), which tells
  whether a job is under way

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
3. Under **PROFILES**, choose the scenes of *Trucks* in its conditions, or add a profile for another game and say when it records. The scene lists
   hold OBS's own scenes while it is connected. *Nothing to record*, the scene for when the game closes, is under **OBS**.
4. **Watch only** is on in a new installation: the plugin sends OBS nothing. Play a little and look at **OBS should be** on the
   page. When that is right, switch **Watch only** off.

If another plugin or SimHub rule controls the recording already, switch it off before you switch **Watch only** off.

**Two PCs:** if a program on the game PC sends the picture to the recording PC, switch on **Only while a program runs here** and
enter its process name without `.exe`, for example `obs64`. Without that program the plugin goes to *Nothing to record*, and the page
says that this is why.

## Off and on

The switch on top of the page turns the plugin off and on; beside it stands how it is doing. **OFF** ends a recording that the
plugin started, closes the link and leaves OBS alone. A recording that you started in OBS goes on. **ON** connects again: during a
job that starts a new file. It stays as you left it when SimHub restarts.

## Profiles

A profile has a name, the games it is for (SimHub's games, and *No game running*), and a list of **conditions**. A condition is a
formula and what OBS should do while it says yes. For example:

| | Condition | While | Actions |
|---|---|---|---|
| 1 | Paused | `[DataCorePlugin.GamePaused]` | Recording: *Pause*, Scene: *Break*, Sound: *Mic* *Mute* |
| 2 | Fined | the amount of the fine has just changed, for 5 s | Scene: *Fine* |
| 3 | On a job | `[DDTruckPlugin.Job.InProgress]` | Recording: *Record* |
| | Otherwise | | Scene: *Road* |

- **Several can be active at once.** Recording, scene and each sound source are decided apart: for each, the uppermost active condition with
  such an action decides. The arrows change the order. *Otherwise* is always active and always the last.
- **It is no script.** Nothing is sent when a condition begins or ends: the list says what OBS should be doing right now, and the
  plugin sees to it. So there is no condition for *resume* or *stop*. When *Paused* ends, *On a job* counts again and the recording
  goes on; when that ends too, it stops.
- **Recording** can be *Record*, *Pause* or *Do not record*. *Pause* counts only while a condition below it wants to record.
- **Sound** mutes or unmutes a sound source of OBS, and **Volume** sets how loud it is, in dB as in OBS's mixer: 0 is as loud as the
  source is, -20 is quiet. A condition can have as many of these as you want.
- **Sound goes back by itself.** When no active condition decides a source any more, it gets back what it had before the plugin
  changed it: *Paused* mutes the mic, and nothing else is needed to turn it on again. The same when the game closes, when you turn the
  plugin off, and after a SimHub restart. What you change in OBS meanwhile stays as you set it. An OBS that did not close properly may come
  back with the mic still muted from the last pause; the plugin sees that and puts it back too.
- **To change where the sound comes from,** mute one source and unmute another. Windows' own output device is out of OBS's reach, so
  the plugin cannot switch that.
- **for ... s** makes a condition active for that long each time its formula begins to say yes, whatever it says after that. Empty: for
  as long as it says yes.
- **or while this stands still**, for a condition that pauses: a property that moves while the game goes on, for example its clock.
- **The dots:** green is active, or in effect; grey is not. Yellow is a formula that does not work or a scene or
  sound source that OBS does not have. Hold
  the mouse over one to read more.
- **After a button picked it:** stay with this profile for the game, next time too, or let the game choose again when it closes.
- **Formulas are SimHub's own** (NCalc or JavaScript), typed or made in SimHub's editor with the button beside the field.
- **A value that SimHub does not have is not a no.** While a plugin reloads the last answer counts for ten seconds; after that
  the condition is not active and the page says which value is missing. `isnull([value], false)` says yourself what a missing one means.
- **Formulas cannot read files or the network.**
- **Templates are examples to change:** choose one under *New one from a template* and click **Add**. Conditions in it whose scene is
  empty do nothing until you choose one; in *Trucks* those are *Fined* and *Driving a car*. *New profile* is empty.
- **Two profiles for one game**, for example for left-hand and right-hand drive: click **Copy**, change the scene, and switch
  with a button. The recording goes on in the same file when both want to record, and only the scene changes. Without a button the
  upper one in the list is used.

### Example: a scene for five seconds

*Fined* in the *Trucks* template: **for** 5 s, and the formula
`changed(1000, isnull([DataCorePlugin.GameRawData.GamePlay.FinedEvent.Amount], 0)) && isnull([DataCorePlugin.GameRawData.GamePlay.FinedEvent.Amount], 0) > 0`.
`changed(1000, ...)` says yes for a second after a value has changed. Put it first in the formula: SimHub does not ask the second half
while the first says no, and `changed` then misses the first change. A second fine of the same amount is not seen, because the value
stays the same.

### Example: Assetto Corsa

| You are | Active | Recording |
|---|---|---|
| on the track | *On the track* | on |
| on the track, paused | *Paused or not on the track*, *On the track* | paused |
| in a replay, or the game is loading | *Paused or not on the track* | off |

Each time on the track is one file. Leaving the session or watching the replay ends it.

- **Races only:** put `[DataCorePlugin.GameRunning] && [DataCorePlugin.GameData.SessionTypeName] = 'RACE'` in *On the track*. The
  other names are `PRACTICE`, `QUALIFY`, `HOTLAP`, `TIME_ATTACK`, `DRIFT` and `DRAG`.
- **Another scene for right-hand-drive cars:** SimHub does not say where the steering wheel is, so *Right-hand-drive car* names the
  cars: `in(isnull([DataCorePlugin.GameData.CarId], ''), 'ks_toyota_ae86', 'ks_toyota_supra_mkiv')`. Put in your own; SimHub shows the
  id of the car you drive under *Available properties*. Or make a copy of the profile and switch with a button.

### Example: No game running

It is in use while SimHub sees no game: from half a minute after SimHub's start, and a moment after you quit a game. A game without a
profile is still a game. As it comes it shows your *Nothing to record* scene and records nothing.

- **Record a program that is no game:** with [DevDogs System Info](https://github.com/DevilDogTG/SimHub.Plugins.SystemInfo), add
  the program's process name to its watched processes, for example `notepad`, and put the same name in *My program runs* in place
  of `myprogram`: `isnull([DDSystemInfoPlugin.Process.notepad.Running], false)`.
- **Another way:** add the program to SimHub as a custom game and give it a profile of its own.
- **Files:** what is recorded without a game ends when a game starts, and the other way round, so each has its own file. Only a
  profile that is for both goes on in the same one.
- **Buttons** for a profile that is not for *No game running* pick it for the game that SimHub has selected, for when it runs.
- With such a profile the plugin also sets the scene when OBS or SimHub starts. Without one it leaves OBS alone until you play.

### Buttons

The page has a field for each: in the section *BUTTONS*, and for one certain profile in that profile. SimHub lists them under
*Controls and events* too:

| Action | What it does |
|---|---|
| `DDObsRecorderPlugin.NextProfile`, `DDObsRecorderPlugin.PreviousProfile` | The next or previous profile for this game |
| `DDObsRecorderPlugin.AutomaticProfile` | Lets the game choose again |
| `DDObsRecorderPlugin.UseProfile<number>` | That profile. The number stays the same when you rename it. |

### Watch only

While it is on, SimHub's log (`Logs\SimHub.txt` in the SimHub folder, lines with `[OBSRecorder]`) says what the plugin would do and,
three seconds later, whether OBS did the same. The page counts both. That is a safe way to compare it with what you use today.

## When the page says

- **Watch only, nothing is sent to OBS.** *Watch only* is on, so the plugin neither records nor changes a scene. Switch it off under
  *RECORDING*.
- **Not recording, obs64 does not run.** *Only while a program runs here* is on and that program is closed. Start it, or switch the
  setting off.
- **OBS does not finish its recording.** The plugin told OBS to stop and OBS has not done it within ten seconds. Scenes and sound go on, but
  OBS cannot record anything new until it has finished. The message goes by itself when OBS does. If it stays, restart the OBS that
  records, and check its last file: it may be damaged.
- **OBS's pause is stuck.** OBS keeps saying *paused*, and neither pauses nor resumes. It can happen when a pause reaches OBS
  while a recording is still stopping, and OBS does not get out of it by itself; its own *Unpause* does not help either. The
  recordings should still run, with the pauses in them. To fix it, restart the OBS that records while no recording runs. The
  message goes when OBS is back.
- **OBS has a recording open that this plugin did not start.** The plugin leaves it alone and records nothing itself. Stop that
  recording in OBS if the plugin should record: it starts its own when the game next pauses or goes on.

SimHub's log has these too.

## Properties

| Property | Type | Meaning |
|---|---|---|
| `DDObsRecorderPlugin.Connected` | bool | There is a link to OBS |
| `DDObsRecorderPlugin.Recording` | bool | OBS is recording, not paused |
| `DDObsRecorderPlugin.RecordingPaused` | bool | OBS has a paused recording |
| `DDObsRecorderPlugin.Scene` | text | OBS's scene |
| `DDObsRecorderPlugin.Wanted` | text | What OBS should be doing, for example `Recording on Driving` or `Paused on Break, Mic muted`; empty while the plugin is off |
| `DDObsRecorderPlugin.Profile` | text | The profile in use; empty when the game has none |
| `DDObsRecorderPlugin.Enabled` | bool | The plugin is on |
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
./build/New-ReleasePackage.ps1 -Version 1.0.0
```

Why things are as they are: [docs/adr](docs/adr).

## Licence

[MIT](LICENSE). Not affiliated with the OBS Project or with SimHub.
