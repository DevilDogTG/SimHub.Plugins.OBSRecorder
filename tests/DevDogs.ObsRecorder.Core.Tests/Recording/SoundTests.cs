using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading.Tasks;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Tests.Obs;
using DevDogs.ObsRecorder.Core.Tests.Release100;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Recording;

/// <summary>What the worker does with OBS's sound sources, and that it puts back what it changed.</summary>
public sealed class SoundTests : IDisposable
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
        WatchSettle = TimeSpan.FromMilliseconds(200),
    };

    private static readonly DriveState _noGame = DriveState.Nothing;
    private static readonly DriveState _playing = new(true, false, false, true);
    private static readonly DriveState _onJob = new(true, true, false, true);
    private static readonly DriveState _jobPaused = new(true, true, true, true);
    private static readonly SoundSetting _micMuted = new(SoundKind.Mute, "Mic", 1);
    private static readonly SoundSetting _micOn = new(SoundKind.Mute, "Mic", 0);
    private static readonly SoundSetting _gameQuiet = new(SoundKind.Volume, "Game", -20);

    private readonly ConcurrentQueue<string> _lines = new();
    private FakeObs _obs = new();
    private OwnRecording? _keptOwn;
    private IReadOnlyList<ChangedSound> _kept = [];
    private RecorderWorker? _worker;

    public void Dispose()
    {
        _worker?.Dispose();
        _obs.Dispose();
    }

    private RecorderOptions Options(bool watchOnly = false, bool enabled = true) =>
        TruckGame.Options(_obs.Endpoint, watchOnly) with { Enabled = enabled, Sounds = new NameSet(["Mic", "Game"]) };

    private RecorderWorker Start(bool watchOnly = false) => _worker = new RecorderWorker(
        Options(watchOnly),
        _keptOwn,
        own => _keptOwn = own,
        new Log(_lines),
        _quick,
        _kept,
        sounds => _kept = sounds);

    private static async Task UntilAsync(Func<bool> condition)
    {
        var watch = Stopwatch.StartNew();
        while (!condition() && watch.Elapsed < TimeSpan.FromSeconds(10))
        {
            await Task.Delay(5, TestContext.Current.CancellationToken);
        }

        condition().Should().BeTrue("it should have come to this within 10 s");
    }

    private Task ConnectedAsync() => UntilAsync(() => _worker!.Status.Link == LinkState.Connected);

    private static Task AWhileAsync() => Task.Delay(300, TestContext.Current.CancellationToken);

    /// <summary>Sets what the game does, with sound settings and no scene.</summary>
    private void Observe(DriveState drive, params SoundSetting[] sounds) =>
        _worker!.Observe(drive, new SceneNames(null, null) { Sounds = new SoundSet(sounds) });

    [Fact]
    public async Task Sound_WhileAConditionAsks_IsSetAndPutBackAfterwards()
    {
        Start();
        Observe(_playing, _micMuted, _gameQuiet);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted && _obs.Sounds["Game"].Volume < -19);
        _kept.Should().HaveCount(2);

        Observe(_playing);
        await UntilAsync(() => _kept.Count == 0);

        _obs.Commands.Should().Be("Mute Mic, Game -20 dB, Unmute Mic, Game -6.5 dB");
    }

    [Fact]
    public async Task Sound_APauseInARecording_KeepsItsSoundOut()
    {
        Start();
        Observe(_onJob);
        await UntilAsync(() => _obs.Mode == RecordingMode.Recording);

        Observe(_jobPaused, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);
        Observe(_onJob);
        await UntilAsync(() => _obs.Mode == RecordingMode.Recording);

        _obs.Commands.Should().Be("Start, Pause, Mute Mic, Unmute Mic, Resume");
    }

    [Fact]
    public async Task Sound_TheGameCloses_IsPutBack()
    {
        Start();
        Observe(_playing, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);

        Observe(_noGame);

        await UntilAsync(() => !_obs.Sounds["Mic"].Muted && _kept.Count == 0);
    }

    [Fact]
    public async Task Sound_TurnedOff_IsPutBackBeforeTheLinkCloses()
    {
        var worker = Start();
        Observe(_playing, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);

        worker.Configure(Options(enabled: false));
        await UntilAsync(() => worker.Status.Link == LinkState.Off);

        _obs.Sounds["Mic"].Muted.Should().BeFalse();
        _kept.Should().BeEmpty();
    }

    [Fact]
    public async Task Sound_SimHubWasRestartedAndTheGameIsGone_IsPutBack()
    {
        Start();
        Observe(_playing, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);
        _worker!.Dispose();
        _kept.Should().ContainSingle();

        Start();
        await ConnectedAsync();
        await AWhileAsync();
        _obs.Sounds["Mic"].Muted.Should().BeTrue("it is not known yet whether a game runs");
        Observe(_noGame);

        await UntilAsync(() => !_obs.Sounds["Mic"].Muted && _kept.Count == 0);
    }

    [Fact]
    public async Task Sound_SimHubWasRestartedInTheSamePause_StaysAndGoesBackLater()
    {
        Start();
        Observe(_playing, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);
        _worker!.Dispose();

        Start();
        Observe(_playing, _micMuted);
        await ConnectedAsync();
        await AWhileAsync();
        _obs.Commands.Should().Be("Mute Mic");
        Observe(_playing);

        await UntilAsync(() => !_obs.Sounds["Mic"].Muted);
    }

    [Fact]
    public async Task Sound_ChangedLongAgo_IsForgotten()
    {
        _obs.Sounds["Mic"] = (true, 0);
        _kept = [new ChangedSound(SoundKind.Mute, "Mic", 0, 1, DateTime.UtcNow.AddHours(-13))];

        Start();
        Observe(_noGame);
        await ConnectedAsync();
        await AWhileAsync();

        _obs.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Sound_ChangedByHandMeanwhile_StaysAsTheUserHasIt()
    {
        Start();
        Observe(_playing, _gameQuiet);
        await UntilAsync(() => _obs.Sounds["Game"].Volume < -19);
        _obs.Sounds["Game"] = (false, -12);
        await AWhileAsync();
        _obs.Sounds["Game"].Volume.Should().Be(-12);

        Observe(_playing);
        await UntilAsync(() => _kept.Count == 0);

        _obs.Commands.Should().Be("Game -20 dB");
    }

    [Fact]
    public async Task Sound_AlreadySo_IsNotSentAndNotPutBack()
    {
        _obs.Sounds["Mic"] = (true, 0);
        Start();
        await ConnectedAsync();

        Observe(_playing, _micMuted);
        await AWhileAsync();
        Observe(_playing);
        await AWhileAsync();

        _obs.Commands.Should().BeEmpty();
        _obs.Sounds["Mic"].Muted.Should().BeTrue();
    }

    [Fact]
    public async Task Sound_OneConditionAfterTheOther_GoesBackToTheStateBeforeTheFirst()
    {
        _obs.Sounds["Mic"] = (true, 0);
        Start();
        Observe(_playing, _micOn);
        await UntilAsync(() => !_obs.Sounds["Mic"].Muted);
        Observe(_playing, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);
        Observe(_playing, _micOn);
        await UntilAsync(() => !_obs.Sounds["Mic"].Muted);

        Observe(_playing);

        await UntilAsync(() => _obs.Sounds["Mic"].Muted && _kept.Count == 0);
    }

    [Fact]
    public async Task Sound_ASourceObsDoesNotHave_IsSaidAndTheRestIsDone()
    {
        _obs.Sounds.TryRemove("Game", out _);
        var worker = Start();

        Observe(_onJob, _gameQuiet, _micMuted);
        await UntilAsync(() => _obs.Mode == RecordingMode.Recording && _obs.Sounds["Mic"].Muted);

        worker.Status.Problem.Should().Be("OBS has no sound source named Game.");
        worker.Status.SoundSources.Should().Equal("Mic");
    }

    [Fact]
    public async Task Sound_ObsRefuses_IsSaidAndTheRecordingGoesOn()
    {
        _obs.Refuses = "SetInputMute";
        var worker = Start();

        Observe(_onJob, _micMuted);
        await UntilAsync(() => _obs.Mode == RecordingMode.Recording && worker.Status.Problem is not null);

        worker.Status.Problem.Should().StartWith("The sound of Mic cannot be set");
    }

    [Fact]
    public async Task Sound_ObsIsRestarted_IsSetAgain()
    {
        Start();
        Observe(_playing, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);
        var port = _obs.Port;
        _obs.Dispose();

        _obs = new FakeObs(port);

        await UntilAsync(() => _obs.Sounds["Mic"].Muted);
    }

    /// <summary>Mutes the mic for a while and puts it back, breaks the link, and lets an OBS answer in which the mic is muted.</summary>
    /// <param name="frames">How many frames that OBS has rendered.</param>
    private async Task MutedAfterALostLinkAsync(int frames)
    {
        Start();
        Observe(_playing, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);
        Observe(_playing);
        await UntilAsync(() => _kept.Count == 0);
        await AWhileAsync();
        var port = _obs.Port;
        _obs.Dispose();

        _obs = new FakeObs(port) { Frames = frames };
        _obs.Sounds["Mic"] = (true, 0);
        await UntilAsync(() => _obs.Connections > 0);
        await AWhileAsync();
    }

    [Fact]
    public async Task Sound_ObsComesBackWithTheMuteThatWasPutBack_IsPutBackAgain()
    {
        await MutedAfterALostLinkAsync(frames: 10);

        _obs.Sounds["Mic"].Muted.Should().BeFalse();
        _kept.Should().BeEmpty();
    }

    [Fact]
    public async Task Sound_MutedByHandWhileOnlyTheLinkWasGone_StaysMuted()
    {
        await MutedAfterALostLinkAsync(frames: 6000);

        _obs.Sounds["Mic"].Muted.Should().BeTrue();
        _obs.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Sound_MutedByHandBeforeObsIsRestarted_StaysMuted()
    {
        Start();
        Observe(_playing, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);
        Observe(_playing);
        await UntilAsync(() => _kept.Count == 0);
        _obs.Sounds["Mic"] = (true, 0);
        await AWhileAsync();
        var port = _obs.Port;
        _obs.Dispose();

        _obs = new FakeObs(port) { Frames = 10 };
        _obs.Sounds["Mic"] = (true, 0);
        await UntilAsync(() => _obs.Connections > 0);
        await AWhileAsync();

        _obs.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Sound_ObsComesBackMutedInTheNextPause_GoesBackAfterIt()
    {
        Start();
        Observe(_playing, _micMuted);
        await UntilAsync(() => _obs.Sounds["Mic"].Muted);
        Observe(_playing);
        await UntilAsync(() => _kept.Count == 0);
        await AWhileAsync();
        var port = _obs.Port;
        _obs.Dispose();
        Observe(_playing, _micMuted);

        _obs = new FakeObs(port) { Frames = 10 };
        _obs.Sounds["Mic"] = (true, 0);
        await UntilAsync(() => _kept.Count == 1);
        await AWhileAsync();
        _obs.Sounds["Mic"].Muted.Should().BeTrue();
        Observe(_playing);

        await UntilAsync(() => !_obs.Sounds["Mic"].Muted);
    }

    [Fact]
    public async Task Sound_WatchOnly_IsComparedAndNotSent()
    {
        var worker = Start(watchOnly: true);
        await ConnectedAsync();

        Observe(_playing, _micMuted);
        await UntilAsync(() => worker.Status.Differences == 1);
        _obs.Sounds["Mic"] = (true, 0);
        Observe(_playing, _micMuted, _gameQuiet with { Value = -6.5 });
        await UntilAsync(() => worker.Status.Matches == 1);

        _obs.Commands.Should().BeEmpty();
        _lines.Should().Contain("Watch only: OBS differs, it is Off on Stop, Mic unmuted.");
    }

    [Fact]
    public async Task RefreshNames_ForThePage_ReadsTheSourcesWithSound()
    {
        var worker = _worker = new RecorderWorker(TruckGame.Options(_obs.Endpoint), null, _ => { }, new Log(_lines), _quick);
        await ConnectedAsync();
        worker.Status.SoundSources.Should().BeNull("no setting names one");

        worker.RefreshNames();
        await UntilAsync(() => worker.Status.SoundSources is not null);

        worker.Status.SoundSources.Should().Equal("Game", "Mic");
    }

    /// <summary>Keeps the lines.</summary>
    private sealed class Log(ConcurrentQueue<string> lines) : IRecorderLog
    {
        public void Info(string message) => lines.Enqueue(message);

        public void Warn(string message) => lines.Enqueue(message);
    }
}
