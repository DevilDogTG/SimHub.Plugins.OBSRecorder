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
/// Which profile is in use: by the game, the car and the buttons.
/// </summary>
public sealed class ProfileSwitchTests : IDisposable
{
    private readonly FakeFormulas _formulas = new();
    private readonly List<RecordingProfile> _profiles =
    [
        Make(1, "Left", ["ETS2"]),
        Make(2, "Right", ["ETS2"], stays: false),
        Make(3, "Race", ["AC"]),
        Make(4, "Race in a GT", ["AC"], "gt3"),
        Make(5, "Anywhere", []),
    ];

    private IReadOnlyList<ProfilePick> _kept = [];
    private RecorderHost? _host;
    private DateTime _now = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    public void Dispose() => _host?.Dispose();

    private static RecordingProfile Make(int number, string name, List<string> games, string car = "", bool stays = true) => new()
    {
        Id = "id" + number,
        Number = number,
        Name = name,
        Games = games,
        Car = car,
        RecordWhen = new Formula("[On]"),
        Scene = name,
        StaysAfterButton = stays,
    };

    /// <summary>Starts SimHub, with what it kept when it last ran.</summary>
    private RecorderHost Start()
    {
        _host?.Dispose();
        _host = new RecorderHost(
            new HostSettings(TruckGame.Options(new ObsEndpoint("", 4455, "")), null, _profiles, "Stop"),
            null,
            _ => { },
            new ProfilePicks(_kept, picks => _kept = picks),
            new Quiet(),
            _ => true);
        return _host;
    }

    /// <summary>Some seconds in a game, or beside one that does not run.</summary>
    private string? Play(string? game, double seconds = 1, bool runs = true, string? car = null)
    {
        _formulas.Values["On"] = true;
        for (var i = 0; i <= seconds * 10; i++)
        {
            _now = _now.AddSeconds(0.1);
            _host!.Observe(new GameLook(game, runs, car), _formulas, _now);
        }

        return _host!.Profile?.Name;
    }

    [Theory]
    [InlineData("ETS2", null, "Left")]
    [InlineData("ets2", null, "Left")]
    [InlineData("AC", null, "Race")]
    [InlineData("AC", "gt3", "Race in a GT")]
    [InlineData("AC", "f1", "Race")]
    [InlineData("FH6", null, null)]
    [InlineData("", null, null)]
    [InlineData(null, null, null)]
    public void Observe_GameAndCar_ChooseTheProfile(string? game, string? car, string? name)
    {
        Start();

        Play(game, car: car).Should().Be(name);

        _host!.Drive.GameOn.Should().Be(name is not null);
        _host.Worker.Status.Wanted.Should().Be(name is null
            ? new WantedState(false, "Stop", RecordingMode.Off)
            : new WantedState(true, name, RecordingMode.Recording));
    }

    [Fact]
    public void Observe_CarGoneInAMenu_KeepsItsProfile()
    {
        Start();
        Play("AC", car: "gt3");

        Play("AC", car: "").Should().Be("Race in a GT");
        Play("AC", car: "f1").Should().Be("Race");
    }

    [Fact]
    public void PickNext_InAGame_GoesRoundItsOwnProfilesAndKeepsRecording()
    {
        var host = Start();
        Play("ETS2");

        var names = new[] { 1, 1, -1 }.Select(step =>
        {
            host.PickNext(step);
            Play("ETS2", 0);
            host.Worker.Status.Wanted.Recording.Should().Be(RecordingMode.Recording);
            return host.Profile!.Name;
        }).ToList();

        names.Should().Equal("Right", "Left", "Right");
        host.IsPicked.Should().BeTrue();
    }

    [Fact]
    public void Pick_ByNumber_WorksInAnyGameUntilAutomaticIsPicked()
    {
        var host = Start();
        Play("FH6").Should().BeNull();

        host.Pick(5);
        Play("FH6").Should().Be("Anywhere");
        host.Drive.OnJob.Should().BeTrue();
        host.Pick(99);
        Play("FH6").Should().Be("Anywhere", "there is no profile 99");
        host.Pick(null);

        Play("FH6").Should().BeNull();
        _kept.Should().BeEmpty();
    }

    [Fact]
    public void Pick_ProfileThatStays_IsThereAgainNextTime()
    {
        Start().Pick(5);
        Play("ETS2").Should().Be("Left", "without a game there is nothing to pick for");
        _host!.Pick(5);
        Play("ETS2").Should().Be("Anywhere");
        Play("ETS2", 5, runs: false);
        Play("ETS2").Should().Be("Anywhere");

        Start();

        Play("ETS2").Should().Be("Anywhere");
        Play("AC").Should().Be("Race", "it was picked for the other game");
    }

    [Fact]
    public void Pick_ProfileThatDoesNotStay_GoesWhenTheGameCloses()
    {
        Start();
        Play("ETS2");
        _host!.Pick(2);
        Play("ETS2").Should().Be("Right");
        Play("ETS2", 2, runs: false).Should().Be("Right", "the game may only be gone for a moment");

        Play("ETS2", 5, runs: false).Should().Be("Left");
    }

    [Fact]
    public void Pick_ProfileThatDoesNotStay_GoesWhenAnotherGameStarts()
    {
        Start();
        Play("ETS2");
        _host!.Pick(2);
        Play("ETS2");

        Play("AC").Should().Be("Race");

        _kept.Should().BeEmpty();
    }

    [Fact]
    public void Pick_BeforeTheGameStarts_CountsForIt()
    {
        Start();
        Play("ETS2", 40, runs: false);
        _host!.Pick(2);

        Play("ETS2", 60, runs: false).Should().Be("Right");
        Play("ETS2", 5).Should().Be("Right");
    }

    [Fact]
    public void Start_SimHubRestartedInTheGame_KeepsAPickThatDoesNotStay()
    {
        Start();
        Play("ETS2");
        _host!.Pick(2);
        Play("ETS2");

        Start();

        Play("ETS2", 5, runs: false).Should().Be("Right");
        Play("ETS2", 60).Should().Be("Right");
    }

    [Fact]
    public void Start_GameClosedWhileSimHubWasAway_ForgetsAPickThatDoesNotStay()
    {
        _kept = [new ProfilePick("ETS2", "id2"), new ProfilePick("AC", "deleted"), new ProfilePick("FH6", "id5")];
        Start();

        Play("ETS2", 29, runs: false).Should().Be("Right");
        Play("ETS2", 2, runs: false).Should().Be("Left");

        _kept.Should().Equal(new ProfilePick("FH6", "id5"));
    }

    [Fact]
    public void Configure_ProfileDeletedWhilePicked_FallsBackToTheGame()
    {
        var host = Start();
        Play("ETS2");
        host.Pick(2);

        host.Configure(new HostSettings(TruckGame.Options(new ObsEndpoint("", 4455, "")), null, _profiles.Where(p => p.Number != 2).ToList(), "Stop"));

        Play("ETS2").Should().Be("Left");
        host.IsPicked.Should().BeFalse();
    }

    [Fact]
    public void Show_ProfileNotInUse_ReadsItsFormulas()
    {
        var host = Start();
        host.Show(_profiles[2]);
        Play("ETS2");

        host.Readout!.Record.Yes.Should().BeTrue();
        host.Show(null);
        Play("ETS2");

        host.Readout.Should().BeNull();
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
