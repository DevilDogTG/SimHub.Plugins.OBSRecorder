using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DevDogs.ObsRecorder.Core.Obs;

namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// Keeps the link to OBS and brings OBS to the wanted state (docs/adr/ADR-0003). One task does all of it, one step at a
/// time, so commands cannot overtake each other and a slow OBS costs no threads; callers only leave a note and go on.
/// It acts when the wanted state changes and when the link comes back, and otherwise leaves OBS alone.
/// </summary>
public sealed class RecorderWorker : IDisposable
{
    /// <summary>How often a refused command is tried.</summary>
    private const int Tries = 3;

    /// <summary>How often a pause or resume is sent that OBS accepts and does not report.</summary>
    private const int TriesUnreported = 10;

    /// <summary>More steps than any way to the wanted state needs; ends a round that OBS keeps undoing.</summary>
    private const int MostSteps = 20;

    private readonly RecorderTimings _timings;
    private readonly IRecorderLog _log;
    private readonly Action<OwnRecording?> _remember;
    private readonly CancellationTokenSource _stop = new();
    private readonly AsyncSignal _wake = new();
    private readonly ConcurrentQueue<RecordingChange> _changes = new();
    private readonly object _gate = new();
    private readonly Task _running;

    // Written under _gate by any thread.
    private RecorderOptions _options;
    private DriveState _drive;
    private SceneNames _scenes = SceneNames.None;
    private WantedState _wanted;
    private RecorderStatus _status;
    private int _optionsVersion;
    private int _wantedVersion;
    private int _jobVersion;

    // Set by ConnectNow on any thread, cleared by the worker.
    private volatile bool _hurry;

    // Whether OBS has been this plugin's business: a game with a profile was seen, or its own recording was open. Never cleared.
    private volatile bool _engaged;

    // Set by RefreshNames on any thread, cleared by the worker.
    private volatile bool _namesDue;

    // Only the worker's own task changes these; Own reads the first from any thread.
    private readonly HashSet<string> _missingScenes = new(StringComparer.Ordinal);
    private readonly HashSet<string> _missingSounds = new(StringComparer.Ordinal);
    private readonly SoundKeeper _sound;
    private volatile OwnRecording? _own;
    private RecordingMode? _reported;
    private (RecordingMode Mode, DateTime Until)? _overdue;
    private bool _due;
    private int? _heldOffJob;
    private DateTime _heldOffAt;
    private bool _stopping;
    private bool _ended;
    private bool _finishing;
    private bool _pauseStuck;
    private bool _stopStuck;
    private bool _notOwn;
    private int _settledVersion;
    private string? _lastLinkProblem;

    /// <summary>
    /// Initializes a new instance of the <see cref="RecorderWorker"/> class and starts it.
    /// </summary>
    /// <param name="options">The settings.</param>
    /// <param name="own">The recording the plugin had started when SimHub last ran, if any.</param>
    /// <param name="remember">Keeps the plugin's own recording for the next run; called from any thread.</param>
    /// <param name="log">Where to write what happens.</param>
    /// <param name="timings">The waiting times; the usual ones when <see langword="null"/>.</param>
    /// <param name="changedSounds">The sound settings the plugin had changed when SimHub last ran and has to put back, if any.</param>
    /// <param name="rememberSounds">Keeps those for the next run; called from any thread.</param>
    public RecorderWorker(
        RecorderOptions options,
        OwnRecording? own,
        Action<OwnRecording?> remember,
        IRecorderLog log,
        RecorderTimings? timings = null,
        IReadOnlyList<ChangedSound>? changedSounds = null,
        Action<IReadOnlyList<ChangedSound>>? rememberSounds = null)
    {
        _options = options;
        _own = own;
        _remember = remember;
        _log = log;
        _timings = timings ?? new RecorderTimings();
        _sound = new SoundKeeper(changedSounds ?? [], rememberSounds ?? (_ => { }), log);
        _drive = DriveState.Nothing with { Known = own is null && _sound.Changed.Count == 0 };
        _wanted = WantedState.From(_drive, _scenes);
        _status = new RecorderStatus(LinkState.NotSetUp, null, null, null, _wanted, null, null, null, options.WatchOnly, 0, 0, false, false);
        _running = Task.Run(RunAsync);
    }

    /// <summary>Raised after <see cref="Status"/> changes, on any thread.</summary>
    public event EventHandler? StatusChanged;

