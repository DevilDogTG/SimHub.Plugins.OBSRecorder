using System;
using System.Linq;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Profiles;
using Xunit;
using static DevDogs.ObsRecorder.Core.Tests.Profiles.Conditions;

namespace DevDogs.ObsRecorder.Core.Tests.Profiles;

/// <summary>
/// What several conditions say together, and for how long.
/// </summary>
public class ConditionListTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly FakeFormulas _formulas = new();
    private readonly ConditionList _list = new();

    private void Use(params ProfileCondition[] conditions)
    {
        foreach (var name in conditions.SelectMany(c => c.When.Needs()))
        {
            _formulas.Values[name] = false;
        }

        _list.Use(conditions, takesOver: false, records: false, _start);
    }

    /// <summary>Sets which properties are yes; the others that were named before are no. Then takes a look.</summary>
    private void Look(double at, params string[] yes)
    {
        foreach (var name in _formulas.Values.Keys.Concat(yes).Distinct().ToList())
        {
            _formulas.Values[name] = yes.Contains(name);
        }

        _list.Look(_formulas, _start.AddSeconds(at));
    }

    private string Says() => (_list.Records ? _list.IsPaused ? "Paused" : "Recording" : "Off") + " on " + (_list.Scene(true) ?? "?");

    /// <summary>For each condition in turn: is it active, and which of its actions decide.</summary>
    private string Dots() => string.Join(" ", _list.Read(_formulas).Select(c =>
        (c.IsActive ? "+" : "-") + string.Concat(c.InEffect.Select(e => e ? "x" : "."))));

    [Fact]
    public void Look_SeveralActive_TheFirstDecidesForItsOwnKindOnly()
    {
        Use(
            When("[Paused]", ActionTypes.Pause, "Break"),
            When("[Fined]", scene: "Fine"),
            When("[Job]", ActionTypes.Record, "Road"),
            Otherwise("Garage", ActionTypes.DoNotRecord));
        Look(-1, "Paused", "Fined", "Job");
        Look(0);

        Look(1, "Fined", "Job");
        (Says(), Dots()).Should().Be(("Recording on Fine", "-.. +x +x. +.."));
        Look(2, "Paused", "Fined", "Job");
        (Says(), Dots()).Should().Be(("Paused on Break", "+xx +. +.. +.."));
        Look(3, "Fined");
        Look(3.5, "Fined");
        (Says(), Dots()).Should().Be(("Off on Fine", "-.. +x -.. +x."));
        Look(4);
        (Says(), Dots()).Should().Be(("Off on Garage", "-.. -. -.. +xx"));
        Look(5, "Paused");
        (Says(), Dots()).Should().Be(("Off on Break", "+.x -. -.. +x."), "there is no recording to pause");
    }

    [Fact]
    public void Look_PauseBelowTheRecording_IsNotReached()
    {
        Use(When("[Race]", ActionTypes.Record), When("[Paused]", ActionTypes.Pause), Otherwise(null));

        Look(1, "Race", "Paused");

        (_list.Records, _list.IsPaused, Dots()).Should().Be((true, false, "+x +. +"));
    }

    [Fact]
    public void Look_DoNotRecordAboveTheRecording_Wins()
    {
        Use(When("[Private]", ActionTypes.DoNotRecord), When("[Job]", ActionTypes.Record), Otherwise(null, ActionTypes.Record));
        Look(0, "Job", "Private");
        _list.Records.Should().BeFalse();

        Look(1);

        _list.Records.Should().BeTrue("the last condition always counts");
    }

    [Fact]
    public void Look_SeveralThatPauseAndRecord_AnyOfThemDoes()
    {
        Use(
            When("[Menu]", ActionTypes.Pause),
            When("[Phone]", ActionTypes.Pause),
            When("[Job]", ActionTypes.Record),
            When("[Race]", ActionTypes.Record));
        Look(0, "Menu", "Phone", "Job", "Race");
        Look(1);
        Look(2, "Race");
        (_list.Records, _list.IsPaused).Should().Be((true, false));

        Look(3, "Race", "Phone");
        (_list.Records, _list.IsPaused).Should().Be((true, true));
        Look(4, "Job");
        Look(4.5, "Job");

        (_list.Records, _list.IsPaused).Should().Be((true, false));
    }

    [Theory]
    [InlineData(ActionTypes.Pause, true)]
    [InlineData(ActionTypes.DoNotRecord, false)]
    public void Look_ConditionEnds_OnlyAPauseLastsAnInstantLonger(string recording, bool lasts)
    {
        Use(When("[Menu]", recording, "Break"), Otherwise("Road", ActionTypes.Record));
        Look(0, "Menu");

        Look(1);
        _list.Scene(true).Should().Be(lasts ? "Break" : "Road");
        Look(1.35);
        _list.Scene(true).Should().Be("Road");
    }

    [Fact]
    public void Look_WithSeconds_IsActiveForThemEachTimeItBegins()
    {
        Use(When("[Fined]", scene: "Fine", seconds: 5), Otherwise("Road"));
        string? At(double at, params string[] yes)
        {
            Look(at, yes);
            return _list.Scene(true);
        }

        At(0).Should().Be("Road");
        At(1, "Fined").Should().Be("Fine");
        At(1.2).Should().Be("Fine", "the formula may say yes for an instant only");
        At(5.9).Should().Be("Fine");
        At(6.1).Should().Be("Road");
        At(10, "Fined").Should().Be("Fine");
        At(14.9, "Fined").Should().Be("Fine");
        At(15.1, "Fined").Should().Be("Road", "it said yes all the time: that is one time");
        At(16);
        At(17, "Fined").Should().Be("Fine");
    }

    [Fact]
    public void Look_WithSecondsAndYesFromTheStart_IsNoBeginning()
    {
        Use(When("[Fined]", scene: "Fine", seconds: 5), Otherwise("Road"));
        _formulas.Values["Fined"] = null; // the game has not told yet
        _list.Look(_formulas, _start);

        Look(1, "Fined");

        _list.Scene(true).Should().Be("Road");
    }

    [Fact]
    public void Use_ConditionMovedAndRenamed_KeepsHowItStands()
    {
        var fined = When("[Fined]", scene: "Fine", seconds: 5);
        Use(When("[Job]", scene: "Road"), fined);
        Look(0);
        Look(1, "Fined");

        var renamed = fined.Copy();
        renamed.Name = "Fine";
        Use(renamed, When("[Job]", scene: "Road"));
        Look(2);

        _list.Scene(true).Should().Be("Fine");
    }

    [Fact]
    public void Read_ActionOfALaterVersion_IsKeptAndDoesNothing()
    {
        var condition = When("[Job]", scene: "Road");
        condition.Actions.Insert(0, new ConditionAction { Type = "Mute", Target = "Mic", Value = "On" });
        Use(condition.Copy());

        Look(0, "Job");

        Dots().Should().Be("+.x");
        condition.Copy().Actions[0].Should().BeEquivalentTo(condition.Actions[0]);
    }

    [Fact]
    public void FindProblem_ConditionWithoutAnActionYet_IsNone()
    {
        Use(When("[Not there]", scene: ""), When("[Nor this]", scene: "Road"));
        _formulas.Values.Clear();

        Look(0);

        _list.FindProblem().Should().StartWith("condition [Nor this]: ").And.Contain("Nor this");
    }
}
