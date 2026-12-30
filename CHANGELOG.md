# Changelog

All notable changes to this project are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/) and the project uses
[Semantic Versioning](https://semver.org/).

## [Unreleased]

### Added
- **Profiles for any game:** a profile says for which games it is, and what OBS should do in them. A game without a profile is not
  recorded.
- **Conditions with actions:** a profile has a list of as many conditions as you want, each with one of SimHub's own formulas and
  what OBS should do while it says yes: record, pause, not record, show a scene, or change the sound. The upper one wins. A condition can also count for
  some seconds only, for example after a fine. The page shows which ones are active and which actions are in effect.
- **Sound:** a condition can mute or unmute OBS's sound sources and set their volume. When no condition asks for it any more, the plugin
  puts back what it was before.
- **Templates to change:** *Trucks*, for jobs in Euro Truck Simulator 2 and American Truck Simulator; *Assetto Corsa*, for your
  time on the track; *No game running*, for a program that is no game; and an empty one.
- **A profile for when no game runs:** its own scene, and a recording when its formula says so. Going from there into a game and
  back makes a new file each time.
- **Buttons to switch profiles while you play:** next, previous, one for each profile, and one that lets the game choose again.
  The recording goes on in the same file when the new profile records too. Each profile says whether it stays after that.
- **Scenes are chosen from OBS's own list** while it is connected.
- **OFF and ON on top of the page,** with how the plugin is doing beside it. Off ends a recording that the plugin started and
  leaves OBS alone until you turn it on again.
- **Properties** `Profile`, the profile in use, and `Enabled`.
- **Says why nothing is recorded:** when the program of *Only while a program runs here* does not run, and when *Watch only* is on.
- **Says when OBS does not finish a recording.** It is told to stop once, not again and again, and scenes and sound go on meanwhile.
- **A mic that was muted for a pause is unmuted again** also when OBS did not close properly and comes back with it still muted.

### Changed
- **A recording begins when the game goes on.** A job taken or loaded in a menu no longer makes a file that begins there, or one of
  less than a second when you leave it again.
- **Your settings become the profile *Trucks*,** with the same scenes and the same behaviour but for the point above.
- **Watch only is switched on once by the update:** the plugin sends OBS nothing until you have seen that it wants the right
  thing and switch it off.

## [1.0.0] - 2026-12-27

### Added
- **Records your jobs:** while a job is under way in Euro Truck Simulator 2 or American Truck Simulator, OBS records. The
  recording pauses with the game and stops when the job ends. The instants in which a loading screen or a menu lets the game
  run are left out.
- **Switches scenes:** one for driving, one for a paused game, one for when there is nothing to record.
- **Corrects itself:** when OBS was closed, restarted or out of reach, the plugin connects again and brings it to what it
  should be doing. SimHub never waits for OBS. A pause that OBS accepts and does not do is sent again.
- **Survives a SimHub restart:** a recording goes on while SimHub is closed during a job, and is taken up again afterwards.
- **Leaves your recordings alone:** one that you start in OBS is never touched, and one that you stop starts again only with
  the next job.
- **Says when OBS's pause is stuck**, a state in which OBS keeps saying *paused* and neither pauses nor resumes until it is
  restarted. The page says so as soon as it happens, also between two jobs.
- **Says when a recording is not its own:** while a job should be recorded and OBS has a recording open that you started.
- **Watch only**, on in a new installation: sends OBS nothing and logs what the plugin would do, and whether OBS did the same.
- **Only while a program runs here**, for two PCs: records only while the program that sends the game picture runs.
- **Save and connect:** address, port and password are saved together, after OBS has accepted them, and the page says whether
  they are saved and right. The password is kept encrypted for your Windows user.
- **Properties** for dashboards: `Connected`, `Recording`, `RecordingPaused`, `Scene`, `Wanted`, `WatchOnly`, `Problem`.
- **Updates from the plugin page**, on the *Stable* or *Pre-release* channel.
