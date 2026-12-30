using System;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Linq;
using System.Threading.Tasks;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Tests.Obs;
using DevDogs.ObsRecorder.Core.Tests.Release100;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Recording;

public sealed class RecorderWorkerTests : IDisposable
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
    private static readonly DriveState _driving = new(true, false, false, true);
    private static readonly DriveState _onJob = new(true, true, false, true);
    private static readonly DriveState _jobPaused = new(true, true, true, true);

    private readonly Log _log = new();
    private FakeObs _obs = new();
    private OwnRecording? _kept;
    private RecorderWorker? _worker;

    public void Dispose()
    {
        _worker?.Dispose();
        _obs.Dispose();
    }

    private RecorderWorker Start(bool watchOnly = false, RecorderTimings? timings = null)
    {
        _worker = new RecorderWorker(
            TruckGame.Options(_obs.Endpoint, watchOnly), _kept, own => _kept = own, _log, timings ?? _quick);
        return _worker;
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
        await Task.Delay(150, TestContext.Current.CancellationToken);
        (_obs.Mode, _obs.Scene).Should().Be((mode, scene));
    }

    /// <summary>How often a line was logged.</summary>
    private int Said(string line) => _log.Lines.Count(l => l == line);

    [Fact]
    public async Task Observe_AWholeJob_RecordsOnceWithPauses()
    {
        var worker = Start();

        worker.Observe(_driving);
        await ObsIsAsync(RecordingMode.Off, "Drive");
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Paused, "Pause");
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Observe(_driving);
        await ObsIsAsync(RecordingMode.Off, "Drive");
        worker.Observe(_noGame);
        await ObsIsAsync(RecordingMode.Off, "Stop");

        _obs.Commands.Should().Be("Drive, Start, Pause, Pause, Drive, Resume, Stop, Stop");
        _obs.Recordings.Should().Be(1);
        _kept.Should().BeNull();
        Said(RecorderStatus.PauseStuckText).Should().Be(0);
        Said(RecorderStatus.NotOwnText).Should().Be(0);
    }

    [Fact]
    public async Task Observe_SenderOpenedWhilePausedInAJob_StartsWhenTheGameGoesOn()
    {
        var worker = Start();
        worker.Observe(_jobPaused with { SenderOn = false });
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);

        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Off, "Pause");
        worker.Observe(_onJob);

        await ObsIsAsync(RecordingMode.Recording, "Drive");
        _obs.Commands.Should().Be("Pause, Drive, Start");
    }

    [Fact]
    public async Task Observe_JobTakenAndLeftInTheMenu_MakesNoFile()
    {
        var worker = Start();
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Off, "Pause");
        worker.Observe(_noGame);
        await ObsIsAsync(RecordingMode.Off, "Stop");

        _obs.Commands.Should().Be("Pause, Stop");
        _obs.Recordings.Should().Be(0);
        worker.Status.Trouble.Should().BeNull();
    }

    [Fact]
    public async Task Observe_ObsDoesNotFinishAStop_IsAskedOnceAndTheScenesGoOn()
    {
        var worker = await StopHangsAsync();

        worker.Observe(_noGame);
        await UntilAsync(() => _obs.Scene == "Stop");
        worker.Observe(_jobPaused);
        await UntilAsync(() => _obs.Scene == "Pause");
        worker.Observe(_onJob);
        await UntilAsync(() => _obs.Scene == "Drive");

        _obs.Commands.Should().Be("Drive, Start, Stop, Stop, Pause, Drive", "the second Stop is the scene");
        worker.Status.Trouble.Should().Be(RecorderStatus.StopStuckText);
        Said(RecorderStatus.StopStuckText).Should().Be(1);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task Observe_ObsFinishesAStopVeryLate_RecordsTheJobThatIsOn(bool jobIsOn)
    {
        var worker = await StopHangsAsync();
        worker.Observe(jobIsOn ? _onJob : _noGame);
        await UntilAsync(() => _obs.Scene == (jobIsOn ? "Drive" : "Stop"));

        _obs.StopHangs = false;
        await _obs.ByHandAsync(RecordingMode.Off);

        await ObsIsAsync(jobIsOn ? RecordingMode.Recording : RecordingMode.Off, jobIsOn ? "Drive" : "Stop");
        _obs.Recordings.Should().Be(jobIsOn ? 2 : 1);
        worker.Status.Trouble.Should().BeNull();
    }

    [Fact]
    public async Task Observe_ObsIsRestartedAfterAStopThatHung_RecordsAgain()
    {
        var worker = await StopHangsAsync();
        worker.Observe(_onJob);
        var port = _obs.Port;
        _obs.Dispose();

        _obs = new FakeObs(port);

        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Status.Trouble.Should().BeNull();
    }

    [Fact]
    public async Task Observe_ObsForgetsToReportALateStop_IsSeenAndRecordsTheNextJob()
    {
        var worker = await StopHangsAsync();

        _obs.StopHangs = false;
        _obs.EndSilently();
        await UntilAsync(() => !worker.Status.StopStuck);
        worker.Observe(_onJob);

        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Status.Trouble.Should().BeNull();
    }

    /// <summary>Records a job and ends it, with an OBS that never does the stop, and waits until that is noticed.</summary>
    private async Task<RecorderWorker> StopHangsAsync()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        _obs.StopHangs = true;
        worker.Observe(_driving);
        await UntilAsync(() => worker.Status.StopStuck);
        return worker;
    }

    [Fact]
    public async Task Observe_SenderClosedInAJob_StopsOnTheStoppedScene()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        worker.Observe(_onJob with { SenderOn = false });

        await ObsIsAsync(RecordingMode.Off, "Stop");
    }

    [Fact]
    public async Task Start_NoGame_LeavesObsAlone()
    {
        _obs.Scene = "Something else";
        await _obs.ByHandAsync(RecordingMode.Recording);

        var worker = Start();
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        _obs.Commands.Should().BeEmpty();
        worker.Status.Recording.Should().Be(RecordingMode.Recording);
    }

    [Fact]
    public async Task Observe_RecordingStartedByHand_IsNeverTouched()
    {
        await _obs.ByHandAsync(RecordingMode.Recording);
        var worker = Start();

        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Recording, "Pause");
        worker.Observe(_noGame);
        await ObsIsAsync(RecordingMode.Recording, "Stop");

        _obs.Commands.Should().Be("Drive, Pause, Stop");
    }

    [Fact]
    public async Task Observe_StoppedByHandInAJob_WaitsForTheNextJob()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        await _obs.ByHandAsync(RecordingMode.Off);
        await UntilAsync(() => worker.Status.Problem is not null);
        worker.Observe(_jobPaused);
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Off, "Drive");
        _obs.Recordings.Should().Be(1);
        worker.Observe(_driving);
        worker.Observe(_onJob);

        await ObsIsAsync(RecordingMode.Recording, "Drive");
        _obs.Recordings.Should().Be(2);
        worker.Status.Problem.Should().BeNull();
    }

    [Fact]
    public async Task Observe_JobEndsWhileTheLinkIsDown_StopsWhenItIsBack()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        var broken = _obs;
        broken.Dispose();
        await UntilAsync(() => worker.Status.Link == LinkState.Away);
        worker.Observe(_noGame);
        _obs = new FakeObs(broken.Port);
        _obs.ContinueFrom(broken);

        await ObsIsAsync(RecordingMode.Off, "Stop");
        _obs.Commands.Should().Be("Stop, Stop");
    }

    [Fact]
    public async Task Observe_ObsRestartsInAJob_RecordsAgain()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        await _obs.ByHandAsync(RecordingMode.Off); // closing OBS ends the recording just before the link
        _obs.Dispose();
        await UntilAsync(() => worker.Status.Link == LinkState.Away);
        _obs = new FakeObs(_obs.Port);

        await ObsIsAsync(RecordingMode.Recording, "Drive");
    }

    [Fact]
    public async Task Observe_ObsHangs_CatchesUpWhenItAnswersAgain()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        _obs.Hangs = true;
        await UntilAsync(() => worker.Status.LinkProblem == "OBS does not answer.");
        worker.Observe(_jobPaused);
        _obs.Hangs = false;

        await ObsIsAsync(RecordingMode.Paused, "Pause");
        _obs.Recordings.Should().Be(1);
    }

    [Fact]
    public async Task Observe_ManyFastChanges_EndsInTheLastState()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        foreach (var state in Enumerable.Range(0, 200).Select(i => i % 2 == 0 ? _jobPaused : _onJob))
        {
            worker.Observe(state);
            await Task.Delay(2, TestContext.Current.CancellationToken);
        }

        await ObsIsAsync(RecordingMode.Recording, "Drive");
        _obs.Recordings.Should().Be(1);
    }

    [Fact]
    public async Task Observe_NoObs_ReturnsAtOnceAndKeepsTrying()
    {
        _obs.Dispose();
        var worker = Start();
        var watch = Stopwatch.StartNew();

        foreach (var state in Enumerable.Range(0, 1000).Select(i => i % 2 == 0 ? _jobPaused : _onJob))
        {
            worker.Observe(state);
        }

        watch.Elapsed.Should().BeLessThan(TimeSpan.FromMilliseconds(500));
        await UntilAsync(() => worker.Status.LinkProblem is not null);
        await Task.Delay(400, TestContext.Current.CancellationToken);
        _log.Lines.Count(l => l.Contains("No link", StringComparison.Ordinal)).Should().Be(1, "the same problem is logged once");
        _obs = new FakeObs(_obs.Port);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
    }

    [Fact]
    public async Task Start_AfterASimHubRestartInAJob_TakesItsRecordingUpAgain()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        worker.Dispose();
        await Task.Delay(100, TestContext.Current.CancellationToken);
        _obs.Mode.Should().Be(RecordingMode.Recording, "the recording goes on without SimHub");
        _kept.Should().NotBeNull();
        worker = Start();
        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);
        worker.Observe(_noGame);

        await ObsIsAsync(RecordingMode.Off, "Stop");
        _obs.Recordings.Should().Be(1);
    }

    [Fact]
    public async Task Observe_StartRefused_TriesThreeTimesAndSaysSo()
    {
        _obs.Refuses = "StartRecord";
        var worker = Start();

        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.Problem is not null);
        await Task.Delay(200, TestContext.Current.CancellationToken);

        _obs.Commands.Should().Be("Drive, Start, Start, Start");
        worker.Status.Problem.Should().Be("OBS refused StartRecord (702: no).");
    }

    [Fact]
    public async Task Observe_StartAcceptedButFails_IsNotRepeated()
    {
        _obs.StartFails = true;
        var worker = Start();

        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.Problem is not null);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        _obs.Commands.Should().Be("Drive, Start");
        _kept.Should().BeNull();
    }

    [Fact]
    public async Task Observe_SceneMissing_StillRecordsAndSaysSo()
    {
        _obs.Scenes.Remove("Drive");
        var worker = Start();

        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Stop");
        worker.Status.Problem.Should().Be("OBS has no scene named Drive.");
        _obs.Scenes.Add("Drive");
        worker.Observe(_jobPaused);
        worker.Observe(_onJob);

        await UntilAsync(() => _obs.Scene == "Drive" || _obs.Mode == RecordingMode.Paused);
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Paused, "Pause");
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Status.Problem.Should().BeNull();
    }

    [Fact]
    public async Task Start_WrongPassword_SaysSoAndNeverLogsIt()
    {
        _worker = new RecorderWorker(
            TruckGame.Options(_obs.Endpoint with { Password = "hunter2" }), null, _ => { }, _log, _quick);

        await UntilAsync(() => _worker.Status.LinkProblem == "OBS did not accept the password.");

        _worker.Status.LinkFailure.Should().Be(ObsFailure.WrongPassword);
        _log.Lines.Should().NotContain(l => l.Contains("hunter2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ConnectNow_WhileWaitingForTheNextTry_ConnectsAtOnce()
    {
        _obs.Dispose();
        var slow = _quick with { FirstReconnect = TimeSpan.FromMinutes(1), LongestReconnect = TimeSpan.FromMinutes(1) };
        _worker = new RecorderWorker(TruckGame.Options(_obs.Endpoint), null, _ => { }, _log, slow);
        await UntilAsync(() => _worker.Status.LinkFailure == ObsFailure.Unreachable);
        _obs = new FakeObs(_obs.Port);

        _worker.ConnectNow();

        await UntilAsync(() => _worker.Status.Link == LinkState.Connected);
        _worker.Status.LinkFailure.Should().BeNull();
    }

    [Fact]
    public async Task ConnectNow_WhileConnected_KeepsTheLink()
    {
        var worker = Start();
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);

        worker.ConnectNow();
        await Task.Delay(300, TestContext.Current.CancellationToken);

        worker.Status.Link.Should().Be(LinkState.Connected);
        _obs.Connections.Should().Be(1);
    }

    [Fact]
    public async Task Configure_RightPasswordEntered_ConnectsAtOnce()
    {
        _worker = new RecorderWorker(
            TruckGame.Options(new ObsEndpoint("", 4455, "")), null, _ => { }, _log, _quick);
        _worker.Status.Link.Should().Be(LinkState.NotSetUp);

        _worker.Configure(TruckGame.Options(_obs.Endpoint));

        await UntilAsync(() => _worker.Status.Link == LinkState.Connected);
        _worker.Status.ObsVersion.Should().Be("32.0.1");
    }

    [Fact]
    public async Task Configure_SceneRenamedWithoutAGame_IsShownAndLeavesObsAlone()
    {
        var worker = Start();
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);
        _obs.Scenes.Add("End");

        worker.Configure(TruckGame.Options(_obs.Endpoint) with { Scenes = new NameSet(["Drive", "Pause", "End"]) });
        worker.Observe(_noGame, TruckGame.Scenes(_noGame) with { Stopped = "End" });

        worker.Status.Wanted.Scene.Should().Be("End");
        await UntilAsync(() => _obs.Connections == 2);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        _obs.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Configure_SceneRenamedInAJob_SwitchesToIt()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        _obs.Scenes.Add("Road");

        worker.Configure(TruckGame.Options(_obs.Endpoint) with { Scenes = new NameSet(["Road", "Pause", "Stop"]) });
        worker.Observe(_onJob, TruckGame.Scenes(_onJob) with { Playing = "Road" });

        await ObsIsAsync(RecordingMode.Recording, "Road");
        _obs.Recordings.Should().Be(1);
    }

    [Fact]
    public async Task Observe_NoNameSet_RecordsAndLeavesTheScene()
    {
        _obs.Scene = "Mine";
        var worker = Start();

        worker.Observe(_onJob, SceneNames.None);
        await ObsIsAsync(RecordingMode.Recording, "Mine");
        worker.Observe(_jobPaused, SceneNames.None);
        await ObsIsAsync(RecordingMode.Paused, "Mine");
        worker.Observe(_noGame, SceneNames.None);
        await ObsIsAsync(RecordingMode.Off, "Mine");

        _obs.Commands.Should().Be("Start, Pause, Stop");
        worker.Status.Wanted.ToString().Should().Be("Off");
    }

    [Fact]
    public async Task Observe_OtherSceneInAJob_SwitchesInTheSameRecordingAndLink()
    {
        _obs.Scenes.Add("Track");
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        worker.Observe(_onJob, TruckGame.Scenes(_onJob) with { Playing = "Track" });
        await ObsIsAsync(RecordingMode.Recording, "Track");

        _obs.Commands.Should().Be("Drive, Start, Track");
        (_obs.Recordings, _obs.Connections).Should().Be((1, 1));
    }

    [Fact]
    public async Task RefreshNames_SceneAddedInObs_IsListedAndNoLongerMissing()
    {
        _obs.Scenes.Remove("Drive");
        var worker = Start();
        await UntilAsync(() => worker.Status.Problem == "OBS has no scene named Drive.");
        worker.Status.Scenes.Should().BeEquivalentTo("Pause", "Stop");
        _obs.Scenes.Add("Drive");

        worker.RefreshNames();

        await UntilAsync(() => worker.Status.Problem is null);
        worker.Status.Scenes.Should().BeEquivalentTo("Pause", "Stop", "Drive");
        _obs.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task Configure_WatchOnlySwitchedOffInAJob_StartsRecording()
    {
        var worker = Start(watchOnly: true);
        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.Differences == 1);

        worker.Configure(TruckGame.Options(_obs.Endpoint));

        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Status.WatchOnly.Should().BeFalse();
    }

    [Fact]
    public async Task WatchOnly_AJob_SendsNothingAndCompares()
    {
        var worker = Start(watchOnly: true);
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);

        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.Differences == 1);
        _obs.Scene = "Pause"; // what the current recording setup does
        await _obs.ByHandAsync(RecordingMode.Paused);
        worker.Observe(_jobPaused);
        await UntilAsync(() => worker.Status.Matches == 1);

        _obs.Commands.Should().BeEmpty();
        _kept.Should().BeNull();
        _log.Lines.Should().Contain("Watch only: would bring OBS to Recording on Drive.");
        _log.Lines.Should().Contain("Watch only: OBS differs, it is Off on Stop.");
        _log.Lines.Should().Contain("Watch only: OBS is there.");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PauseStuck_NothingRecorded_IsSaidOnceUntilObsIsRestarted(bool watchOnly)
    {
        _obs.PauseStuck = true;
        var worker = Start(watchOnly);

        await UntilAsync(() => worker.Status.PauseStuck);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        worker.Status.Trouble.Should().Be(RecorderStatus.PauseStuckText);
        Said(RecorderStatus.PauseStuckText).Should().Be(1);
        _obs.Dispose();
        await UntilAsync(() => worker.Status.Link == LinkState.Away);
        worker.Status.Trouble.Should().BeNull("without a link the page says that instead");
        _obs = new FakeObs(_obs.Port);

        await UntilAsync(() => Said("OBS's pause is no longer stuck.") == 1);
        await UntilAsync(() => worker.Status.Link == LinkState.Connected);
        worker.Status.PauseStuck.Should().BeFalse();
        _obs.Commands.Should().BeEmpty();
    }

    [Fact]
    public async Task PauseStuck_AWholeJob_RecordsWithoutAResume()
    {
        _obs.PauseStuck = true;
        var worker = Start();
        await UntilAsync(() => worker.Status.PauseStuck);

        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Recording, "Pause");
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Status.Trouble.Should().Be(RecorderStatus.PauseStuckText);
        worker.Observe(_noGame);
        await ObsIsAsync(RecordingMode.Off, "Stop");

        _obs.Commands.Should().Be("Drive, Start, Pause, Drive, Stop, Stop");
        Said(RecorderStatus.PauseStuckText).Should().Be(1);
    }

    [Fact]
    public async Task PauseStuck_BeginsWhenARecordingStops_IsSaidBeforeTheNextJob()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Status.PauseStuck.Should().BeFalse();

        _obs.PauseStuck = true; // a pause came while OBS was stopping
        worker.Observe(_driving);

        await UntilAsync(() => worker.Status.PauseStuck);
        _obs.Mode.Should().Be(RecordingMode.Off);
    }

    [Fact]
    public async Task PauseStuck_FirstSeenInTheMiddleOfARecording_IsKnownFromTheRefusedResumes()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Dispose();
        _obs.PauseStuck = true;
        worker = Start();

        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.PauseStuck);
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Recording, "Pause");
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        _obs.Commands.Should().Be("Drive, Start, Resume, Resume, Pause, Drive");
        worker.Status.Trouble.Should().Be(RecorderStatus.PauseStuckText);
        _obs.Recordings.Should().Be(1);
    }

    [Fact]
    public async Task Observe_ResumeRefusedForAnotherReason_IsNotAStuckPause()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Paused, "Pause");

        _obs.Refuses = "ResumeRecord";
        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.Problem is not null);

        worker.Status.Trouble.Should().Be("OBS refused ResumeRecord (702: no).");
        worker.Status.PauseStuck.Should().BeFalse();
        _obs.Refuses = null;
        worker.Observe(_jobPaused);
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
    }

    [Fact]
    public async Task NotOwn_RecordingStartedByHand_IsSaidWhileAJobWantsOneAndGoesWhenItIsStopped()
    {
        await _obs.ByHandAsync(RecordingMode.Recording);
        var worker = Start();
        worker.Observe(_driving);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Status.Trouble.Should().BeNull("nothing is to be recorded without a job");

        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.NotOwn);
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Recording, "Pause");
        worker.Status.Trouble.Should().Be(RecorderStatus.NotOwnText);
        Said(RecorderStatus.NotOwnText).Should().Be(1);

        await _obs.ByHandAsync(RecordingMode.Off);
        await UntilAsync(() => !worker.Status.NotOwn);
        worker.Observe(_onJob); // as the text says: the plugin's own starts when the game goes on
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        _obs.Recordings.Should().Be(2);
        worker.Status.Trouble.Should().BeNull();
    }

    [Fact]
    public async Task NotOwn_JobEndsWithARecordingStartedByHand_IsNoLongerSaid()
    {
        await _obs.ByHandAsync(RecordingMode.Recording);
        var worker = Start();
        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.NotOwn);

        worker.Observe(_driving);

        await UntilAsync(() => !worker.Status.NotOwn);
        _obs.Mode.Should().Be(RecordingMode.Recording);
    }

    [Fact]
    public async Task NotOwn_StoppedAndStartedByHandInAJob_SaysOnlyWhenThePluginRecordsAgain()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        await _obs.ByHandAsync(RecordingMode.Off);
        await UntilAsync(() => worker.Status.Problem is not null);
        await _obs.ByHandAsync(RecordingMode.Recording);
        await UntilAsync(() => worker.Status.Recording == RecordingMode.Recording);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        worker.Status.Trouble.Should().Be("The recording was stopped in OBS. The next one starts as usual.");
    }

    /// <summary>Records a job and ends it, with an OBS that still finishes the file for a while after it reported the stop.</summary>
    private async Task<RecorderWorker> FinishingAsync(TimeSpan lag)
    {
        _obs.Dispose();
        _obs = new FakeObs { StopLag = lag };
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Observe(_driving);
        await UntilAsync(() => _obs.Mode == RecordingMode.Off && !_log.Lines.IsEmpty && _log.Lines.Last().StartsWith("Recording saved", StringComparison.Ordinal));
        return worker;
    }

    [Fact]
    public async Task Observe_NextJobWhileObsFinishesTheFile_IsRecorded()
    {
        var worker = await FinishingAsync(TimeSpan.FromMilliseconds(250));

        worker.Observe(_onJob);

        await ObsIsAsync(RecordingMode.Recording, "Drive");
        _obs.Commands.Should().Be("Drive, Start, Stop, Start", "OBS drops a start that comes too early");
        _obs.Recordings.Should().Be(2);
        worker.Status.Trouble.Should().BeNull();
    }

    [Fact]
    public async Task Observe_NextJobBeginsPausedWhileObsFinishesTheFile_IsNotTakenForAnothers()
    {
        var worker = await FinishingAsync(TimeSpan.FromMilliseconds(250));

        worker.Observe(_jobPaused);

        await ObsIsAsync(RecordingMode.Off, "Pause");
        worker.Observe(_onJob);

        await ObsIsAsync(RecordingMode.Recording, "Drive");
        _obs.Commands.Should().Be("Drive, Start, Stop, Pause, Drive, Start");
        Said(RecorderStatus.NotOwnText).Should().Be(0);
    }

    [Fact]
    public async Task Status_WhileObsFinishesTheFile_SaysNotRecording()
    {
        var worker = await FinishingAsync(TimeSpan.FromSeconds(5));

        await Task.Delay(300, TestContext.Current.CancellationToken);

        worker.Status.Recording.Should().Be(RecordingMode.Off);
    }

    [Fact]
    public async Task Observe_ObsNeverFinishesTheFile_GivesUpAndSaysSo()
    {
        var worker = await FinishingAsync(TimeSpan.FromHours(1));

        worker.Observe(_onJob);

        await UntilAsync(() => worker.Status.Problem is not null);
        worker.Status.Trouble.Should().Be("OBS does not finish its last recording, so this one was not started.");
        _obs.Commands.Should().Be("Drive, Start, Stop");
    }

    /// <summary>Pauses and resumes a job, with an OBS that drops a pause for a while after a resume.</summary>
    private async Task<RecorderWorker> JustResumedAsync(TimeSpan dropsPauseFor, RecorderTimings? timings = null)
    {
        _obs.Dispose();
        _obs = new FakeObs { DropsPauseFor = dropsPauseFor };
        var worker = Start(timings: timings);
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Paused, "Pause");
        worker.Observe(_onJob);
        await UntilAsync(() => _obs.Mode == RecordingMode.Recording && worker.Status.Recording == RecordingMode.Recording);
        return worker;
    }

    [Fact]
    public async Task Observe_PausedRightAfterAResume_PausesThoughObsDropsTheFirst()
    {
        var worker = await JustResumedAsync(
            TimeSpan.FromMilliseconds(300), _quick with { Change = TimeSpan.FromMinutes(1) }); // it must not wait for that

        worker.Observe(_jobPaused);

        await ObsIsAsync(RecordingMode.Paused, "Pause");
        _obs.Commands.Should().StartWith("Drive, Start, Pause, Pause, Drive, Resume, Pause, Pause");
        worker.Status.Trouble.Should().BeNull();
    }

    [Fact]
    public async Task Observe_ObsNeverDoesThePause_StopsAskingAndSaysSo()
    {
        var worker = await JustResumedAsync(TimeSpan.FromHours(1));

        worker.Observe(_jobPaused);
        await UntilAsync(() => worker.Status.Problem is not null);
        var commands = _obs.Commands;
        await Task.Delay(500, TestContext.Current.CancellationToken);

        _obs.Commands.Should().Be(commands);
        commands.Should().Be("Drive, Start, Pause, Pause, Drive, Resume, " + string.Join(", ", Enumerable.Repeat("Pause", 10)));
        worker.Status.Trouble.Should().Be("OBS did not report that its recording did pause.");
    }

    [Fact]
    public async Task Observe_DrivesOnBeforeALatePause_IsResumed()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");

        _obs.WindowHangs = true;
        worker.Observe(_jobPaused);
        await UntilAsync(() => _obs.Commands.EndsWith("Pause", StringComparison.Ordinal));
        worker.Observe(_onJob);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        _obs.WindowHangs = false;
        await UntilAsync(() => _obs.Commands.EndsWith("Resume", StringComparison.Ordinal));

        await ObsIsAsync(RecordingMode.Recording, "Drive");
        _obs.Recordings.Should().Be(1);
        worker.Status.Trouble.Should().BeNull();
    }

    [Fact]
    public async Task Observe_PausedAgainBeforeALateResume_IsPaused()
    {
        var worker = Start();
        worker.Observe(_onJob);
        await ObsIsAsync(RecordingMode.Recording, "Drive");
        worker.Observe(_jobPaused);
        await ObsIsAsync(RecordingMode.Paused, "Pause");

        _obs.WindowHangs = true;
        worker.Observe(_onJob);
        await UntilAsync(() => _obs.Commands.EndsWith("Resume", StringComparison.Ordinal));
        worker.Observe(_jobPaused);
        await Task.Delay(300, TestContext.Current.CancellationToken);
        _obs.WindowHangs = false;
        await UntilAsync(() => _obs.Commands.EndsWith("Pause", StringComparison.Ordinal));

        await ObsIsAsync(RecordingMode.Paused, "Pause");
        worker.Status.Trouble.Should().BeNull();
    }

    [Fact]
    public async Task Observe_PausedByHandLongAfterADroppedPause_IsLeftPaused()
    {
        var worker = await JustResumedAsync(TimeSpan.FromHours(1));
        worker.Observe(_jobPaused);
        await UntilAsync(() => worker.Status.Problem is not null);
        worker.Observe(_onJob);
        await Task.Delay(700, TestContext.Current.CancellationToken); // longer than a change may take

        await _obs.ByHandAsync(RecordingMode.Paused);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        _obs.Mode.Should().Be(RecordingMode.Paused, "the user did that, not the plugin");
    }

    [Fact]
    public async Task NotOwn_WatchOnly_IsNotSaid()
    {
        await _obs.ByHandAsync(RecordingMode.Recording);
        var worker = Start(watchOnly: true);

        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status.Differences == 1);
        await Task.Delay(300, TestContext.Current.CancellationToken);

        worker.Status.Trouble.Should().BeNull("another program may well do the recording then");
    }

    [Fact]
    public async Task Trouble_MoreThanOneThing_SaysAll()
    {
        _obs.PauseStuck = true;
        _obs.Scenes.Remove("Drive");
        await _obs.ByHandAsync(RecordingMode.Off);
        var worker = Start();

        worker.Observe(_onJob);
        await UntilAsync(() => worker.Status is { PauseStuck: true, Problem: not null });

        worker.Status.Trouble.Should().Be(RecorderStatus.PauseStuckText + Environment.NewLine + "OBS has no scene named Drive.");
    }

    private sealed class Log : IRecorderLog
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public void Info(string message) => Lines.Enqueue(message);

        public void Warn(string message) => Lines.Enqueue(message);
    }
}
