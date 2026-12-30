using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Hosting;

/// <summary>
/// The recorder that outlives a single plugin instance (docs/adr/ADR-0003): it chooses the profile (docs/adr/ADR-0005), reads
/// the game by it, watches the sending program and runs the worker.
/// </summary>
public sealed class RecorderHost : IDisposable
{
    private readonly Func<string, bool> _isRunning;
    private readonly IRecorderLog _log;
    private readonly ProfileTracker _tracker;
    private readonly ProfilePicks _picks;
    private readonly NoGame _noGame = new();
    private readonly object _gate = new();
    private readonly Timer _timer;
    private volatile string? _process;
    private volatile bool _processRuns;
    private volatile bool _processMissing; // looked for and not there; both are no before the first look
    private volatile RecordingProfile? _shown;
    private volatile IReadOnlyList<ConditionReadout>? _readout;
    private int _looking;

    // Used in Observe only.
    private readonly ConditionList _shownConditions = new();
    private RecordingProfile? _readShown;

    // Guarded by _gate.
    private HostSettings _settings;
    private string? _game;
    private string? _selected;
    private string? _gameThatRuns;
    private bool _started;

    /// <summary>
    /// Initializes a new instance of the <see cref="RecorderHost"/> class and starts connecting.
    /// </summary>
    /// <param name="settings">The settings.</param>
    /// <param name="own">The recording the plugin had started when SimHub last ran, if any.</param>
    /// <param name="remember">Keeps the plugin's own recording for the next run.</param>
    /// <param name="picks">The profiles that were picked when SimHub last ran.</param>
    /// <param name="log">Where to write what happens.</param>
    /// <param name="isRunning">Whether a process of a name runs.</param>
    /// <param name="interval">How often to look for the program; every second when <see langword="null"/>.</param>
    /// <param name="changedSounds">The sound settings the plugin had changed when SimHub last ran and has to put back, if any.</param>
    /// <param name="rememberSounds">Keeps those for the next run.</param>
    public RecorderHost(
        HostSettings settings,
        OwnRecording? own,
        Action<OwnRecording?> remember,
        ProfilePicks picks,
        IRecorderLog log,
        Func<string, bool> isRunning,
        TimeSpan? interval = null,
        IReadOnlyList<ChangedSound>? changedSounds = null,
        Action<IReadOnlyList<ChangedSound>>? rememberSounds = null)
    {
        _isRunning = isRunning;
        _log = log;
        _settings = settings;
        _picks = picks;
        _process = settings.RequiredProcess;
        Worker = new RecorderWorker(
            settings.Options,
            own,
            remember,
            log,
            null,
            changedSounds,
            rememberSounds);
        _tracker = new ProfileTracker(midRecording: own is not null || Worker.ChangedSounds.Count > 0);
        _timer = new Timer(_ => Look(), null, TimeSpan.Zero, interval ?? TimeSpan.FromSeconds(1));
    }

    /// <summary>Gets the worker.</summary>
    public RecorderWorker Worker { get; }

    /// <summary>Gets what the player is doing.</summary>
    public DriveState Drive { get; private set; } = DriveState.Nothing;

    /// <summary>Gets the profile for SimHub's game; <see langword="null"/> when there is none, so that nothing is recorded.</summary>
    public RecordingProfile? Profile { get; private set; }

    /// <summary>Gets a value indicating whether that profile was picked, not chosen by the game.</summary>
    public bool IsPicked { get; private set; }

    /// <summary>Gets SimHub's game, for the page; <see cref="NoGame.Code"/> while none runs and a profile is for that.</summary>
    public string? Playing { get; private set; }

    /// <summary>Gets which condition of the profile in use has no answer, and why.</summary>
    public string? FormulaProblem { get; private set; }

    /// <summary>Gets the program that has to run for recording, while a game with a profile runs and that program does not.</summary>
    public string? MissingProgram { get; private set; }

