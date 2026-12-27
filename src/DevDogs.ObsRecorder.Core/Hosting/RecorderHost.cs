using System;
using System.Threading;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Hosting;

/// <summary>
/// The recorder that outlives a single plugin instance (docs/adr/ADR-0003): it reads the drive, watches the sending
/// program and runs the worker.
/// </summary>
public sealed class RecorderHost : IDisposable
{
    private readonly Func<string, bool> _isRunning;
    private readonly IRecorderLog _log;
    private readonly DriveTracker _tracker;
    private readonly object _gate = new();
    private readonly Timer _timer;
    private volatile string? _process;
    private volatile bool _processRuns;
    private int _looking;

    /// <summary>
    /// Initializes a new instance of the <see cref="RecorderHost"/> class and starts connecting.
    /// </summary>
    /// <param name="options">The recorder's settings.</param>
    /// <param name="requiredProcess">The program that has to run for recording, or <see langword="null"/>.</param>
    /// <param name="own">The recording the plugin had started when SimHub last ran, if any.</param>
    /// <param name="remember">Keeps the plugin's own recording for the next run.</param>
    /// <param name="log">Where to write what happens.</param>
    /// <param name="isRunning">Whether a process of a name runs.</param>
    /// <param name="interval">How often to look for the program; every second when <see langword="null"/>.</param>
    public RecorderHost(
        RecorderOptions options,
        string? requiredProcess,
        OwnRecording? own,
        Action<OwnRecording?> remember,
        IRecorderLog log,
        Func<string, bool> isRunning,
        TimeSpan? interval = null)
    {
        _isRunning = isRunning;
        _log = log;
        _process = requiredProcess;
        _tracker = new DriveTracker(midJob: own is not null);
        Worker = new RecorderWorker(options, own, remember, log);
        _timer = new Timer(_ => Look(), null, TimeSpan.Zero, interval ?? TimeSpan.FromSeconds(1));
    }

    /// <summary>Gets the worker.</summary>
    public RecorderWorker Worker { get; }

    /// <summary>Gets what the player is doing.</summary>
    public DriveState Drive { get; private set; } = DriveState.Nothing;

    /// <summary>Gets a value indicating whether a truck game runs without anyone telling whether a job is on.</summary>
    public bool JobUnknown { get; private set; }

    /// <summary>
    /// Takes new settings.
    /// </summary>
    /// <param name="options">The recorder's settings.</param>
    /// <param name="requiredProcess">The program that has to run for recording, or <see langword="null"/>.</param>
    public void Configure(RecorderOptions options, string? requiredProcess)
    {
        if (requiredProcess != _process)
        {
            _processRuns = false;
            _process = requiredProcess;
            ThreadPool.QueueUserWorkItem(_ => Look());
        }

        Worker.Configure(options);
    }

    /// <summary>
    /// Takes one look at SimHub's data. Returns at once.
    /// </summary>
    /// <param name="gameName">SimHub's code of the selected game.</param>
    /// <param name="gameProcessRunning">Whether its process runs.</param>
    /// <param name="gamePaused">Whether SimHub calls the game paused.</param>
    /// <param name="jobInProgress">The job property's value.</param>
    /// <param name="gameClock">The game clock property's value.</param>
    /// <param name="now">The current time.</param>
    public void Observe(
        string? gameName,
        bool gameProcessRunning,
        bool gamePaused,
        object? jobInProgress,
        object? gameClock,
        DateTime now)
    {
        lock (_gate)
        {
            Drive = _tracker.Update(
                new DriveReading(
                    gameName,
                    gameProcessRunning,
                    gamePaused,
                    SimHubValue.Flag(jobInProgress),
                    SimHubValue.Number(gameClock),
                    _process is null ? null : _processRuns),
                now);
            JobUnknown = Drive.GameOn && !_tracker.JobKnown;
        }

        Worker.Observe(Drive);
    }

    /// <summary>Stops looking and ends the link; a recording goes on in OBS.</summary>
    public void Dispose()
    {
        _timer.Dispose();
        Worker.Dispose();
    }

    /// <summary>Looks whether the required program runs; skipped while an earlier look is still busy.</summary>
    private void Look()
    {
        if (_process is not { } process || Interlocked.Exchange(ref _looking, 1) == 1)
        {
            return;
        }

        try
        {
            var runs = _isRunning(process);
            if (process == _process)
            {
                _processRuns = runs;
            }
        }
        catch (Exception ex)
        {
            // A timer callback must not throw: it would end SimHub.
            _log.Warn($"Could not check whether {process} runs: {ex.Message}");
        }
        finally
        {
            Volatile.Write(ref _looking, 0);
        }
    }
}
