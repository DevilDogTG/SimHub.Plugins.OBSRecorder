using System;
using System.Linq;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Settings;
using Newtonsoft.Json;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Settings;

public class PluginSettingsTests
{
    [Fact]
    public void Defaults_NewUser_WatchOnlyWithoutAnAddress()
    {
        var settings = new PluginSettings();

        settings.WatchOnly.Should().BeTrue();
        settings.ToHost("").Options.Endpoint.Host.Should().BeEmpty();
        settings.RequiredProcess().Should().BeNull();
    }

    [Fact]
    public void Json_SavedAndRead_IsTheSame()
    {
        var own = new OwnRecording(new DateTime(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc), TimeSpan.FromMinutes(5));
        var sound = new ChangedSound(SoundKind.Volume, "Game", -6.5, -20, own.StartedAtUtc);
        var saved = JsonConvert.SerializeObject(new PluginSettings { Host = "pc", WatchOnly = false, Own = own, ChangedSounds = [sound] });

        var read = JsonConvert.DeserializeObject<PluginSettings>(saved)!;

        read.Host.Should().Be("pc");
        read.WatchOnly.Should().BeFalse();
        read.Own.Should().Be(own);
        read.ChangedSounds.Should().Equal(sound);
    }

    [Theory]
    [InlineData(true, "obs64", "obs64")]
    [InlineData(true, " OBS64.EXE ", "OBS64")]
    [InlineData(true, " ", null)]
    [InlineData(false, "obs64", null)]
    public void RequiredProcess_AnyInput_IsANameOrNone(bool needed, string typed, string? name)
    {
        new PluginSettings { NeedsSender = needed, SenderProcess = typed }.RequiredProcess().Should().Be(name);
    }

    /// <summary>A settings file as 1.0.0 wrote it.</summary>
    private const string Release100 = """
        {"Host":"pc","Port":4455,"ProtectedPassword":"x","DrivingScene":"My road","PausedScene":"My break","StoppedScene":"The end",
        "WatchOnly":false,"NeedsSender":true,"SenderProcess":"obs64","CheckForUpdates":true,"UpdateChannel":1,"Own":null}
        """;

    [Fact]
    public void Upgrade_SettingsOfRelease100_BecomeTheTrucksProfileInWatchOnly()
    {
        var settings = JsonConvert.DeserializeObject<PluginSettings>(Release100)!;

        settings.Upgrade().Should().Be(SettingsUpgrade.Profile);

        var profile = settings.Profiles.Should().ContainSingle().Subject;
        (profile.Name, profile.Number).Should().Be(("Trucks", 1));
        profile.SceneNames().Should().Equal("My break", "My road");
        profile.Games.Should().Equal("ETS2", "ATS");
        profile.Conditions.Single(c => c.Says(ActionTypes.Recording) == ActionTypes.Record).When.Text.Should().Be("[DDTruckPlugin.Job.InProgress]");
        settings.WatchOnly.Should().BeTrue();
        (settings.Host, settings.NeedsSender, settings.StoppedScene).Should().Be(("pc", true, "The end"));
        settings.ToHost("").Options.Scenes.Should().BeEquivalentTo("My road", "My break", "The end");
    }

    [Fact]
    public void Upgrade_AgainAfterSaving_ChangesNothingAndKeepsWatchOnlyOff()
    {
        var settings = JsonConvert.DeserializeObject<PluginSettings>(Release100)!;
        settings.Upgrade();
        settings.WatchOnly = false;
        settings.Profiles[0].Conditions[0].When = new Formula("return true;", JavaScript: true, Setup: "var a;");
        settings.Picks.Add(new ProfilePick("ETS2", settings.Profiles[0].Id));

        var read = JsonConvert.DeserializeObject<PluginSettings>(JsonConvert.SerializeObject(settings))!;

        read.Upgrade().Should().Be(SettingsUpgrade.None);
        read.WatchOnly.Should().BeFalse();
        read.Should().BeEquivalentTo(settings);
        Formula.None.Text.Should().BeEmpty("the file must not be read into the formula that all share");
    }

