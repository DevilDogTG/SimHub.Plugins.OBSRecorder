using System;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Profiles;

/// <summary>
/// What 1.0.0 did not have: a second profile in the same game, scene rows, a profile without a clock.
/// </summary>
public class ProfileTrackerTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly FakeFormulas _formulas = new();
    private ProfileTracker _tracker = new();
    private double _clock = 100;

    private static RecordingProfile Make(string id, string record = "[Race]", string clock = "Clock", string scene = "Road") => new()
    {
        Id = id,
        Games = ["Game"],
        RecordWhen = new Formula(record),
        PausedWhen = new Formula("[Pause]"),
        Clock = clock,
        Scene = scene,
    };

    /// <summary>Takes a look every tenth of a second while the game goes on.</summary>
    private DriveState Run(RecordingProfile profile, double from, double to, bool process = true)
    {
        var state = DriveState.Nothing;
        for (var at = from; at < to + 0.05; at += 0.1)
        {
            _formulas.Values["Clock"] = _clock += 100;
            state = _tracker.Update(new GameLook("Game", process), profile, _formulas, true, _start.AddSeconds(at));
        }

        return state;
    }

    private DriveState Look(RecordingProfile profile, double at) =>
        _tracker.Update(new GameLook("Game", true), profile, _formulas, true, _start.AddSeconds(at));

    private void Set(object? race, object? pause = null)
    {
        _formulas.Values["Race"] = race;
        _formulas.Values["Pause"] = pause ?? false;
    }

    [Theory]
    [InlineData("Clock")]
    [InlineData("Another clock")]
    [InlineData("")]
    public void Update_OtherProfileThatRecordsToo_GoesOnWithoutAGap(string clock)
    {
        Set(true);
        Run(Make("a"), 0, 2).Should().Be(new DriveState(true, true, false, true));
        _formulas.Values["Another clock"] = 7;

        var b = Make("b", "[Race] = 'x'", clock, "Track");
        _formulas.Others["[Race] = 'x'"] = () => true;
        Look(b, 2.1).Should().Be(new DriveState(true, true, false, true));

        _tracker.Scene.Should().Be("Track");
    }

    [Fact]
    public void Update_OtherProfileThatDoesNotKnowYet_KeepsRecordingForTenSeconds()
    {
        Set(true);
        Run(Make("a"), 0, 2);

        var b = Make("b", "[Not there]");

        Run(b, 2.1, 11.9).OnJob.Should().BeTrue();
        Run(b, 12.2, 12.4).OnJob.Should().BeFalse();
        _tracker.Problem.Should().Contain("Not there");
    }

    [Fact]
    public void Update_OtherProfileThatRecordsNothing_Stops()
    {
        Set(true);
        Run(Make("a"), 0, 2);

        Look(Make("b", ""), 2.1).OnJob.Should().BeFalse();
    }

    [Fact]
    public void Update_SameProfileSavedAgain_KeepsAnswersThatAreGoneForAMoment()
    {
        Set(true);
        Run(Make("a"), 0, 2);
        Set(null);

        Look(Make("a"), 2.1).Should().Be(new DriveState(true, true, false, true));
    }

    [Fact]
    public void Update_OtherProfileWhilePaused_StaysPaused()
    {
        Set(true, true);
        Run(Make("a"), 0, 2).Paused.Should().BeTrue();

        Look(Make("b", clock: "Another clock"), 2.1).Paused.Should().BeTrue();
    }

    [Fact]
    public void Update_SceneRules_TheFirstYesWithASceneCounts()
    {
        Set(true);
        var profile = Make("a");
        profile.SceneRules =
        [
            new SceneRule { When = new Formula("[Race]") }, // an example without a scene
            new SceneRule { When = new Formula("[Kind] = 'Bus'"), Scene = " Bus " },
            new SceneRule { When = new Formula("[Kind] = 'Bus'"), Scene = "Second" },
        ];
        _formulas.Values["Kind"] = "Bus";
        Run(profile, 0, 1);
        _tracker.Scene.Should().Be("Bus");

        _formulas.Values["Kind"] = "Car";
        Look(profile, 1.1);

        _tracker.Scene.Should().Be("Road");
    }

    [Fact]
    public void Update_NoClock_IsPausedByTheFormulaOnly()
    {
        Set(true);
        var profile = Make("a", clock: "");
        Run(profile, 0, 1).Paused.Should().BeFalse();
        Set(true, true);

        Look(profile, 1.1).Paused.Should().BeTrue();
    }

    [Fact]
    public void Update_MidRecordingWithoutAClock_ANoCountsAfterTenSeconds()
    {
        _tracker = new ProfileTracker(midRecording: true);
        Set(false);
        var profile = Make("a", clock: "");

        Run(profile, 0, 9.8).Should().Be(new DriveState(true, true, false, true, Known: false));
        Run(profile, 10, 10.2).Should().Be(new DriveState(true, false, false, true));
    }

    [Fact]
    public void Update_MidRecordingWithSceneRules_LeavesTheSceneUntilItIsKnown()
    {
        _tracker = new ProfileTracker(midRecording: true);
        Set(false);
        var profile = Make("a");
        profile.SceneRules = [new SceneRule { When = new Formula("[Kind] = 'Bus'"), Scene = "Bus" }];
        Run(profile, 0, 1).Known.Should().BeFalse();
        _tracker.Scene.Should().BeNull();

        Set(true);
        _formulas.Values["Kind"] = "Bus";
        Look(profile, 1.1).Known.Should().BeTrue();

        _tracker.Scene.Should().Be("Bus");
    }
}
