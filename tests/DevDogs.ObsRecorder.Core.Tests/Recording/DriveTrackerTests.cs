using System;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Recording;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Recording;

public class DriveTrackerTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly DriveTracker _tracker = new();

    private DriveState At(
        double seconds,
        string? game = "ETS2",
        bool process = true,
        bool? job = true,
        double? clock = null,
        bool? sender = null) =>
        _tracker.Update(new DriveReading(game, process, job, clock, sender), _start.AddSeconds(seconds));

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
        _tracker.JobKnown.Should().BeTrue();
        At(11, job: null).OnJob.Should().BeFalse();
        _tracker.JobKnown.Should().BeFalse();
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
        At(0, clock: 500);

        At(0.1, clock: 600).Paused.Should().BeFalse();
        At(0.5, clock: 600).Paused.Should().BeFalse();
        At(0.7, clock: 600).Paused.Should().BeTrue();
        At(0.8, clock: 700).Paused.Should().BeFalse();
    }

    [Theory]
    [InlineData(5.0)]
    [InlineData(9000.0)]
    public void Update_ClockJumpsEitherWay_CountsAsMoving(double next)
    {
        At(0, clock: 500);

        At(1, clock: next).Paused.Should().BeFalse();
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0.0)]
    public void Update_NoClock_IsPaused(double? clock)
    {
        At(0, clock: 500);
        At(0.1, clock: 600);

        At(1, clock: clock).Paused.Should().BeTrue();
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