    /// <summary>Gets everything that is wrong, one per line and the most basic first; <see langword="null"/> when nothing is.</summary>
    public string? Problem
    {
        get
        {
            var status = Worker.Status;
            if (status.Link == LinkState.Off)
            {
                return status.Problem;
            }

            var missing = MissingProgram is { } program
                ? $"Nothing is recorded: {program} does not run on this PC. Start it, or switch off \"Only while a program runs here\"."
                : null;
            var all = new[] { missing, status.LinkProblem ?? FormulaProblem ?? status.Trouble }.Where(p => p is not null).ToList();
            return all.Count == 0 ? null : string.Join(Environment.NewLine, all);
        }
    }

    /// <summary>Gets how the conditions of the profile given to <see cref="Show"/> stand.</summary>
    public IReadOnlyList<ConditionReadout>? Readout => _readout;

    /// <summary>
    /// Takes new settings.
    /// </summary>
    /// <param name="settings">The settings.</param>
    public void Configure(HostSettings settings)
    {
        if (settings.RequiredProcess != _process)
        {
            _processRuns = false;
            _processMissing = false;
            _process = settings.RequiredProcess;
            ThreadPool.QueueUserWorkItem(_ => Look());
        }

        lock (_gate)
        {
            _settings = settings;
        }

        Worker.Configure(settings.Options);
    }

    /// <summary>
    /// Takes one look at SimHub's data. Asks the formulas, and never waits for OBS.
    /// </summary>
    /// <param name="look">What SimHub says about the game.</param>
    /// <param name="formulas">SimHub's formula engine.</param>
    /// <param name="now">The current time.</param>
    public void Observe(
        GameLook look,
        IFormulas formulas,
        DateTime now)
    {
        SceneNames scenes;
        lock (_gate)
        {
            _selected = look.Game;
            if (_noGame.IsNow(look.ProcessRuns, now) && _settings.Profiles.Any(p => p.IsFor(NoGame.Code)))
            {
                look = new GameLook(NoGame.Code, true); // from here on a game like any other
            }

            _game = look.Game;
            var chosen = Choose();
            Drive = _tracker.Update(look, chosen, formulas, _process is null || _processRuns, now);
            FormulaProblem = _tracker.Problem;
            NoteMissingProgram();
            Playing = _game;
            scenes = new SceneNames(_tracker.Scene, Named(_settings.StoppedScene)) { Sounds = _tracker.Sounds };
            ForgetPicks(look, chosen);
        }

        Worker.Observe(Drive, scenes);
        ReadShown(formulas, now);
    }

    /// <summary>
    /// Picks a profile for SimHub's game, as a button does.
    /// </summary>
    /// <param name="number">The profile's number; <see langword="null"/> goes back to the automatic choice.</param>
    public void Pick(int? number) => Pick(profiles =>
        number is null ? (true, null) : (false, profiles.FirstOrDefault(p => p.Number == number)));

    /// <summary>
    /// Picks the next or previous of the profiles for SimHub's game.
    /// </summary>
    /// <param name="step">1 for the next, -1 for the previous.</param>
    public void PickNext(int step) => Pick(profiles => (false, ProfileChooser.Step(profiles, _game, Choose(), step)));

    /// <summary>
    /// Asks a profile's conditions from now on, in use or not, for the page that shows it.
    /// </summary>
    /// <param name="profile">A copy of the profile; <see langword="null"/> ends it.</param>
    public void Show(RecordingProfile? profile)
    {
        _shown = profile;
        _readout = null;
    }

    /// <summary>Stops looking and ends the link; a recording goes on in OBS.</summary>
    public void Dispose()
    {
        _timer.Dispose();
        Worker.Dispose();
    }

