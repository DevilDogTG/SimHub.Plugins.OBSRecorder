using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Threading.Tasks;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Tests.Obs;
using DevDogs.ObsRecorder.Core.Tests.Release100;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Recording;

/// <summary>The page's OFF and ON.</summary>
public sealed class TurnedOffTests : IDisposable
{
    private static readonly RecorderTimings _quick = new()
    {
        Request = TimeSpan.FromMilliseconds(400),
        Change = TimeSpan.FromMilliseconds(600),
        Confirm = TimeSpan.FromMilliseconds(100),
        Stop = TimeSpan.FromMilliseconds(600),
        RefusedRetry = TimeSpan.FromMilliseconds(20),
        Look = TimeSpan.FromMilliseconds(100),
        FirstReconnect = TimeSpan.FromMilliseconds(50),
        LongestReconnect = TimeSpan.FromMilliseconds(200),
        LongestReconnectInGame = TimeSpan.FromMilliseconds(100),
        WatchSettle = TimeSpan.FromSeconds(30), // turning off must not wait for it
    };

    private static readonly DriveState _noGame = DriveState.Nothing;
    private static readonly DriveState _onJob = new(true, true, false, true);
    private static readonly DriveState _jobPaused = new(true, true, true, true);

    private readonly Log _log = new();
    private readonly FakeObs _obs = new();
    private OwnRecording? _kept;
    private RecorderWorker? _worker;

    public void Dispose()
    {
        _worker?.Dispose();
        _obs.Dispose();
    }

    [Fact]
    public async Task Off_WhileRecording_EndsItOnTheSameSceneAndClosesTheLink()
    {
        var worker = await RecordingAsync();

        Turn(worker, on: false);
        await OffAsync(worker);

        (_obs.Mode, _obs.Scene, _obs.Commands).Should().Be((RecordingMode.Off, "Drive", "Drive, Start, Stop"));
        _kept.Should().BeNull();
        worker.Status.Should().Match<RecorderStatus>(s => s.Problem == null && s.Recording == null && s.Scene == null);
    }

    [Fact]
    public async Task Off_WhilePaused_EndsIt()
    {
        var worker = await RecordingAsync();
        worker.Observe(_jobPaused);
        await UntilAsync(() => _obs.Mode == RecordingMode.Paused && _obs.Scene == "Pause");

        Turn(worker, on: false);
        await OffAsync(worker);

        (_obs.Mode, _obs.Scene).Should().Be((RecordingMode.Off, "Pause"));
    }

    [Fact]
    public async Task Off_OnASceneChosenByHand_KeepsThatScene()
    {
        var worker = await RecordingAsync();
        _obs.Scene = "Stop";

        Turn(worker, on: false);
        await OffAsync(worker);

        (_obs.Mode, _obs.Scene).Should().Be((RecordingMode.Off, "Stop"));
    }

    [Fact]
    public async Task Off_RecordingStartedByHand_IsLeft()
    {
        await _obs.ByHandAsync(RecordingMode.Recording);
        var worker = Start();
        worker.Observe(_onJob);
        await UntilAsync(() => _obs.Scene == "Drive" && worker.Status.NotOwn);

        Turn(worker, on: false);
        await OffAsync(worker);

        _obs.Mode.Should().Be(RecordingMode.Recording);
        worker.Status.NotOwn.Should().BeFalse();
    }

    [Fact]
    public async Task Off_TheGameGoesOn_SendsNothing()
    {
        var worker = await RecordingAsync();
        Turn(worker, on: false);
        await OffAsync(worker);
        var (commands, connections) = (_obs.Commands, _obs.Connections);

        foreach (var drive in new[] { _jobPaused, _onJob, _noGame, _onJob })
        {
            worker.Observe(drive);
            await Task.Delay(60, TestContext.Current.CancellationToken);
        }

        worker.ConnectNow();
        worker.RefreshScenes();
        await Task.Delay(300, TestContext.Current.CancellationToken);

        (_obs.Commands, _obs.Connections, worker.Status.Link).Should().Be((commands, connections, LinkState.Off));
    }

