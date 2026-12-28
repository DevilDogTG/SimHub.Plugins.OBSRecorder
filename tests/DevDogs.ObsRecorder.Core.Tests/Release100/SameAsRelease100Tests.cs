using System;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Tests.Profiles;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Release100;

/// <summary>
/// The trucks profile must do what 1.0.0 did. Both get the same random evenings: games opened and closed, pauses, jobs, values
/// that go missing, gaps between two looks.
/// </summary>
public class SameAsRelease100Tests
{
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Update_RandomEvenings_WantsWhatRelease100Wanted(bool midJob)
    {
        var (recording, paused, off, unknown) = (0, 0, 0, 0);
        for (var seed = 0; seed < 400; seed++)
        {
            var random = new Random(seed);
            var old = new DriveTracker(midJob);
            var tracker = new ProfileTracker(midJob);
            RecordingProfile[] profiles = [TruckGame.Profile()];
            var now = new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
            var (game, runs, pause, sender, still) = ("ETS2", random.Next(2) == 0, false, true, false);
            bool? job = false;
            double? clock = null;
            for (var look = 0; look < 600; look++)
            {
                now += random.Next(60) == 0 ? TimeSpan.FromSeconds(random.Next(1, 14)) : TimeSpan.FromMilliseconds(random.Next(60, 160));
                switch (random.Next(70))
                {
                    case 0: runs = !runs; break;
                    case 1: game = new[] { "ETS2", "ATS", "ETS2", "AssettoCorsa", "" }[random.Next(midJob ? 3 : 5)]; break;
                    case 2 or 3: pause = !pause; break;
                    case 4 or 5: still = !still; break;
                    case 6 or 7: job = true; break;
                    case 8: job = false; break;
                    case 9: job = null; break;
                    case 10: sender = !sender; break;
                    case 11: clock = null; break;
                    case 12: clock = 1; break;
                }

                clock = still ? clock : (clock ?? 0) + 100;
                var before = old.Update(new DriveReading(game, runs, pause, job, clock, sender), now);
                var formulas = new FakeFormulas();
                foreach (var value in TruckGame.Values(pause, job, clock))
                {
                    formulas.Values[value.Key] = value.Value;
                }

                var after = tracker.Update(
                    new GameLook(game, runs), ProfileChooser.Choose(profiles, game, null, null), formulas, sender, now);

                var wanted = WantedState.From(before, TruckGame.Scenes);
                WantedState.From(after, new SceneNames(tracker.Scene, "Pause", "Stop")).Should().Be(wanted, "seed {0}, look {1}", seed, look);
                (after.GameOn && after.OnJob).Should().Be(before.GameOn && before.OnJob, "seed {0}, look {1}", seed, look);
                (tracker.Problem is null).Should().Be(!before.GameOn || old.JobKnown, "seed {0}, look {1}", seed, look);
                recording += wanted.Recording == RecordingMode.Recording ? 1 : 0;
                paused += wanted.Recording == RecordingMode.Paused ? 1 : 0;
                off += wanted.Recording == RecordingMode.Off ? 1 : 0;
                unknown += wanted.Known ? 0 : 1;
            }
        }

        // The evenings had some of everything.
        new[] { recording, paused, off, midJob ? unknown : 1000 }.Should().OnlyContain(n => n >= 1000);
    }
}