    /// <summary>Gets the open recording the plugin started, or <see langword="null"/>.</summary>
    public OwnRecording? Own => _own;

    /// <summary>Gets the sound settings the plugin has changed and will put back.</summary>
    public IReadOnlyList<ChangedSound> ChangedSounds => _sound.Changed;

    /// <summary>Gets how things stand.</summary>
    public RecorderStatus Status
    {
        get
        {
            lock (_gate)
            {
                return _status;
            }
        }
    }

    /// <summary>
    /// Takes new settings; the link is made again when they differ.
    /// </summary>
    /// <param name="options">The settings.</param>
    public void Configure(RecorderOptions options)
    {
        lock (_gate)
        {
            if (options == _options)
            {
                return;
            }

            _options = options;
            _optionsVersion++;
        }

        SetStatus(s => s with { WatchOnly = options.WatchOnly, Matches = 0, Differences = 0 });
        _wake.Set();
    }

    /// <summary>
    /// Connects without waiting for the next try, for a user who just said that OBS is there.
    /// </summary>
    public void ConnectNow()
    {
        _hurry = true;
        _wake.Set();
    }

    /// <summary>
    /// Asks OBS for its scenes and sound sources again, for a page that offers them.
    /// </summary>
    public void RefreshNames()
    {
        _namesDue = true;
        _wake.Set();
    }

    /// <summary>
    /// Takes what the player is doing. Returns at once; safe to call from SimHub's update.
    /// </summary>
    /// <param name="drive">What the player is doing.</param>
    /// <param name="scenes">The scenes for it.</param>
    public void Observe(DriveState drive, SceneNames scenes)
    {
        WantedState wanted;
        lock (_gate)
        {
            if (drive == _drive && scenes == _scenes)
            {
                return;
            }

            if (_drive.OnJob && !drive.OnJob)
            {
                _jobVersion++; // the next job may record again after a stop by hand
            }

            var renamed = drive == _drive;
            _drive = drive;
            _scenes = scenes;
            wanted = WantedState.From(drive, scenes);
            if (wanted == _wanted)
            {
                return;
            }

            _wanted = wanted;
            if (wanted.Active || !renamed) // a scene renamed without a game is no change to act on: OBS is left alone then
            {
                _wantedVersion++;
                _engaged |= wanted.Active;
            }
        }

        SetStatus(s => s with { Wanted = wanted });
        _wake.Set();
    }

    /// <summary>
    /// Ends the link. A recording goes on in OBS: SimHub may only be restarting, and the plugin takes it up again.
    /// </summary>
    public void Dispose()
    {
        _stop.Cancel();
        try
        {
            _running.Wait(TimeSpan.FromSeconds(2));
        }
        catch (AggregateException)
        {
            // Reported by the worker itself.
        }
    }