    /// <summary>A profile as 1.1.0-dev.4 wrote it.</summary>
    private const string Dev4 = """
        {"Form":1,"WatchOnly":false,"StoppedScene":"End","Profiles":[{"Id":"a","Number":3,"Name":"Mine","Games":["ETS2"],"Car":"",
        "RecordWhen":{"Text":"[DDTruckPlugin.Job.InProgress]","JavaScript":false,"Setup":null},"PausedWhen":{"Text":"[P]","JavaScript":false,"Setup":null},
        "Clock":"T","Scene":"Road","PausedScene":"Break","SceneRules":[{"When":{"Text":"[Car]","JavaScript":true,"Setup":"x"},"Scene":"Car"},
        {"When":{"Text":"","JavaScript":false,"Setup":null},"Scene":""}],"StaysAfterButton":false}]}
        """;

    [Fact]
    public void Upgrade_ProfileOfAnEarlierTestBuild_GetsConditionsInTheOrderThatCounted()
    {
        var settings = JsonConvert.DeserializeObject<PluginSettings>(Dev4)!;

        settings.Upgrade().Should().Be(SettingsUpgrade.Conditions);

        var profile = settings.Profiles.Should().ContainSingle().Subject;
        (profile.Id, profile.Number, profile.Name, profile.StaysAfterButton, settings.WatchOnly).Should().Be(("a", 3, "Mine", false, false));
        profile.Conditions.Select(c => (c.Name, c.When.Text, c.StandsStill, c.Says(ActionTypes.Recording), c.Says(ActionTypes.Scene))).Should().Equal(
            ("Paused", "[P]", "T", "Pause", "Break"),
            ("Car", "[Car]", "", null, "Car"),
            ("Another scene", "", "", null, null),
            ("On a job", "[DDTruckPlugin.Job.InProgress]", "", "Record", null),
            ("Otherwise", "", "", null, "Road"));
        profile.Conditions[1].When.Should().Be(new Formula("[Car]", JavaScript: true, Setup: "x"));

        var saved = JsonConvert.SerializeObject(settings);
        saved.Should().NotContainAny("RecordWhen", "PausedWhen", "SceneRules", "Clock");
        var read = JsonConvert.DeserializeObject<PluginSettings>(saved)!;
        read.Upgrade().Should().Be(SettingsUpgrade.None);
        read.Should().BeEquivalentTo(settings);
    }

    [Fact]
    public void Upgrade_FileWithGaps_FillsThem()
    {
        var settings = JsonConvert.DeserializeObject<PluginSettings>(
            """{"Form":1,"Profiles":[null,{"Name":null,"Games":null,"Conditions":[null,{"When":{"Text":null},"Seconds":-1,"Actions":null},{"When":null,"Actions":[null,{"Type":null}]}]}],"Picks":null}""")!;

        settings.Upgrade();

        var profile = settings.Profiles.Should().ContainSingle().Subject;
        profile.Id.Should().NotBeEmpty();
        profile.Conditions.Should().HaveCount(3).And.OnlyContain(c => c.When == Formula.None && !c.IsUsed() && c.Seconds == 0);
        profile.Conditions.Select(c => c.Always).Should().Equal(false, false, true);
        settings.ToHost("").Profiles.Should().ContainSingle();
    }

    [Fact]
    public void Add_AfterTheLastWasDeleted_GivesANumberThatWasNeverUsed()
    {
        var settings = new PluginSettings();
        settings.Upgrade();
        var second = settings.Add(settings.Profiles[0]);
        settings.Profiles.Remove(second);

        var third = settings.Add(settings.Profiles[0]);

        (second.Number, third.Number).Should().Be((2, 3));
        third.Name.Should().Be("Trucks 2");
        third.Id.Should().NotBe(settings.Profiles[0].Id);
    }

    [Fact]
    public void ToHost_ProfileChangedAfterwards_TheRecorderKeepsItsCopy()
    {
        var settings = new PluginSettings();
        settings.Upgrade();
        var host = settings.ToHost("");

        settings.Profiles[0].Conditions[1].With(ActionTypes.Scene, "Other");
        settings.Profiles[0].Games.Clear();

        host.Profiles.Single().Conditions[1].Says(ActionTypes.Scene).Should().BeNull();
        host.Profiles.Single().Games.Should().HaveCount(2);
    }

    [Fact]
    public void Enabled_NotInTheFileYet_IsOn() =>
        JsonConvert.DeserializeObject<PluginSettings>("{\"WatchOnly\":false}")!.ToHost("").Options.Enabled.Should().BeTrue();

    [Fact]
    public void ToHost_TurnedOff_SaysSo() =>
        new PluginSettings { Enabled = false }.ToHost("").Options.Enabled.Should().BeFalse();
}
