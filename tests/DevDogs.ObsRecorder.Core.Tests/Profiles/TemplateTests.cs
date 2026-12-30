using System;
using System.Collections.Generic;
using System.Linq;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Settings;
using Newtonsoft.Json;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Profiles;

/// <summary>
/// The templates a user starts from. That SimHub's engine answers their formulas like this is shown outside these tests.
/// </summary>
public class TemplateTests
{
    private const string Program = "DDSystemInfoPlugin.Process.myprogram.Running";
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly FakeFormulas _formulas = new();
    private readonly ProfileTracker _tracker = new();
    private double _at;

    /// <summary>What Assetto Corsa tells SimHub.</summary>
    public enum Ac
    {
        Off,
        Replay,
        Live,
        Pause,
    }

    /// <summary>Some seconds of Assetto Corsa, with the flags as SimHub's reader sets them: off the track the last pause stays.</summary>
    private DriveState Play(RecordingProfile profile, Ac status, double seconds = 1)
    {
        var values = _formulas.Values;
        values["Running"] = status is Ac.Live || (status is Ac.Pause && values.GetValueOrDefault("Running") is 1) ? 1 : 0;
        values["Paused"] = status is Ac.Live ? 0 : status is Ac.Pause ? 1 : values.GetValueOrDefault("Paused") ?? 0;
        _formulas.Others[profile.Conditions[0].When.Text] = () => values["Running"] is 0 || values["Paused"] is 1;
        _formulas.Others[profile.Conditions[1].When.Text] = () => false;
        _formulas.Others[profile.Conditions[2].When.Text] = () => values["Running"];
        foreach (var needed in profile.Conditions.SelectMany(c => c.When.Needs()))
        {
            values[needed] = 0;
        }

        var state = DriveState.Nothing;
        for (var end = _at + seconds; _at < end; _at += 0.1)
        {
            state = _tracker.Update(new GameLook("AssettoCorsa", true), profile, _formulas, true, _start.AddSeconds(_at));
        }

        return state;
    }

    [Fact]
    public void AssettoCorsa_OnTheTrack_RecordsUntilTheReplay()
    {
        var profile = ProfileTemplates.AssettoCorsa();

        Play(profile, Ac.Off).Should().Be(new DriveState(true, false, true, true), "it is loading");
        Play(profile, Ac.Live).Should().Be(new DriveState(true, true, false, true));
        Play(profile, Ac.Pause).Should().Be(new DriveState(true, true, true, true));
        Play(profile, Ac.Live).Should().Be(new DriveState(true, true, false, true));
        Play(profile, Ac.Replay).Should().Be(new DriveState(true, false, true, true), "it is not driving, though SimHub does not say paused");
        Play(profile, Ac.Live).Should().Be(new DriveState(true, true, false, true));
        Play(profile, Ac.Pause);
        Play(profile, Ac.Off).Should().Be(new DriveState(true, false, true, true), "the session was left from the pause menu");
    }

    [Fact]
    public void AssettoCorsa_ComesOnTheTrack_StartsWithTheGameAndNotWithThePausedScene()
    {
        var profile = ProfileTemplates.AssettoCorsa();
        Play(profile, Ac.Off, 2);

        var states = Enumerable.Range(0, 10).Select(_ => Play(profile, Ac.Live, 0.1)).ToList();

        // One that is wanted and paused is not started yet (RecordingRulesTests).
        states.FindIndex(s => s is { OnJob: true, Paused: false }).Should().BeInRange(2, 4, "it waits for as long as a pause takes to end");
        Play(profile, Ac.Pause, 0.1).Should().Be(new DriveState(true, true, true, true), "a pause does not wait");
        Play(profile, Ac.Live, 0.1).Should().Be(new DriveState(true, true, true, true), "nor does it end the recording");
    }

    [Fact]
    public void AssettoCorsa_OffTheTrack_HasNoProblemWithTheCarThatIsGone()
    {
        var profile = ProfileTemplates.AssettoCorsa();
        profile.Conditions[1].With(ActionTypes.Scene, "Right");

        Play(profile, Ac.Off, 15);

        _tracker.Problem.Should().BeNull();
        profile.Conditions[1].When.Needs().Should().BeEmpty();
        profile.Conditions[0].When.Needs().Should().Equal(
            ["DataCorePlugin.GameRunning", "DataCorePlugin.GamePaused"], "SimHub leaves the last pause as it was in a replay");
    }

    [Fact]
    public void WithoutGame_AsItIs_NeedsNothingAndRecordsNothing()
    {
        var profile = ProfileTemplates.WithoutGame();

        profile.IsFor(NoGame.Code).Should().BeTrue();
        profile.Conditions[0].When.Needs().Should().BeEmpty("System Info may not be there");
        profile.Conditions[0].When.Text.Should().Contain($"[{Program}]");
    }

    [Fact]
    public void All_NewCopies_AreForOtherGamesAndHaveNoScenes()
    {
        ProfileTemplates.All.Select(t => t.Name).Should().Equal("Trucks", "Assetto Corsa", "No game running", "New profile");
        ProfileTemplates.All.SelectMany(t => t.Games).Should().OnlyHaveUniqueItems();
        ProfileTemplates.All.SelectMany(t => t.SceneNames()).Should().BeEmpty();
        ProfileTemplates.All.Should().OnlyContain(t => t.Conditions.Last().Always && t.Conditions.Count(c => c.Always) == 1);
        ProfileTemplates.All[1].Should().NotBeSameAs(ProfileTemplates.All[1]);
    }

    [Fact]
    public void AddFromTemplate_NoGame_StartsWithTheSceneShownThenUntilNow()
    {
        var settings = new PluginSettings { StoppedScene = "Break" };

        settings.AddFromTemplate(ProfileTemplates.WithoutGame()).SceneNames().Should().Equal("Break");
        settings.AddFromTemplate(ProfileTemplates.AssettoCorsa()).SceneNames().Should().BeEmpty();
        settings.Profiles.Select(p => p.Number).Should().Equal(1, 2);
    }

    [Fact]
    public void Upgrade_ProfileForNoGameFromTheFile_IsStillForIt()
    {
        var settings = new PluginSettings { Form = 1 };
        settings.AddFromTemplate(ProfileTemplates.WithoutGame());

        var read = JsonConvert.DeserializeObject<PluginSettings>(JsonConvert.SerializeObject(settings))!;

        read.Upgrade().Should().Be(SettingsUpgrade.None);
        read.Profiles.Single().Should().BeEquivalentTo(settings.Profiles[0]);
        read.Profiles[0].IsFor(NoGame.Code).Should().BeTrue();
    }
}
