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
        var saved = JsonConvert.SerializeObject(new PluginSettings { Host = "pc", WatchOnly = false, Own = own });

        var read = JsonConvert.DeserializeObject<PluginSettings>(saved)!;

        read.Host.Should().Be("pc");
        read.WatchOnly.Should().BeFalse();
        read.Own.Should().Be(own);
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

        settings.Upgrade().Should().BeTrue();

        var profile = settings.Profiles.Should().ContainSingle().Subject;
        (profile.Name, profile.Number, profile.Scene, profile.PausedScene).Should().Be(("Trucks", 1, "My road", "My break"));
        profile.Games.Should().Equal("ETS2", "ATS");
        profile.RecordWhen.Text.Should().Be("[DDTruckPlugin.Job.InProgress]");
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
        settings.Profiles[0].RecordWhen = new Formula("return true;", JavaScript: true, Setup: "var a;");
        settings.Picks.Add(new ProfilePick("ETS2", settings.Profiles[0].Id));

        var read = JsonConvert.DeserializeObject<PluginSettings>(JsonConvert.SerializeObject(settings))!;

        read.Upgrade().Should().BeFalse();
        read.WatchOnly.Should().BeFalse();
        read.Should().BeEquivalentTo(settings);
        Formula.None.Text.Should().BeEmpty("the file must not be read into the formula that all share");
    }

    [Fact]
    public void Upgrade_FileWithGaps_FillsThem()
    {
        var settings = JsonConvert.DeserializeObject<PluginSettings>(
            """{"Form":1,"Profiles":[null,{"Name":null,"Games":null,"RecordWhen":{"Text":null},"SceneRules":[null,{"When":null}]}],"Picks":null}""")!;

        settings.Upgrade();

        var profile = settings.Profiles.Should().ContainSingle().Subject;
        profile.Id.Should().NotBeEmpty();
        profile.RecordWhen.Should().Be(Formula.None);
        profile.SceneRules.Should().ContainSingle().Which.IsUsed().Should().BeFalse();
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

        settings.Profiles[0].SceneRules[0].Scene = "Other";
        settings.Profiles[0].Games.Clear();

        host.Profiles.Single().SceneRules[0].Scene.Should().BeEmpty();
        host.Profiles.Single().Games.Should().HaveCount(2);
    }

    [Fact]
    public void Enabled_NotInTheFileYet_IsOn() =>
        JsonConvert.DeserializeObject<PluginSettings>("{\"WatchOnly\":false}")!.ToHost("").Options.Enabled.Should().BeTrue();

    [Fact]
    public void ToHost_TurnedOff_SaysSo() =>
        new PluginSettings { Enabled = false }.ToHost("").Options.Enabled.Should().BeFalse();
}