    /// <summary>Asks the conditions of the profile that the page shows. A change on the page keeps how the others stand.</summary>
    /// <param name="formulas">SimHub's formula engine.</param>
    /// <param name="now">The current time.</param>
    private void ReadShown(IFormulas formulas, DateTime now)
    {
        if (_shown is not { } shown)
        {
            _readShown = null;
            _readout = null;
            return;
        }

        if (!ReferenceEquals(shown, _readShown))
        {
            _shownConditions.Use(
                shown.Conditions,
                takesOver: false,
                records: false,
                now);
            _readShown = shown;
        }

        _shownConditions.Look(formulas, now);
        _readout = _shownConditions.Read(formulas);
    }

    /// <summary>A scene as entered; <see langword="null"/> when none was, which leaves OBS's as it is.</summary>
    /// <param name="scene">The scene.</param>
    /// <returns>Its name, or <see langword="null"/>.</returns>
    private static string? Named(string? scene) => scene?.Trim() is { Length: > 0 } name ? name : null;

    /// <summary>Chooses the profile for SimHub's game; the caller holds the gate.</summary>
    /// <returns>The profile, or <see langword="null"/>.</returns>
    private RecordingProfile? Choose()
    {
        var picked = _picks.For(_game);
        var profile = ProfileChooser.Choose(_settings.Profiles, _game, picked);
        IsPicked = profile is not null && profile.Id == picked;
        if (profile?.Id != Profile?.Id)
        {
            _log.Info($"{(_game is null or "" ? "No game" : _game == NoGame.Code ? "No game running" : _game)}: "
                + (profile is null ? "no profile, nothing is recorded." : $"profile {profile.Name}{(IsPicked ? ", picked" : "")}."));
        }

        Profile = profile;
        return profile;
    }

    /// <summary>
    /// Picks what a choice gives, for SimHub's game. While none runs, a profile that is not for that time is picked for the game
    /// SimHub has selected, and counts once it runs.
    /// </summary>
    /// <param name="choice">Gives whether to go back to the automatic choice, or the profile.</param>
    private void Pick(Func<IReadOnlyList<RecordingProfile>, (bool Automatic, RecordingProfile? Profile)> choice)
    {
        lock (_gate)
        {
            if (_game is not { Length: > 0 } game)
            {
                return;
            }

            var (automatic, profile) = choice(_settings.Profiles);
            if (!automatic && profile is null)
            {
                return;
            }

            var forLater = game == NoGame.Code && profile?.IsFor(game) != true;
            if (automatic || !forLater)
            {
                _picks.Pick(game, profile?.Id);
            }

            if (forLater && _selected is { Length: > 0 } selected)
            {
                _picks.Pick(selected, profile?.Id);
            }

            Choose();
        }
    }

    /// <summary>Notes whether the required program is what keeps the game from being recorded, and logs a change; the caller holds the gate.</summary>
    private void NoteMissingProgram()
    {
        var missing = Drive.GameOn && _processMissing && _settings.Options.Enabled ? _process : null;
        if (missing == MissingProgram)
        {
            return;
        }

        if (missing is not null)
        {
            _log.Warn($"{missing} does not run on this PC: nothing is recorded until it does.");
        }
        else if (Drive.GameOn && _processRuns)
        {
            _log.Info($"{MissingProgram} runs.");
        }

        MissingProgram = missing;
    }

    /// <summary>Forgets picks that end with their game; the caller holds the gate.</summary>
    /// <param name="look">What SimHub says about the game.</param>
    /// <param name="chosen">The profile for it.</param>
    private void ForgetPicks(GameLook look, RecordingProfile? chosen)
    {
        var running = !Drive.GameOn ? null : look.ProcessRuns && chosen is not null ? look.Game : _gameThatRuns;
        if (!_started && (Drive.GameOn || _tracker.HadTimeToFindGame))
        {
            _started = true;
            _picks.Started(running, _settings.Profiles);
        }

        if (_gameThatRuns is { } before && before != running)
        {
            _picks.Closed(before, _settings.Profiles);
        }

        _gameThatRuns = running;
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
                _processMissing = !runs;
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