    [Fact]
    public async Task On_DuringAJob_RecordsANewFile()
    {
        var worker = await RecordingAsync();
        Turn(worker, on: false);
        await OffAsync(worker);

        Turn(worker, on: true);
        await UntilAsync(() => _obs.Mode == RecordingMode.Recording);

        _obs.Recordings.Should().Be(2);
        worker.Status.Link.Should().Be(LinkState.Connected);
    }

    [Fact]
    public async Task On_AfterAStopByHand_RecordsAgainInTheSameJob()
    {
        var worker = await RecordingAsync();
        await _obs.ByHandAsync(RecordingMode.Off);
        await UntilAsync(() => worker.Status.Problem is not null);

        Turn(worker, on: false);
        await OffAsync(worker);
        Turn(worker, on: true);

        await UntilAsync(() => _obs.Mode == RecordingMode.Recording);
    }

    [Fact]
    public async Task On_TheGameClosedMeanwhile_LeavesObsAlone()
    {
        var worker = await RecordingAsync();
        Turn(worker, on: false);
        await OffAsync(worker);
        worker.Observe(_noGame);
        var commands = _obs.Commands;

        Turn(worker, on: true);
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        _obs.Commands.Should().Be(commands, "the scene is the user's by now");
        worker.Observe(_onJob);
        await UntilAsync(() => _obs.Mode == RecordingMode.Recording);
    }

    [Fact]
    public async Task Off_WatchOnly_IsAtOnceAndSendsNothing()
    {
        var worker = Start(watchOnly: true);
        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);
        await Task.Delay(100, TestContext.Current.CancellationToken); // it is comparing now

        var watch = Stopwatch.StartNew();
        Turn(worker, on: false, watchOnly: true);
        await OffAsync(worker);

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromSeconds(3));
        _obs.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Off_ObsOutOfReach_SaysThatItMayStillRunAndOnTakesItUpAgain()
    {
        var worker = await RecordingAsync();
        _obs.Hangs = true;
        await UntilAsync(() => worker.Status.Link == LinkState.Away);

        Turn(worker, on: false);
        await OffAsync(worker);
        worker.Status.Problem.Should().Contain("may still run");
        _kept.Should().NotBeNull();

        _obs.Hangs = false;
        Turn(worker, on: true);
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);
        worker.Status.Problem.Should().BeNull();
        worker.Observe(_jobPaused);
        await UntilAsync(() => _obs.Mode == RecordingMode.Paused);
        _obs.Recordings.Should().Be(1);

        Turn(worker, on: false);
        await OffAsync(worker);
        _obs.Mode.Should().Be(RecordingMode.Off, "a later try is a new one");
    }

    [Fact]
    public async Task Off_FromTheStart_NeverConnects()
    {
        var worker = Start(enabled: false);
        worker.Observe(_onJob);
        await OffAsync(worker);
        await Task.Delay(200, TestContext.Current.CancellationToken);

        _obs.Connections.Should().Be(0);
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

    private static Task OffAsync(RecorderWorker worker) => UntilAsync(() => worker.Status.Link == LinkState.Off);

    private RecorderWorker Start(bool watchOnly = false, bool enabled = true) => _worker = new RecorderWorker(
        TruckGame.Options(_obs.Endpoint, watchOnly) with { Enabled = enabled }, null, own => _kept = own, _log, _quick);

    private void Turn(RecorderWorker worker, bool on, bool watchOnly = false) =>
        worker.Configure(TruckGame.Options(_obs.Endpoint, watchOnly) with { Enabled = on });

    private async Task<RecorderWorker> RecordingAsync()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await UntilAsync(() => _obs.Mode == RecordingMode.Recording && worker.Status.Recording == RecordingMode.Recording);
        return worker;
    }

    private sealed class Log : IRecorderLog
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public void Info(string message) => Lines.Enqueue(message);

        public void Warn(string message) => Lines.Enqueue(message);
    }
}
