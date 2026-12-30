using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Settings;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Settings;

public sealed class HeaderStatusTests
{
    [Theory]
    [InlineData(true, LinkState.Connected, RecordingMode.Off, false, "Connected", NoteTone.Good)]
    [InlineData(true, LinkState.Connected, RecordingMode.Recording, false, "Connected, recording", NoteTone.Good)]
    [InlineData(true, LinkState.Connected, RecordingMode.Paused, false, "Connected, recording paused", NoteTone.Good)]
    [InlineData(true, LinkState.Connected, RecordingMode.Recording, true, "Watch only, nothing is sent to OBS", NoteTone.Warning)]
    [InlineData(true, LinkState.Away, null, false, "Not connected", NoteTone.Bad)]
    [InlineData(true, LinkState.NotSetUp, null, false, "Not set up", NoteTone.Warning)]
    [InlineData(true, LinkState.Off, null, false, "Turning on", NoteTone.Warning)]
    [InlineData(false, LinkState.Connected, RecordingMode.Recording, false, "Turning off", NoteTone.Warning)]
    [InlineData(false, LinkState.Off, null, false, "Off", NoteTone.Plain)]
    [InlineData(false, LinkState.Off, null, true, "Off", NoteTone.Plain)]
    public void Of_EachState_SaysIt(
        bool enabled,
        LinkState link,
        RecordingMode? recording,
        bool watchOnly,
        string text,
        NoteTone tone) =>
        HeaderStatus.Of(Status(link, recording, watchOnly), enabled, null, null).Should().Be(new FormNote(text, tone));

    [Theory]
    [InlineData(true, LinkState.Connected, "Connected")]
    [InlineData(false, LinkState.Off, "Off")]
    public void Of_SomethingIsWrong_Warns(bool enabled, LinkState link, string text) =>
        HeaderStatus.Of(Status(link, null, false) with { Problem = "Something" }, enabled, "Something", null).Should().Be(new FormNote(text, NoteTone.Warning));

    [Fact]
    public void Of_RequiredProgramDoesNotRun_SaysThatNothingIsRecorded() =>
        HeaderStatus.Of(Status(LinkState.Connected, RecordingMode.Off, false), true, "Something", "obs64")
            .Should().Be(new FormNote("Not recording, obs64 does not run", NoteTone.Warning));

    [Fact]
    public void Of_StopIsStuck_SaysIt() =>
        HeaderStatus.Of(Status(LinkState.Connected, RecordingMode.Recording, false) with { StopStuck = true }, true, "Something", null)
            .Should().Be(new FormNote("Connected, OBS does not finish its recording", NoteTone.Warning));

    private static RecorderStatus Status(LinkState link, RecordingMode? recording, bool watchOnly) =>
        new(link, null, null, recording, new WantedState(false, null, RecordingMode.Off), null, null, null, watchOnly, 0, 0, false, false);
}
