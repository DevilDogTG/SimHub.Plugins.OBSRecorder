using System;
using AwesomeAssertions;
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
        settings.ToOptions("").Endpoint.Host.Should().BeEmpty();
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
}
