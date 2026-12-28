using System;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Tests.Release100;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Profiles;

/// <summary>
/// The tests of 1.0.0's tracker, asked of the trucks profile.
/// </summary>
public class TruckProfileTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly RecordingProfile[] _profiles = [TruckGame.Profile()];
    private readonly FakeFormulas _formulas = new();
    private ProfileTracker _tracker = new();

    private DriveState At(
        double seconds,
        string? game = "ETS2",
        bool process = true,
        bool paused = false,
        bool? job = true,
        double? clock = null,
        bool? sender = null)
    {
        foreach (var value in TruckGame.Values(paused, job, clock))
        {
            _formulas.Values[value.Key] = value.Value;
        }

        var profile = ProfileChooser.Choose(_profiles, game, null, null);
        return _tracker.Update(new GameLook(game, process), profile, _formulas, sender ?? true, _start.AddSeconds(seconds));
    }

    /// <summary>Drives for 0.6 seconds, long enough to count as driving; the clock then shows 1100.</summary>
    /// <param name="from">When it begins, in seconds.</param>
    private void Drive(double from)
    {
        for (var i = 0; i <= 5; i++)
        {
            At(from + (i / 10.0), clock: 500 + (i * 100));
        }

        At(from + 0.6, clock: 1100).Paused.Should().BeFalse();
    }

    [Theory]
    [InlineData("ETS2", true)]
    [InlineData("ATS", true)]
    [InlineData("AssettoCorsa", false)]
    [InlineData(null, false)]
    public void Update_Game_OnlyTruckGamesCount(string? game, bool on)
    {
        At(0, game).GameOn.Should().Be(on);
    }

    [Fact]
    public void Update_ProcessGoneForAMoment_GameStaysOn()
    {
        At(0);

        At(2.9, process: false).GameOn.Should().BeTrue();
        At(3.1, process: false).GameOn.Should().BeFalse();
    }

    [Fact]
    public void Update_OtherGameRunning_GameGoesOff()
    {
        At(0);

        At(4, "AssettoCorsa").GameOn.Should().BeFalse();
    }

    [Fact]
    public void Update_JobValueMissing_IsHeldThenUnknown()
    {
        At(0);

        At(9, job: null).OnJob.Should().BeTrue();
        _tracker.Problem.Should().BeNull();
        At(11, job: null).OnJob.Should().BeFalse();
        _tracker.Problem.Should().NotBeNull();
    }

    [Fact]
    public void Update_JobEnds_CountsAtOnce()
    {
        At(0);

        At(0.1, job: false).OnJob.Should().BeFalse();
    }

    [Fact]
    public void Update_ClockNotSeenMoving_IsPaused()
    {
        At(0, clock: 500).Paused.Should().BeTrue();
        At(0.1, clock: 500).Paused.Should().BeTrue();
    }

    [Fact]
    public void Update_ClockMovesThenStands_IsPausedAfterHalfASecond()
    {
        Drive(0);

        At(1.0, clock: 1100).Paused.Should().BeFalse();
        At(1.2, clock: 1100).Paused.Should().BeTrue();
    }

    [Fact]
    public void Update_SimHubSaysPaused_IsPausedAtOnceThoughTheClockMoved()
    {
        Drive(0);

        At(0.7, clock: 1200, paused: true).Paused.Should().BeTrue();
    }

    [Fact]
    public void Update_ClockTicksWhileSimHubSaysPaused_StaysPaused()
    {
        Drive(0);
        At(1, clock: 1100, paused: true);

        At(9, clock: 1200, paused: true).Paused.Should().BeTrue();
        At(9.4, clock: 1300, paused: true).Paused.Should().BeTrue();
    }

    [Fact]
    public void Update_Resumed_CountsOnceItLasts()
    {
        Drive(0);
        At(1, clock: 1100, paused: true);

        At(5.0, clock: 1200).Paused.Should().BeTrue();
        At(5.2, clock: 1300).Paused.Should().BeTrue();
        At(5.35, clock: 1400).Paused.Should().BeFalse();
    }

    [Fact]
    public void Update_ResumedForAnInstantTwice_TheInstantsDoNotAddUp()
    {
        Drive(0);
        At(1, clock: 1100, paused: true);
        At(5.0, clock: 1200).Paused.Should().BeTrue();
        At(5.2, clock: 1300, paused: true).Paused.Should().BeTrue();

        At(5.3, clock: 1400).Paused.Should().BeTrue();
        At(5.5, clock: 1500).Paused.Should().BeTrue();
        At(5.65, clock: 1600).Paused.Should().BeFalse();
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(9000.0)]
    public void Update_ClockJumpsEitherWay_CountsAsMoving(double next)
    {
        At(0, clock: 500);

        At(1, clock: next);
        At(1.3, clock: next).Paused.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    public void Update_NoClock_IsPaused(double? clock)
    {
        Drive(0);

        At(2, clock: clock).Paused.Should().BeTrue();
    }

    [Fact]
    public void Update_NoRecordingWasOpen_IsKnownAtOnce()
    {
        At(0, process: false, job: false).Should().Be(DriveState.Nothing);
        At(1, job: false).Should().Be(new DriveState(true, false, true, true));
    }

    [Fact]
    public void Update_MidJob_NoGameIsBelievedAfterHalfAMinute()
    {
        _tracker = new ProfileTracker(midRecording: true);

        At(0, process: false, job: false).Known.Should().BeFalse();
        At(30, process: false, job: false).Known.Should().BeFalse();
        At(30.1, process: false, job: false).Should().Be(DriveState.Nothing);
    }

    [Fact]
    public void Update_MidJobAndTheGameIsPaused_TheJobIsAssumedForAsLongAsItTakes()
    {
        _tracker = new ProfileTracker(midRecording: true);
        At(0, process: false, job: false);

        At(5, paused: true, job: false).Should().Be(new DriveState(true, true, true, true, Known: false));
        At(3600, paused: true, job: false).Should().Be(new DriveState(true, true, true, true, Known: false));
    }

    [Fact]
    public void Update_MidJobAndTheJobIsOn_IsKnownAtOnce()
    {
        _tracker = new ProfileTracker(midRecording: true);
        At(5, paused: true, job: false);

        At(6, paused: true).Should().Be(new DriveState(true, true, true, true));
    }

    [Fact]
    public void Update_MidJobAndTheJobIsOver_IsKnownOnceTheGameHasGoneOnForTwoSeconds()
    {
        _tracker = new ProfileTracker(midRecording: true);
        At(5, paused: true, job: false, clock: 500);

        At(6, job: false, clock: 600).Should().Be(new DriveState(true, true, true, true, Known: false));
        At(7.9, job: false, clock: 700).OnJob.Should().BeTrue();
        At(8, job: false, clock: 800).Should().Be(new DriveState(true, false, false, true));
    }

    [Fact]
    public void Update_MidJobAndTheGameCloses_IsKnownThen()
    {
        _tracker = new ProfileTracker(midRecording: true);
        At(5, paused: true, job: false);

        At(8, process: false, job: false).Known.Should().BeFalse();
        At(8.1, process: false, job: false).Should().Be(DriveState.Nothing);
    }

    [Theory]
    [InlineData(null, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Update_Sender_CountsOnlyWhenNeeded(bool? running, bool on)
    {
        At(0, sender: running).SenderOn.Should().Be(on);
    }
}
