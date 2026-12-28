using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Hosting;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Tests.Profiles;
using DevDogs.ObsRecorder.Core.Tests.Release100;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Hosting;

/// <summary>
/// A profile for the time when no game runs, and the way from there into a game and back.
/// </summary>
public sealed class NoGameProfileTests : IDisposable
{
    private readonly FakeFormulas _formulas = new();
    private readonly List<WantedState> _wanted = [];
    private readonly List<RecordingProfile> _profiles =
    [
        Make(1, "Trucks", ["ETS2"], "[Job]"),
        Make(2, "Desk", [NoGame.Code], "[Program]"),
    ];

    private IReadOnlyList<ProfilePick> _kept = [];
    private RecorderHost? _host;
    private DateTime _now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    public NoGameProfileTests() => Set(false, false);

    public void Dispose() => _host?.Dispose();

    private static RecordingProfile Make(int number, string name, List<string> games, string record, bool stays = true) => new()
    {
        Id = "id" + number,
        Number = number,
        Name = name,
        Games = games,
        Conditions = [Conditions.When(record, ActionTypes.Record), Conditions.Otherwise(name)],
        StaysAfterButton = stays,
    };

    private void Set(bool job, bool program) => (_formulas.Values["Job"], _formulas.Values["Program"]) = (job, program);

    private RecorderHost Start() => _host = new RecorderHost(
        new HostSettings(TruckGame.Options(new ObsEndpoint("", 4455, "")), null, _profiles, "Stop"),
        null,
        _ => { },
        new ProfilePicks(_kept, picks => _kept = picks),
        new Quiet(),
        _ => true);

    /// <summary>Some seconds in which SimHub has a game selected that runs or not; notes each thing OBS should do.</summary>
    private string? Play(double seconds, string? game = null, string selected = "ETS2")
    {
        for (var i = 0; i < seconds * 10; i++)
        {
            _now = _now.AddSeconds(0.1);
            _host!.Observe(new GameLook(game ?? selected, game is not null), _formulas, _now);
            var wanted = _host.Worker.Status.Wanted;
            if (_wanted.LastOrDefault() != wanted)
            {
                _wanted.Add(wanted);
            }
        }

        return _host!.Profile?.Name;
    }

    [Fact]
    public void Observe_NoGameSinceSimHubsStart_UsesItAfterHalfAMinute()
    {
        Start();
        Play(29);
        _host!.Drive.GameOn.Should().BeFalse("a game that runs may not have been found yet");

        Play(3).Should().Be("Desk");

        _host.Playing.Should().Be(NoGame.Code);
        _host.Worker.Status.Wanted.Should().Be(new WantedState(true, "Desk", RecordingMode.Off));
    }

    [Fact]
    public void Observe_FormulaSaysYesWithoutAGame_Records()
    {
        Start();
        Play(32);

        Set(false, true);
        Play(1);

        _host!.Worker.Status.Wanted.Should().Be(new WantedState(true, "Desk", RecordingMode.Recording));
    }

    [Fact]
    public void Observe_GameCloses_GoesStraightToItsScene()
    {
        Start();
        Play(5, "ETS2").Should().Be("Trucks");
        _wanted.Clear();

        Play(10).Should().Be("Desk");

        _wanted.Select(w => w.Scene).Where(s => s is not null).Distinct().Should().Equal("Trucks", "Desk");
        _wanted.Should().OnlyContain(w => w.Recording == RecordingMode.Off);
    }

    [Fact]
    public void Observe_NoProfileForIt_LeavesObsAloneAsBefore()
    {
        _profiles.RemoveAt(1);
        Start();

        Play(40).Should().Be("Trucks", "SimHub's selected game chooses");

        _host!.Playing.Should().Be("ETS2");
        _wanted.Should().OnlyContain(w => !w.Active && w.Recording == RecordingMode.Off);
    }

    [Fact]
    public void Observe_GameWithoutAProfile_IsStillAGame()
    {
        Start();
        Set(false, true);
        Play(32);

        Play(5, "FH6", "FH6").Should().BeNull();

        _host!.Worker.Status.Wanted.Should().Be(new WantedState(false, "Stop", RecordingMode.Off));
    }

    [Fact]
    public void Observe_BothWantToRecord_MakesAFileForEach()
    {
        Start();
        Set(true, true);
        Play(32);
        _host!.Worker.Status.Wanted.Recording.Should().Be(RecordingMode.Recording);

        // A game that starts is seen at once, one that closed after 2.6 seconds; then nothing is recorded for three.
        foreach (var (game, scene, offUntil) in new[] { ("ETS2", "Trucks", 2.8), (null, "Desk", 5.4) })
        {
            _wanted.Clear();
            Play(offUntil, game);
            _wanted.Last().Should().Be(new WantedState(true, scene, RecordingMode.Off), "the file before ends first");
            Play(1, game);
            _wanted.Last().Should().Be(new WantedState(true, scene, RecordingMode.Recording));
            Play(3, game);
        }
    }

    [Fact]
    public void Observe_OneProfileForBoth_KeepsItsFile()
    {
        _profiles[1].Games.Add("AC");
        Start();
        Set(false, true);
        Play(32);
        _wanted.Clear();

        Play(5, "AC", "AC").Should().Be("Desk");
        Play(5, selected: "AC").Should().Be("Desk");

        _wanted.Should().Equal(new WantedState(true, "Desk", RecordingMode.Recording));
    }

    [Fact]
    public void Pick_ProfileOfAGameWhileNoneRuns_CountsWhenItStarts()
    {
        _profiles.Add(Make(3, "Trucks RHD", ["ETS2"], "[Job]"));
        var host = Start();
        Play(32);

        host.Pick(3);
        Play(5).Should().Be("Desk", "that one is for a game");
        host.IsPicked.Should().BeFalse();

        Play(5, "ETS2").Should().Be("Trucks RHD");
        host.IsPicked.Should().BeTrue();
        Play(5);
        host.Pick(null);

        Play(5, "ETS2").Should().Be("Trucks");
        _kept.Should().BeEmpty();
    }

    [Fact]
    public void Pick_AnotherProfileForNoGame_IsUsedAtOnceAndEndsWithAGameWhenItDoesNotStay()
    {
        _profiles.Add(Make(3, "Sofa", [NoGame.Code], "", stays: false));
        var host = Start();
        Play(32);

        host.PickNext(1);
        Play(1).Should().Be("Sofa");
        host.IsPicked.Should().BeTrue();
        Play(5, "ETS2").Should().Be("Trucks");

        Play(5).Should().Be("Desk");
        _kept.Should().BeEmpty();
    }

    private sealed class Quiet : IRecorderLog
    {
        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }
    }
}
