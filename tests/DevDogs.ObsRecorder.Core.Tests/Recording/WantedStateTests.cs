using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Recording;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Recording;

public class WantedStateTests
{
    private static readonly SceneNames _scenes = new("Drive", "Pause", "Stop");

    [Theory]
    [InlineData(false, true, false, true)]
    [InlineData(false, false, true, true)]
    [InlineData(true, true, false, false)]
    [InlineData(true, false, true, false)]
    public void From_NoGameOrNoSender_IsStoppedAndOff(bool game, bool job, bool paused, bool sender)
    {
        var wanted = WantedState.From(new DriveState(game, job, paused, sender), _scenes);

        wanted.Should().Be(new WantedState(false, "Stop", RecordingMode.Off));
    }

    [Theory]
    [InlineData(false, false, "Drive", RecordingMode.Off)]
    [InlineData(false, true, "Pause", RecordingMode.Off)]
    [InlineData(true, false, "Drive", RecordingMode.Recording)]
    [InlineData(true, true, "Pause", RecordingMode.Paused)]
    public void From_GameOn_FollowsJobAndPause(bool job, bool paused, string scene, RecordingMode recording)
    {
        var wanted = WantedState.From(new DriveState(true, job, paused, true), _scenes);

        wanted.Should().Be(new WantedState(true, scene, recording));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void From_DriveNotKnown_IsNotKnownEither(bool game)
    {
        WantedState.From(new DriveState(game, true, true, true, Known: false), _scenes).Known.Should().BeFalse();
        WantedState.From(new DriveState(game, true, false, true), _scenes).Known.Should().BeTrue();
    }

    [Fact]
    public void ToString_Always_NamesRecordingAndScene()
    {
        new WantedState(true, "Drive", RecordingMode.Recording).ToString().Should().Be("Recording on Drive");
    }
}