    /// <summary>The worker: connect, serve, and connect again until disposed.</summary>
    /// <returns>A task that completes when the worker has ended.</returns>
    private async Task RunAsync()
    {
        var failures = 0;
        var unreached = false;
        while (!_stop.IsCancellationRequested)
        {
            _hurry = false; // before the settings are read: a call after this counts for the next wait
            var (options, version) = CurrentOptions();
            unreached &= !options.Enabled;
            try
            {
                if (!options.Enabled && ((_own is null && _sound.Changed.Count == 0) || options.WatchOnly || unreached))
                {
                    await StayOffAsync(unreached).ConfigureAwait(false);
                    unreached = false;
                    failures = 0;
                    continue;
                }

                if (options.Endpoint.Host.Trim().Length == 0)
                {
                    SetStatus(s => s with
                    {
                        Link = LinkState.NotSetUp,
                        LinkProblem = null,
                        LinkFailure = null,
                        Problem = null,
                        PauseStuck = false,
                        NotOwn = false,
                        StopStuck = false,
                    });
                    await _wake.WaitAsync(Timeout.InfiniteTimeSpan, _stop.Token).ConfigureAwait(false);
                    continue;
                }

                var connection = await ObsConnection.OpenAsync(options.Endpoint, _timings.Request, _stop.Token).ConfigureAwait(false);
                try
                {
                    failures = 0;
                    await ServeAsync(connection, options, version).ConfigureAwait(false);
                }
                finally
                {
                    await connection.CloseAsync().ConfigureAwait(false);
                }

                continue; // new settings: connect again at once
            }
            catch (OperationCanceledException) when (_stop.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                // Any failure ends this link only; the worker itself must go on for as long as SimHub runs.
                LinkLost(ex);
                if (!options.Enabled)
                {
                    unreached = true; // turned off means off: no more tries to end the recording
                    continue;
                }
            }

            try
            {
                await WaitToReconnectAsync(++failures, version).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
        }

        _remember(_own); // with the length last seen, so the next run knows it again
    }

    /// <summary>Leaves OBS alone, without a link, until the plugin is turned on again.</summary>
    /// <param name="unreached">Whether its own recording could not be ended because OBS was out of reach.</param>
    /// <returns>A task that completes when it is on.</returns>
    private async Task StayOffAsync(bool unreached)
    {
        const string mayRun = "The plugin was turned off while OBS was out of reach: its recording may still run there, and sound that it changed is not put back.";
        if (unreached)
        {
            _log.Warn(mayRun);
        }

        _log.Info("Turned off: OBS is left alone.");
        _sound.StopLooking();
        SetStatus(s => s with
        {
            Link = LinkState.Off,
            LinkProblem = null,
            LinkFailure = null,
            Problem = unreached ? mayRun : null,
            Scene = null,
            Recording = null,
            PauseStuck = false,
            NotOwn = false,
            StopStuck = false,
        });
        while (!CurrentOptions().Options.Enabled)
        {
            await _wake.WaitAsync(Timeout.InfiniteTimeSpan, _stop.Token).ConfigureAwait(false);
        }

        _heldOffJob = null; // turning it on asks for the recording again
        _settledVersion = CurrentWanted().Version; // a game that closed meanwhile is no reason to change OBS now
        _lastLinkProblem = null;
        _log.Info("Turned on.");
        SetStatus(s => s with { Link = LinkState.Away, Problem = null });
    }

    /// <summary>Notes that there is no link; the same problem is logged once, not on every try.</summary>
    /// <param name="ex">Why.</param>
    private void LinkLost(Exception ex)
    {
        var problem = ex is ObsException ? ex.Message : $"{ex.GetType().Name}: {ex.Message}";
        if (_lastLinkProblem != problem)
        {
            _lastLinkProblem = problem;
            _log.Warn("No link to OBS: " + problem);
        }

        if (_heldOffJob is not null && DateTime.UtcNow - _heldOffAt <= _timings.ClosingStop)
        {
            _heldOffJob = null; // the recording ended because OBS closed, not because someone stopped it
        }

        _stopping = false;
        _stopStuck = false; // OBS may have been restarted: it is asked again
        _notOwn = false; // a stuck pause is remembered: only OBS's own answer says that it is gone
        SetStatus(s => s with
        {
            Link = LinkState.Away,
            LinkProblem = problem,
            LinkFailure = (ex as ObsException)?.Failure,
            Problem = null,
            Scene = null,
            Recording = null,
            PauseStuck = false,
            NotOwn = false,
            StopStuck = false,
        });
    }

    /// <summary>Waits before the next try: longer after each failure, shorter in a game, not at all after new settings or <see cref="ConnectNow"/>.</summary>
    /// <param name="failures">How many tries failed in a row.</param>
    /// <param name="optionsVersion">The settings of the last try.</param>
    /// <returns>A task that completes when it is time.</returns>
    private async Task WaitToReconnectAsync(int failures, int optionsVersion)
    {
        var start = DateTime.UtcNow;
        while (CurrentOptions().Version == optionsVersion && !_hurry)
        {
            var longest = CurrentWanted().Wanted.Active ? _timings.LongestReconnectInGame : _timings.LongestReconnect;
            var wait = TimeSpan.FromMilliseconds(Math.Min(
                longest.TotalMilliseconds,
                _timings.FirstReconnect.TotalMilliseconds * Math.Pow(2, Math.Min(failures - 1, 10))));
            var left = start + wait - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                return;
            }

            await _wake.WaitAsync(left, _stop.Token).ConfigureAwait(false);
        }
    }

