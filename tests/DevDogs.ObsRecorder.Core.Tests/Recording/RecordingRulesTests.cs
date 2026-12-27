using System;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Recording;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Recording;

public class RecordingRulesTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    [Theory]
    [InlineData(RecordingMode.Off, RecordingMode.Off, RecordingStep.None)]
    [InlineData(RecordingMode.Off, RecordingMode.Recording, RecordingStep.Stop)]
    [InlineData(RecordingMode.Off, RecordingMode.Paused, RecordingStep.Stop)]
    [InlineData(RecordingMode.Recording, RecordingMode.Off, RecordingStep.Start)]
    [InlineData(RecordingMode.Recording, RecordingMode.Recording, RecordingStep.None)]
    [InlineData(RecordingMode.Recording, RecordingMode.Paused, RecordingStep.Resume)]
    [InlineData(RecordingMode.Paused, RecordingMode.Off, RecordingStep.Start)]
    [InlineData(RecordingMode.Paused, RecordingMode.Recording, RecordingStep.Pause)]
    [InlineData(RecordingMode.Paused, RecordingMode.Paused, RecordingStep.None)]
    public void Next_OwnRecording_MovesTowardsWanted(RecordingMode wanted, RecordingMode now, RecordingStep step)
    {
        RecordingPlan.Next(wanted, now, own: true, heldOff: false, pauseStuck: false, known: true).Should().Be(step);
    }

    [Theory]
    [InlineData(RecordingMode.Recording, RecordingStep.None)]
    [InlineData(RecordingMode.Paused, RecordingStep.None)]
    [InlineData(RecordingMode.Off, RecordingStep.Stop)]
    public void Next_PauseStuck_OnlyStops(RecordingMode wanted, RecordingStep step)
    {
        RecordingPlan.Next(wanted, RecordingMode.Paused, own: true, heldOff: false, pauseStuck: true, known: true).Should().Be(step);
    }

    [Theory]
    [InlineData(RecordingMode.Off, RecordingMode.Recording)]
    [InlineData(RecordingMode.Off, RecordingMode.Paused)]
    [InlineData(RecordingMode.Paused, RecordingMode.Recording)]
    [InlineData(RecordingMode.Recording, RecordingMode.Paused)]
    public void Next_RecordingStartedByHand_IsLeftAlone(RecordingMode wanted, RecordingMode now)
    {
        RecordingPlan.Next(wanted, now, own: false, heldOff: false, pauseStuck: false, known: true).Should().Be(RecordingStep.None);
    }

    [Theory]
    [InlineData(RecordingMode.Recording)]
    [InlineData(RecordingMode.Paused)]
    public void Next_StoppedByHandInThisJob_IsNotStartedAgain(RecordingMode wanted)
    {
        RecordingPlan.Next(wanted, RecordingMode.Off, own: false, heldOff: true, pauseStuck: false, known: true).Should().Be(RecordingStep.None);
    }

    [Theory]
    [InlineData(RecordingMode.Off, RecordingMode.Recording, RecordingStep.None)]
    [InlineData(RecordingMode.Off, RecordingMode.Paused, RecordingStep.None)]
    [InlineData(RecordingMode.Recording, RecordingMode.Off, RecordingStep.None)]
    [InlineData(RecordingMode.Paused, RecordingMode.Off, RecordingStep.None)]
    [InlineData(RecordingMode.Paused, RecordingMode.Recording, RecordingStep.Pause)]
    [InlineData(RecordingMode.Recording, RecordingMode.Paused, RecordingStep.Resume)]
    public void Next_NotKnownWhetherAJobIsOn_NeitherStartsNorStops(RecordingMode wanted, RecordingMode now, RecordingStep step)
    {
        RecordingPlan.Next(wanted, now, own: true, heldOff: false, pauseStuck: false, known: false).Should().Be(step);
    }

    [Theory]
    [InlineData(60, 60, true)]
    [InlineData(60, 40, true)]
    [InlineData(60, 80, false)]
    [InlineData(60, 10, false)]
    [InlineData(50000, 40000, false)]
    public void CanBe_LengthAndAge_DecideWhetherItIsTheSame(double ageSeconds, double lengthSeconds, bool same)
    {
        var own = new OwnRecording(_start, TimeSpan.FromSeconds(30));

        own.CanBe(TimeSpan.FromSeconds(lengthSeconds), _start.AddSeconds(ageSeconds)).Should().Be(same);
    }

    [Fact]
    public void SimHubValue_AnyObject_IsReadOrNull()
    {
        SimHubValue.Flag(true).Should().BeTrue();
        SimHubValue.Flag("true").Should().BeNull();
        SimHubValue.Flag(null).Should().BeNull();
        SimHubValue.Number(12UL).Should().Be(12);
        SimHubValue.Number("12").Should().BeNull();
        SimHubValue.Number(null).Should().BeNull();
    }
}
