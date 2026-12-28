using System;
using System.Linq;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using Newtonsoft.Json;
using Xunit;
using static DevDogs.ObsRecorder.Core.Tests.Profiles.Conditions;

namespace DevDogs.ObsRecorder.Core.Tests.Profiles;

/// <summary>
/// The sound actions of conditions.
/// </summary>
public class ConditionSoundTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly FakeFormulas _formulas = new();
    private readonly ConditionList _list = new();

    private string Sounds(ProfileCondition[] conditions, params string[] yes)
    {
        foreach (var name in conditions.SelectMany(c => c.When.Needs()))
        {
            _formulas.Values[name] = yes.Contains(name);
        }

        _list.Use(conditions, takesOver: false, records: false, _start);
        _list.Look(_formulas, _start);
        return string.Join(", ", _list.Sounds());
    }

    private string Dots() => string.Join(" ", _list.Read(_formulas).Select(c => string.Concat(c.InEffect.Select(e => e ? "x" : "."))));

    [Fact]
    public void Sounds_SeveralActive_TheFirstDecidesForEachSourceAndKind()
    {
        var conditions = new[]
        {
            When("[Radio]").And(ActionTypes.Sound, "Game", ActionTypes.Mute),
            When("[Paused]").And(ActionTypes.Sound, "Mic", ActionTypes.Mute).And(ActionTypes.Sound, "Game", ActionTypes.Unmute).And(ActionTypes.Volume, "Game", "-20"),
            Otherwise(null).And(ActionTypes.Sound, "Mic", ActionTypes.Unmute).And(ActionTypes.Volume, "Mic", "-3.5"),
        };

        Sounds(conditions, "Radio", "Paused").Should().Be("Game muted, Mic muted, Game at -20 dB, Mic at -3.5 dB");
        Dots().Should().Be("x x.x .x");
    }

    [Fact]
    public void Sounds_NothingActive_AreLeftAlone() =>
        Sounds([When("[Paused]").And(ActionTypes.Sound, "Mic", ActionTypes.Mute)]).Should().BeEmpty();

    [Fact]
    public void Scene_AConditionWithSoundOnly_LeavesTheSceneToTheNext()
    {
        Sounds([When("[Paused]").And(ActionTypes.Sound, "Mic", ActionTypes.Mute), Otherwise("Road")], "Paused");

        _list.Scene(true).Should().Be("Road");
    }

    [Theory]
    [InlineData(ActionTypes.Sound, "Mic", "")]
    [InlineData(ActionTypes.Sound, "", ActionTypes.Mute)]
    [InlineData(ActionTypes.Sound, " ", ActionTypes.Mute)]
    [InlineData(ActionTypes.Sound, "Mic", "Louder")]
    [InlineData(ActionTypes.Volume, "Mic", "")]
    [InlineData(ActionTypes.Volume, "Mic", "loud")]
    [InlineData(ActionTypes.Volume, "Mic", "26.1")]
    [InlineData(ActionTypes.Volume, "Mic", "-100.5")]
    [InlineData(ActionTypes.Volume, "Mic", "NaN")]
    [InlineData("Lights", "Mic", ActionTypes.Mute)]
    public void ToSound_NotAllOfIt_IsNotUsed(string type, string source, string value)
    {
        var condition = Otherwise(null).And(type, source, value);

        condition.Actions[0].ToSound().Should().BeNull();
        condition.IsUsed().Should().BeFalse();
    }

    [Theory]
    [InlineData("-100", -100)]
    [InlineData("26", 26)]
    [InlineData(" -6.5 ", -6.5)]
    public void ToSound_AVolume_IsRead(string value, double volume) =>
        new ConditionAction { Type = ActionTypes.Volume, Target = " Game ", Value = value }.ToSound()
            .Should().Be(new SoundSetting(SoundKind.Volume, "Game", volume));

    [Fact]
    public void SoundNames_OfAProfile_AreThoseOfUsedActions()
    {
        var profile = new RecordingProfile { Conditions = [Otherwise(null).And(ActionTypes.Sound, "Mic", ActionTypes.Mute).And(ActionTypes.Volume, "Game", "")] };

        profile.SoundNames().Should().Equal("Mic");
    }

    [Fact]
    public void Actions_SavedAndRead_AreTheSame()
    {
        var condition = Otherwise(null).And(ActionTypes.Volume, "Game", "-20").And(ActionTypes.Sound, "Mic", ActionTypes.Mute);

        var read = JsonConvert.DeserializeObject<ProfileCondition>(JsonConvert.SerializeObject(condition))!;

        read.Actions.Select(a => a.ToSound()).Should().Equal(condition.Actions.Select(a => a.ToSound()));
    }
}