    /// <summary>Serves one connection until it ends or the settings change.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="options">The settings it was made with.</param>
    /// <param name="optionsVersion">Their version.</param>
    /// <returns>A task that completes when the settings have changed, or the plugin is off and has nothing left to end.</returns>
    /// <exception cref="ObsException">The connection ended.</exception>
    private async Task ServeAsync(
        ObsConnection connection,
        RecorderOptions options,
        int optionsVersion)
    {
        while (_changes.TryDequeue(out _))
        {
            // Reports of an earlier connection.
        }

        _ended = false;
        _stopping = false;
        _stopStuck = false;
        _overdue = null;
        connection.RecordingChanged += change =>
        {
            _changes.Enqueue(change);
            _wake.Set();
        };
        _ = connection.Closed.ContinueWith(_ => _wake.Set(), TaskScheduler.Default);

        await GreetAsync(connection, options).ConfigureAwait(false);
        await _sound.StartLinkAsync(connection, _stop.Token).ConfigureAwait(false);
        _due = CurrentWanted().Wanted.Active || _own is not null || _sound.Changed.Count > 0;
        while (CurrentOptions().Version == optionsVersion)
        {
            _stop.Token.ThrowIfCancellationRequested();
            if (connection.Closed.IsCompleted)
            {
                throw await connection.Closed.ConfigureAwait(false);
            }

            TakeChanges(options.WatchOnly);
            if (!options.Enabled && _own is null)
            {
                await BringSoundAsync(connection).ConfigureAwait(false);
                return;
            }

            var (wanted, version) = CurrentWanted();
            if (_due || version != _settledVersion)
            {
                _due = false;
                var leave = LeavesObsAlone(wanted); // until the wanted state changes
                if (options.WatchOnly)
                {
                    await (leave ? Task.CompletedTask : CompareAsync(connection, version)).ConfigureAwait(false);
                }
                else
                {
                    await (leave ? Task.CompletedTask : BringAboutAsync(connection)).ConfigureAwait(false);
                    await BringSoundAsync(connection).ConfigureAwait(false); // when the recording gave up, and what is left to put back
                }

                _settledVersion = version;
                continue;
            }

            if (_namesDue)
            {
                var problem = MissingNames();
                await ReadNamesAsync(connection).ConfigureAwait(false);
                SetStatus(s => s.Problem == problem ? s with { Problem = MissingNames() } : s);
            }

            await LookAsync(connection).ConfigureAwait(false);
            await _sound.LookAsync(connection, _stop.Token).ConfigureAwait(false);
            if (!_due) // what it saw may be news
            {
                await _wake.WaitAsync(_timings.Look, _stop.Token).ConfigureAwait(false);
            }
        }
    }

    /// <summary>
    /// Whether nothing is to be done: no game was found yet, though a recording of this plugin's is open, or none was
    /// seen at all, so that OBS is not its business.
    /// </summary>
    /// <param name="wanted">The wanted state.</param>
    /// <returns><see langword="true"/> when OBS is left as it is.</returns>
    private bool LeavesObsAlone(WantedState wanted) => !wanted.Active && !(wanted.Known && _engaged);

