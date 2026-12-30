using System;
using System.Threading.Tasks;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Hosting;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Tests.Release100;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Hosting;

public sealed class RecorderHostTests : IDisposable
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private volatile bool _senderRuns;
    private RecorderHost? _host;

    public void Dispose() => _host?.Dispose();

    private RecorderHost Make(string? process, Func<string, bool>? isRunning = null)
    {
        _host = new RecorderHost(TruckGame.Settings(new ObsEndpoint("", 4455, ""), process), null, _ => { }, TruckGame.NoPicks(), new Quiet(), isRunning ?? (_ => _senderRuns), TimeSpan.FromMilliseconds(10));
        return _host;
    }

    private static WantedState Drive(RecorderHost host, object? job, bool paused = false)
    {
        host.Observe("ETS2", true, paused, job, 100UL, _start);
        host.Observe("ETS2", true, paused, job, 200UL, _start.AddSeconds(0.1));
        host.Observe("ETS2", true, paused, job, 300UL, _start.AddSeconds(0.4));
        return host.Worker.Status.Wanted;
    }

    [Fact]
    public void Observe_DrivingAJob_WantsARecording()
    {
        Drive(Make(null), true).Should().Be(new WantedState(true, "Drive", RecordingMode.Recording));
    }

    [Fact]
    public void Observe_SimHubSaysPaused_WantsAPausedRecording()
    {
        Drive(Make(null), true, paused: true).Should().Be(new WantedState(true, "Pause", RecordingMode.Paused));
    }

    [Fact]
    public async Task Observe_RequiredProgram_DecidesWhetherToRecord()
    {
        var host = Make("obs64");
        await Task.Delay(100, TestContext.Current.CancellationToken);
        Drive(host, true).Recording.Should().Be(RecordingMode.Off);

        _senderRuns = true;
        await Task.Delay(200, TestContext.Current.CancellationToken);

        Drive(host, true).Recording.Should().Be(RecordingMode.Recording);
    }

    [Fact]
    public async Task Problem_RequiredProgramDoesNotRun_IsSaidInAGameUntilItDoes()
    {
        var host = Make("obs64");
        await Task.Delay(100, TestContext.Current.CancellationToken);
        host.Problem.Should().BeNull("no game runs");

        Drive(host, true);
        host.MissingProgram.Should().Be("obs64");
        host.Problem.Should().StartWith("Nothing is recorded: obs64 does not run on this PC.");

        _senderRuns = true;
        await Task.Delay(200, TestContext.Current.CancellationToken);
        Drive(host, true);

        host.MissingProgram.Should().BeNull();
        host.Problem.Should().BeNull();
    }

    [Fact]
    public void Observe_NobodySaysWhetherAJobIsOn_IsNoted()
    {
        var host = Make(null);

        Drive(host, null).Recording.Should().Be(RecordingMode.Off);

        host.FormulaProblem.Should().Be(
            "Profile Trucks, condition On a job: SimHub has no value for DDTruckPlugin.Job.InProgress. Is the plugin or game that provides it running?");
    }

    [Fact]
    public async Task Look_ProbeFails_DoesNotEndTheProcess()
    {
        var host = Make("obs64", _ => throw new InvalidOperationException("no access"));

        await Task.Delay(100, TestContext.Current.CancellationToken);

        Drive(host, true).Recording.Should().Be(RecordingMode.Off);
    }

    private sealed class Quiet : IRecorderLog
    {
        public void Info(string message)
        {
        }

        public void Warn(string message)
        {
        }
    }
}
