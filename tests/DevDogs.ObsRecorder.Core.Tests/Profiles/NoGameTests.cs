using System;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Profiles;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Profiles;

public class NoGameTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly NoGame _noGame = new();

    private bool At(double seconds, bool runs = false) => _noGame.IsNow(runs, _start.AddSeconds(seconds));

    [Fact]
    public void IsNow_AfterSimHubsStart_WaitsUntilAGameWouldBeFound()
    {
        At(0).Should().BeFalse();
        At(29.9).Should().BeFalse();

        At(30).Should().BeTrue();
    }

    [Fact]
    public void IsNow_AfterAGame_SaysSoBeforeTheGameCountsAsClosed()
    {
        At(0, runs: true).Should().BeFalse();
        At(0.1).Should().BeFalse();
        At(2.5).Should().BeFalse();

        At(2.6).Should().BeTrue();
        TimeSpan.FromSeconds(2.6).Should().BeLessThan(ProfileTracker.GameGoneAfter);
    }

    [Fact]
    public void IsNow_GameGoneForAMoment_StartsToCountAgain()
    {
        At(0, runs: true);
        At(1);
        At(2, runs: true).Should().BeFalse();

        At(3).Should().BeFalse();
        At(5.4).Should().BeFalse();
        At(5.5).Should().BeTrue();
        At(5.6, runs: true).Should().BeFalse("a game that starts ends it at once");
    }
}