    /// <summary>Reads what a new connection has to know: version, scenes, and whether the open recording is the plugin's own.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="options">The settings.</param>
    /// <returns>A task that completes when it is known.</returns>
    private async Task GreetAsync(ObsConnection connection, RecorderOptions options)
    {
        var obsVersion = await connection.GetVersionAsync(_stop.Token).ConfigureAwait(false);
        await ReadNamesAsync(connection).ConfigureAwait(false);
        var recording = await connection.GetRecordingAsync(_stop.Token).ConfigureAwait(false);
        if (_own is not null && (recording.Mode == RecordingMode.Off || !_own.CanBe(recording.Length, DateTime.UtcNow)))
        {
            Disown();
        }

        _engaged |= _own is not null;
        var problem = MissingNames();
        _lastLinkProblem = null;
        _log.Info($"Connected to OBS {obsVersion}{(options.WatchOnly ? ", watching only" : "")}{(_own is null ? "" : "; its recording is this plugin's")}.");
        if (problem is not null)
        {
            _log.Warn(problem);
        }

        SetStatus(s => s with { Link = LinkState.Connected, ObsVersion = obsVersion, LinkProblem = null, LinkFailure = null, Problem = problem });
    }

    /// <summary>
    /// Reads OBS's scenes, and its sound sources when the settings name one or the page is open, and notes which of the settings'
    /// names it does not have.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <returns>A task that completes when it is known.</returns>
    private async Task ReadNamesAsync(ObsConnection connection)
    {
        var forPage = _namesDue;
        _namesDue = false; // before asking: a call after this counts for the next time
        var options = CurrentOptions().Options;
        var scenes = await connection.GetScenesAsync(_stop.Token).ConfigureAwait(false);
        _missingScenes.Clear();
        _missingScenes.UnionWith(options.Scenes.Except(scenes));
        SetStatus(s => s.Scenes?.SequenceEqual(scenes) == true ? s : s with { Scenes = scenes });

        _missingSounds.Clear();
        if (forPage || options.Sounds is { Count: > 0 })
        {
            var sources = await connection.GetSoundSourcesAsync(_stop.Token).ConfigureAwait(false);
            _missingSounds.UnionWith((options.Sounds ?? new NameSet([])).Except(sources));
            SetStatus(s => s.SoundSources?.SequenceEqual(sources) == true ? s : s with { SoundSources = sources });
        }
    }

    /// <summary>The problem to show for scenes and sound sources OBS does not have.</summary>
    /// <returns>The text, or <see langword="null"/> when it has them all.</returns>
    private string? MissingNames()
    {
        var all = new List<string>();
        if (_missingScenes.Count > 0)
        {
            all.Add("OBS has no scene named " + string.Join(" or ", _missingScenes) + ".");
        }

        if (_missingSounds.Count > 0)
        {
            all.Add("OBS has no sound source named " + string.Join(" or ", _missingSounds) + ".");
        }

        return all.Count == 0 ? null : string.Join(" ", all);
    }

    /// <summary>Brings the sound to what is wanted. Nothing is changed while it is not known what the game does.</summary>
    /// <param name="connection">The connection.</param>
    /// <returns>A task that completes when it is there.</returns>
    private async Task BringSoundAsync(ObsConnection connection)
    {
        var (wanted, _) = CurrentWanted();
        if (wanted.Known && await _sound.BringAboutAsync(connection, wanted.Sounds, _missingSounds, _stop.Token).ConfigureAwait(false) is { } problem)
        {
            Report(problem);
        }
    }

    /// <summary>Brings OBS to the wanted state, following it when it changes on the way.</summary>
    /// <param name="connection">The connection.</param>
    /// <returns>A task that completes when OBS is there, or refused.</returns>
    private async Task BringAboutAsync(ObsConnection connection)
    {
        if (_missingScenes.Count + _missingSounds.Count > 0)
        {
            await ReadNamesAsync(connection).ConfigureAwait(false); // it may have been added since
        }

        if (_heldOffJob != CurrentJob())
        {
            SetStatus(s => s with { Problem = MissingNames() });
        }

        var refusals = 0;
        var unreported = 0;
        for (var i = 0; i < MostSteps; i++)
        {
            TakeChanges(false);
            var (wanted, _) = CurrentWanted();
            if (LeavesObsAlone(wanted))
            {
                return;
            }

            var (scene, recording) = await LookAsync(connection).ConfigureAwait(false);
            var step = _stopStuck
                ? RecordingStep.None // it would refuse or drop anything else, and one more stop does not help
                : RecordingPlan.Next(
                    wanted.Recording, recording.Mode, _own is not null, _heldOffJob == CurrentJob(), _pauseStuck, wanted.Known);

            // The recording should show neither the paused nor the stopped scene, and not have their sound: leave the recording first.
            if (step is not (RecordingStep.Stop or RecordingStep.Pause))
            {
                await BringSoundAsync(connection).ConfigureAwait(false);
            }

            if (wanted.Scene is { } next && scene != next && !_missingScenes.Contains(next) && step is not (RecordingStep.Stop or RecordingStep.Pause))
            {
                await SwitchSceneAsync(connection, next).ConfigureAwait(false);
                continue;
            }

            if (step == RecordingStep.None)
            {
                return;
            }

            if (step == RecordingStep.Start && _finishing)
            {
                await Task.Delay(_timings.RefusedRetry, _stop.Token).ConfigureAwait(false); // OBS would accept it and drop it
                continue;
            }

            try
            {
                if (await StepAsync(connection, step).ConfigureAwait(false))
                {
                    refusals = 0;
                    unreported = 0;
                }
                else if (step == RecordingStep.Stop)
                {
                    StopIsStuck(); // the scene and sound go on without it
                }
                else if (step == RecordingStep.Start || ++unreported == TriesUnreported)
                {
                    Report($"OBS did not report that its recording did {step.ToString().ToLowerInvariant()}.");
                    return;
                }
                else
                {
                    _log.Info("OBS has not reported that yet; looking again.");
                }
            }
            catch (ObsException ex) when (ex.Failure == ObsFailure.Refused)
            {
                refusals++;
                if (step == RecordingStep.Resume && ex.Code == ObsException.NotPausedCode && refusals > 1)
                {
                    PauseIsStuck(true); // asked in between, it still said paused: nobody else has resumed it
                    continue;
                }

                if (refusals == Tries)
                {
                    Report(ex.Message);
                    return;
                }

                await Task.Delay(_timings.RefusedRetry, _stop.Token).ConfigureAwait(false);
            }
        }

        Report(_finishing
            ? "OBS does not finish its last recording, so this one was not started."
            : "OBS did not stay in the wanted state.");
    }

    /// <summary>Switches the scene; a scene OBS does not have is reported and not asked for again on this link.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="scene">The scene.</param>
    /// <returns>A task that completes when it is done.</returns>
    private async Task SwitchSceneAsync(ObsConnection connection, string scene)
    {
        try
        {
            await connection.SetSceneAsync(scene, _stop.Token).ConfigureAwait(false);
            _log.Info($"Scene {scene}.");
        }
        catch (ObsException ex) when (ex.Failure == ObsFailure.Refused)
        {
            _missingScenes.Add(scene);
            Report(ex.Code == ObsException.NotFoundCode ? $"OBS has no scene named {scene}." : ex.Message);
        }
    }

    /// <summary>
    /// Sends one recording command and waits until OBS reports that it is done. A pause or resume gets less time than the
    /// others: OBS says yes to a pause that comes too soon after a resume and drops it, and asking for one twice does no harm.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="step">The command.</param>
    /// <returns><see langword="true"/> when OBS reported a change, <see langword="false"/> when it took too long.</returns>
    private async Task<bool> StepAsync(ObsConnection connection, RecordingStep step)
    {
        _reported = null;
        _stopping = step == RecordingStep.Stop;
        try
        {
            await connection.SendAsync(step, _stop.Token).ConfigureAwait(false);
        }
        catch (ObsException)
        {
            _stopping = false;
            throw;
        }

        _log.Info($"{step} recording.");
        if (step == RecordingStep.Start)
        {
            _own = new OwnRecording(DateTime.UtcNow, TimeSpan.Zero);
            _remember(_own);
        }

        var sentAt = DateTime.UtcNow;
        var end = sentAt + step switch
        {
            RecordingStep.Start => _timings.Change,
            RecordingStep.Stop => _timings.Stop,
            _ => _timings.Confirm,
        };
        while (_reported is null)
        {
            var left = end - DateTime.UtcNow;
            if (left <= TimeSpan.Zero)
            {
                if (step is RecordingStep.Pause or RecordingStep.Resume)
                {
                    _overdue = (step == RecordingStep.Pause ? RecordingMode.Paused : RecordingMode.Recording, sentAt + _timings.Change);
                }

                return false;
            }

            await _wake.WaitAsync(left, _stop.Token).ConfigureAwait(false);
            if (connection.Closed.IsCompleted)
            {
                throw await connection.Closed.ConfigureAwait(false);
            }

            TakeChanges(false);
        }

        return true;
    }

    /// <summary>Takes OBS's reports. A stop that nobody asked for holds recording off until the next job.</summary>
    /// <param name="watchOnly">Whether the plugin only watches; then nothing is its own.</param>
    private void TakeChanges(bool watchOnly)
    {
        while (_changes.TryDequeue(out var change))
        {
            _reported = change.Mode;
            if (_overdue is { } overdue)
            {
                _due |= change.Mode == overdue.Mode && DateTime.UtcNow < overdue.Until; // done late: it may be unwanted by now
                _overdue = null;
            }

            _ended = change.Mode == RecordingMode.Off;
            if (_ended)
            {
                StopIsDone();
            }

            SetStatus(s => s with { Recording = change.Mode });
            if (watchOnly || change.Mode != RecordingMode.Off)
            {
                continue;
            }

            if (_stopping)
            {
                _log.Info($"Recording saved{FileName(change.File)}.");
            }
            else if (_own is not null)
            {
                _heldOffJob = CurrentJob();
                _heldOffAt = DateTime.UtcNow;
                Report("The recording was stopped in OBS. The next one starts as usual.");
            }

            _stopping = false;
            Disown();
        }
    }

    /// <summary>
    /// Asks OBS for its scene and recording, keeps the length of the plugin's own recording, and notes a stuck pause and a
    /// recording that is not the plugin's. One that OBS reported as stopped is off, though OBS's status says recording until
    /// it has finished the file.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <returns>The scene and the recording.</returns>
    private async Task<(string Scene, RecordingStatus Recording)> LookAsync(ObsConnection connection)
    {
        var scene = await connection.GetSceneAsync(_stop.Token).ConfigureAwait(false);
        var recording = await connection.GetRecordingAsync(_stop.Token).ConfigureAwait(false);
        _finishing = _ended && recording.Mode != RecordingMode.Off;
        if (_finishing)
        {
            recording = recording with { Mode = RecordingMode.Off };
        }

        if (_stopStuck && recording.Mode == RecordingMode.Off)
        {
            await Task.Delay(_timings.RefusedRetry, _stop.Token).ConfigureAwait(false); // its report may be on the way
            TakeChanges(false);
        }

        if (_stopStuck && recording.Mode == RecordingMode.Off)
        {
            _log.Info("OBS says that nothing is recorded any more.");
            _stopping = false;
            StopIsDone();
            Disown();
        }

        if (_own is not null && recording.Mode != RecordingMode.Off)
        {
            _own = _own with { Seen = recording.Length };
        }

        if (recording.Mode != RecordingMode.Paused)
        {
            PauseIsStuck(recording.SaysPaused); // an open recording that says paused may well be paused
        }

        var notOwn = IsNotOwn(recording.Mode);
        if (notOwn && !_notOwn)
        {
            _log.Warn(RecorderStatus.NotOwnText);
        }

        _notOwn = notOwn;
        SetStatus(s => s with { Scene = scene, Recording = recording.Mode, PauseStuck = _pauseStuck, NotOwn = notOwn });
        return (scene, recording);
    }

    /// <summary>
    /// Notes that OBS does not finish the plugin's recording. More stops do not help, and nothing else can be recorded meanwhile, so
    /// the recording is left alone until OBS reports the stop after all, says that nothing is recorded, or was restarted.
    /// </summary>
    private void StopIsStuck()
    {
        _stopStuck = true;
        _log.Warn(RecorderStatus.StopStuckText);
        SetStatus(s => s with { StopStuck = true });
    }

    /// <summary>Notes that OBS has stopped. When that took too long, what is wanted now may still have to be started.</summary>
    private void StopIsDone()
    {
        if (_stopStuck)
        {
            _stopStuck = false;
            _due = true;
            SetStatus(s => s with { StopStuck = false });
        }
    }

    /// <summary>
    /// Notes whether OBS's pause is stuck. OBS takes its paused flag back when a recording is stopped, but a pause that comes
    /// while it is still stopping sets the flag again, and no later recording clears it: OBS then says paused, refuses to
    /// resume, and does not pause, until it is restarted.
    /// </summary>
    /// <param name="stuck">Whether it is.</param>
    private void PauseIsStuck(bool stuck)
    {
        if (stuck == _pauseStuck)
        {
            return;
        }

        _pauseStuck = stuck;
        if (stuck)
        {
            _log.Warn(RecorderStatus.PauseStuckText);
        }
        else
        {
            _log.Info("OBS's pause is no longer stuck.");
        }
    }

    /// <summary>
    /// Whether a job should be recorded and a recording is open that the plugin did not start. Not when the player stopped the
    /// plugin's own in this job: that has its own message.
    /// </summary>
    /// <param name="mode">What OBS's recording does.</param>
    /// <returns><see langword="true"/> when that is so.</returns>
    private bool IsNotOwn(RecordingMode mode) =>
        mode != RecordingMode.Off
        && _own is null
        && !CurrentOptions().Options.WatchOnly
        && CurrentWanted().Wanted is { Known: true, Recording: not RecordingMode.Off }
        && _heldOffJob != CurrentJob();

    /// <summary>Watch only: lets the current recording setup do its work, then compares and logs.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="version">The wanted state's version.</param>
    /// <returns>A task that completes when it is compared, or the wanted state has changed again.</returns>
    private async Task CompareAsync(ObsConnection connection, int version)
    {
        var (wanted, _) = CurrentWanted();
        _log.Info($"Watch only: would bring OBS to {wanted}.");
        var end = DateTime.UtcNow + _timings.WatchSettle;
        while (DateTime.UtcNow < end)
        {
            await _wake.WaitAsync(Longer(end - DateTime.UtcNow), _stop.Token).ConfigureAwait(false);
            if (connection.Closed.IsCompleted || CurrentWanted().Version != version || !CurrentOptions().Options.Enabled)
            {
                return;
            }
        }

        var (scene, recording) = await LookAsync(connection).ConfigureAwait(false);
        var sounds = await OtherSoundsAsync(connection, wanted.Sounds).ConfigureAwait(false);
        if ((wanted.Scene is null || scene == wanted.Scene) && IsRight(wanted.Recording, recording.Mode) && sounds.Count == 0)
        {
            _log.Info("Watch only: OBS is there.");
            SetStatus(s => s with { Matches = s.Matches + 1 });
        }
        else
        {
            _log.Warn($"Watch only: OBS differs, it is {string.Join(", ", sounds.Prepend($"{recording.Mode} on {scene}"))}.");
            SetStatus(s => s with { Differences = s.Differences + 1 });
        }
    }

    /// <summary>Watch only: whether OBS's recording does what the plugin would have it do. One that should be paused need not have begun.</summary>
    /// <param name="wanted">What it should do.</param>
    /// <param name="now">What it does.</param>
    /// <returns><see langword="true"/> when that is right.</returns>
    private static bool IsRight(RecordingMode wanted, RecordingMode now) =>
        now == wanted || (wanted == RecordingMode.Paused && now == RecordingMode.Off);

    /// <summary>Watch only: the sound sources that are set otherwise than wanted.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="wanted">What is wanted.</param>
    /// <returns>How they are set, in words.</returns>
    private async Task<IReadOnlyList<string>> OtherSoundsAsync(ObsConnection connection, SoundSet wanted)
    {
        var others = new List<string>();
        foreach (var setting in wanted.Where(w => !_missingSounds.Contains(w.Source)))
        {
            var now = await connection.GetSoundAsync(setting.Kind, setting.Source, _stop.Token).ConfigureAwait(false);
            if (!setting.Is(now))
            {
                others.Add((setting with { Value = now }).ToString());
            }
        }

        return others;
    }

    /// <summary>No recording is the plugin's own any more.</summary>
    private void Disown()
    {
        if (_own is not null)
        {
            _own = null;
            _remember(null);
        }
    }

    /// <summary>Logs a problem and shows it on the page.</summary>
    /// <param name="problem">The problem.</param>
    private void Report(string problem)
    {
        _log.Warn(problem);
        SetStatus(s => s with { Problem = problem });
    }

    /// <summary>The settings in effect.</summary>
    /// <returns>The settings and their version.</returns>
    private (RecorderOptions Options, int Version) CurrentOptions()
    {
        lock (_gate)
        {
            return (_options, _optionsVersion);
        }
    }

    /// <summary>The wanted state in effect. While the plugin is off that is no recording, on the scene OBS has.</summary>
    /// <returns>The state and its version.</returns>
    private (WantedState Wanted, int Version) CurrentWanted()
    {
        lock (_gate)
        {
            return (_options.Enabled ? _wanted : new WantedState(false, null, RecordingMode.Off), _wantedVersion);
        }
    }

    /// <summary>The number of the current job.</summary>
    /// <returns>A number that changes when a job ends.</returns>
    private int CurrentJob()
    {
        lock (_gate)
        {
            return _jobVersion;
        }
    }

    /// <summary>Changes the status and raises <see cref="StatusChanged"/> when it differs.</summary>
    /// <param name="next">Makes the new status from the old one.</param>
    private void SetStatus(Func<RecorderStatus, RecorderStatus> next)
    {
        lock (_gate)
        {
            var status = next(_status);
            if (status == _status)
            {
                return;
            }

            _status = status;
        }

        StatusChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>A span that is not negative.</summary>
    /// <param name="span">The span.</param>
    /// <returns>The span, or zero.</returns>
    private static TimeSpan Longer(TimeSpan span) => span < TimeSpan.Zero ? TimeSpan.Zero : span;

    /// <summary>A file's name without its folder, for the log.</summary>
    /// <param name="path">The path as OBS gave it.</param>
    /// <returns>The name in the form <c>: name</c>, or nothing.</returns>
    private static string FileName(string? path) =>
        path is null or "" ? "" : ": " + path.Substring(path.LastIndexOfAny(['/', '\\']) + 1);
}
