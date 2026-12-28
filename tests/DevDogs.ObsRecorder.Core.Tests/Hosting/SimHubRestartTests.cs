using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Tasks;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Hosting;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Tests.Obs;
using DevDogs.ObsRecorder.Core.Tests.Release100;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Hosting;

/// <summary>
/// SimHub starts again while the plugin's own recording is open in OBS. The readings come as they do in SimHub: at first no
/// game, after some seconds its process, and the job and the clock only once the game runs, not while it is paused.
/// </summary>
public sealed class SimHubRestartTests : IDisposable
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);

    private readonly FakeObs _obs = new();
    private readonly Log _log = new();
    private OwnRecording? _kept = new(DateTime.UtcNow, TimeSpan.Zero);
    private RecorderHost? _host;
    private double _clock = 1000;

    public void Dispose()
    {
        _host?.Dispose();
        _obs.Dispose();
    }

    /// <summary>Starts the plugin, with OBS in a state, and waits for the link.</summary>
    private async Task<RecorderHost> StartAsync(RecordingMode mode, string scene)
    {
        _obs.Scene = scene;
        if (mode != RecordingMode.Off)
        {
            await _obs.ByHandAsync(RecordingMode.Recording);
        }

        if (mode == RecordingMode.Paused)
        {
            await _obs.ByHandAsync(mode);
        }

        _host = new RecorderHost(
            TruckGame.Settings(_obs.Endpoint),
            _kept,
            own => _kept = own,
            TruckGame.NoPicks(),
            _log,
            _ => true);
        await UntilAsync(() => _host.Worker.Status.Link == LinkState.Connected);
        return _host;
    }

    private static async Task UntilAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        condition().Should().BeTrue("it should have come to this within 10 s");
    }

    /// <summary>Waits until OBS is in a state and stays there.</summary>
    private async Task ObsIsAsync(RecordingMode mode, string scene)
    {
        await UntilAsync(() => _obs.Mode == mode && _obs.Scene == scene);
        await Task.Delay(200, TestContext.Current.CancellationToken);
        (_obs.Mode, _obs.Scene).Should().Be((mode, scene));
    }

    /// <summary>SimHub has not found the game: at its start, or because there is none.</summary>
    private void NoGame(double from, double to)
    {
        for (var at = from; at <= to; at += 0.1)
        {
            _host!.Observe("ETS2", false, true, false, null, _start.AddSeconds(at));
        }
    }

    /// <summary>SimHub has found the game, which is paused, in its menu or loading: nothing comes from it.</summary>
    private void GamePaused(double from, double to)
    {
        for (var at = from; at <= to; at += 0.1)
        {
            _host!.Observe("ETS2", true, true, false, null, _start.AddSeconds(at));
        }
    }

    /// <summary>The game runs. On the first reading the job is not there yet: Truck Simulator comes after this plugin.</summary>
    private void Driving(double from, double to, bool job)
    {
        for (var at = from; at <= to; at += 0.1)
        {
            _host!.Observe("ETS2", true, false, job && at > from, _clock += 100, _start.AddSeconds(at));
        }
    }

    [Fact]
    public async Task Restart_InAPausedJob_GoesOnInTheSameRecording()
    {
        await StartAsync(RecordingMode.Paused, "Pause");

        NoGame(0, 5);
        await ObsIsAsync(RecordingMode.Paused, "Pause");
        GamePaused(5.1, 900);
        await ObsIsAsync(RecordingMode.Paused, "Pause");
        _obs.Commands.Should().BeEmpty("nothing is known yet, so OBS is left as it is");
        Driving(900.1, 901, job: true);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        _obs.Commands.Should().Be("Drive, Resume");
        _obs.Recordings.Should().Be(1);
        _kept.Should().NotBeNull();
    }

    [Fact]
    public async Task Restart_WhileDrivingAJob_LeavesTheRecordingRunning()
    {
        await StartAsync(RecordingMode.Recording, "Drive");

        NoGame(0, 5);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        Driving(5.1, 6, job: true);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        _obs.Mode.Should().Be(RecordingMode.Recording);
        _obs.Recordings.Should().Be(1);
    }

    [Fact]
    public async Task Restart_GamePausedWhileSimHubWasAway_PausesTheRecording()
    {
        await StartAsync(RecordingMode.Recording, "Drive");

        NoGame(0, 5);
        GamePaused(5.1, 60);

        await ObsIsAsync(RecordingMode.Paused, "Pause");
        _obs.Commands.Should().Be("Pause, Pause");
    }

    [Fact]
    public async Task Restart_JobEndedWhileSimHubWasAway_StopsOnceTheGameSaysSo()
    {
        await StartAsync(RecordingMode.Recording, "Drive");

        NoGame(0, 5);
        Driving(5.1, 6, job: false);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        Driving(6.1, 8, job: false);
        await ObsIsAsync(RecordingMode.Off, "Drive");

        _obs.Commands.Should().EndWith("Stop", "on a slow PC the worker may have followed the readings before");
        _obs.Recordings.Should().Be(1);
        _kept.Should().BeNull();
    }

    [Fact]
    public async Task Restart_GameClosedWhileSimHubWasAway_StopsAfterHalfAMinute()
    {
        await StartAsync(RecordingMode.Recording, "Drive");

        NoGame(0, 29);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        NoGame(29.1, 31);
        await ObsIsAsync(RecordingMode.Off, "Stop");

        _kept.Should().BeNull();
    }

    [Fact]
    public async Task Restart_GameClosesBeforeTheJobIsKnown_Stops()
    {
        await StartAsync(RecordingMode.Paused, "Pause");

        GamePaused(0, 5);
        NoGame(5.1, 9);

        await ObsIsAsync(RecordingMode.Off, "Stop");
    }

    [Fact]
    public async Task Restart_RecordingGoneMeanwhile_StartsNoneUntilAJobIsKnown()
    {
        var host = await StartAsync(RecordingMode.Off, "Stop");

        NoGame(0, 5);
        GamePaused(5.1, 60);
        await ObsIsAsync(RecordingMode.Off, "Pause");
        host.Worker.Status.Trouble.Should().BeNull();
        Driving(60.1, 61, job: true);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        _obs.Recordings.Should().Be(1);
    }

    [Fact]
    public async Task Restart_RecordingGoneMeanwhileAndNoGame_LeavesObsAlone()
    {
        await StartAsync(RecordingMode.Off, "Something else");

        NoGame(0, 60);

        await ObsIsAsync(RecordingMode.Off, "Something else");
        _obs.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Restart_AnotherRecordingIsOpen_SaysSoOnlyWhenAJobIsKnown()
    {
        _kept = new OwnRecording(DateTime.UtcNow, TimeSpan.FromHours(1)); // it was longer: this one is not it
        var host = await StartAsync(RecordingMode.Recording, "Drive");

        GamePaused(0, 60);
        await ObsIsAsync(RecordingMode.Recording, "Pause");
        host.Worker.Status.NotOwn.Should().BeFalse("nobody knows yet whether anything should be recorded");
        Driving(60.1, 61, job: true);

        await UntilAsync(() => host.Worker.Status.NotOwn);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
    }

    private sealed class Log : IRecorderLog
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public void Info(string message) => Lines.Enqueue(message);

        public void Warn(string message) => Lines.Enqueue(message);
    }
}
