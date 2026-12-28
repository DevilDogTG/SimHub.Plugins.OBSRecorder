using System;
using System.Collections.Generic;
using System.Linq;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// One look at what SimHub says about the game.
/// </summary>
/// <param name="Game">SimHub's code of the selected game, for example <c>ETS2</c>, or <see cref="NoGame.Code"/>.</param>
/// <param name="ProcessRuns">Whether the game's process runs; also <see langword="true"/> for <see cref="NoGame.Code"/>.</param>
/// <param name="Car">SimHub's id of the car, if it has one.</param>
public sealed record GameLook(
    string? Game,
    bool ProcessRuns,
    string? Car = null);

/// <summary>
/// Turns a profile and SimHub's data into a steady <see cref="DriveState"/>: short gaps while SimHub reloads its plugins do
/// not end a recording, and neither does another profile that wants to record too. Not thread-safe; one caller updates it.
/// </summary>
public sealed class ProfileTracker
{
    /// <summary>A clock that stands still this long means that the game is paused.</summary>
    public static readonly TimeSpan PauseAfter = TimeSpan.FromMilliseconds(500);

    /// <summary>The game counts as going on once it did so for this long: menus and loading let it run for an instant.</summary>
    public static readonly TimeSpan ResumeAfter = TimeSpan.FromMilliseconds(300);

    /// <summary>The game counts as closed once its process was gone this long.</summary>
    public static readonly TimeSpan GameGoneAfter = TimeSpan.FromSeconds(3);

    /// <summary>After SimHub's start a game that it has not found by now does not run; it takes about five seconds to find one.</summary>
    public static readonly TimeSpan GameFoundBy = TimeSpan.FromSeconds(30);

    /// <summary>The game says that nothing is to be recorded once its clock went on this long ago: the first readings may lack it.</summary>
    public static readonly TimeSpan RecordSettles = TimeSpan.FromSeconds(2);

    /// <summary>The same for a profile without a clock, from when the game was found.</summary>
    public static readonly TimeSpan RecordSettlesWithoutClock = TimeSpan.FromSeconds(10);

    /// <summary>What was recorded without a game and what is recorded in one are two files: this long nothing is recorded in between.</summary>
    public static readonly TimeSpan FileGap = TimeSpan.FromSeconds(3);

    private readonly List<(Condition When, string Scene)> _rules = [];
    private Condition _record = new(Formula.None);
    private Condition _paused = new(Formula.None);
    private string _clockName = "";
    private DateTime? _gameSeenAt;
    private DateTime? _gameFoundAt;
    private DateTime? _clockMovedAt;
    private DateTime? _runsSince;
    private DateTime? _firstAt;
    private DateTime? _firstMovedAt;
    private DateTime? _nextFileFrom;
    private double? _clock;
    private bool _noGame;
    private bool _toRecord;
    private bool _isPaused = true;
    private bool _known;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProfileTracker"/> class.
    /// </summary>
    /// <param name="midRecording">
    /// Whether SimHub was closed during a recording of the plugin's. It then counts as wanted until the game says otherwise:
    /// SimHub takes some seconds to find a game, and hears nothing from one that is paused.
    /// </param>
    public ProfileTracker(bool midRecording = false) => _known = !midRecording;

    /// <summary>Gets the profile in use; the last one while no game with a profile runs.</summary>
    public RecordingProfile? Profile { get; private set; }

    /// <summary>Gets the scene while the game goes on; <see langword="null"/> leaves OBS's as it is.</summary>
    public string? Scene { get; private set; }

    /// <summary>Gets a value indicating whether SimHub has had time to find a game that runs.</summary>
    public bool HadTimeToFindGame { get; private set; }

    /// <summary>Gets which of the profile's formulas has no answer, and why; <see langword="null"/> when all have one.</summary>
    public string? Problem { get; private set; }

    /// <summary>
    /// Takes one look.
    /// </summary>
    /// <param name="look">What SimHub says about the game.</param>
    /// <param name="chosen">The profile for this game, if any.</param>
    /// <param name="formulas">SimHub's formula engine.</param>
    /// <param name="senderRuns">Whether the program that sends the picture runs; <see langword="true"/> when none is needed.</param>
    /// <param name="now">The time of the look.</param>
    /// <returns>What the player is doing.</returns>
    public DriveState Update(
        GameLook look,
        RecordingProfile? chosen,
        IFormulas formulas,
        bool senderRuns,
        DateTime now)
    {
        _firstAt ??= now;
        if (chosen is not null && (look.ProcessRuns || !GameIsOn(now)))
        {
            Use(chosen, look.Game == NoGame.Code, now);
            if (look.ProcessRuns)
            {
                _gameSeenAt = now;
                _gameFoundAt ??= now;
            }
        }

        _isPaused = IsPaused(formulas, now);

        // A recording that started just before the game counts as going on would begin with the paused scene. With a clock it
        // does, as in 1.0.0: there a job is often taken in a menu.
        var goesOnSoon = _isPaused && _runsSince is not null && _clockName.Length == 0;
        _toRecord = _record.Ask(formulas, now) && !(now < _nextFileFrom) && (_toRecord || !goesOnSoon);
        var gameOn = GameIsOn(now);
        HadTimeToFindGame = !Within(_firstAt, GameFoundBy, now);
        _known = _known || (gameOn ? RecordIsSaid(now) : _gameSeenAt is not null || HadTimeToFindGame);
        Scene = SceneNow(formulas, now);
        Problem = gameOn ? FindProblem() : null;
        return new DriveState(gameOn, _known ? _toRecord : gameOn, _isPaused, senderRuns, _known);
    }

    /// <summary>Whether something happened no longer ago than a span.</summary>
    /// <param name="at">When it happened, or <see langword="null"/> for never.</param>
    /// <param name="span">The span.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when it did.</returns>
    private static bool Within(DateTime? at, TimeSpan span, DateTime now) => at is { } time && now - time <= span;

    /// <summary>Whether a game with a profile runs, or did a moment ago.</summary>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    private bool GameIsOn(DateTime now) => Within(_gameSeenAt, GameGoneAfter, now);

    /// <summary>
    /// Puts a profile into use. In a game it takes over from the one before: what was recorded goes on until its own formula
    /// says no, a game that goes on is not taken for a paused one, and a formula both have keeps its answer. Between a game and
    /// no game it does not: what was recorded ends, unless one profile is for both.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="noGame">Whether it is in use because no game runs.</param>
    /// <param name="now">The current time.</param>
    private void Use(
        RecordingProfile profile,
        bool noGame,
        DateTime now)
    {
        var startsAnew = noGame != _noGame && profile.Id != Profile?.Id;
        _noGame = noGame;
        if (ReferenceEquals(profile, Profile))
        {
            return;
        }

        var goesOn = GameIsOn(now);
        if (startsAnew && goesOn && _toRecord)
        {
            _nextFileFrom = now + FileGap;
        }

        var takesOver = goesOn && !startsAnew;
        if (profile.RecordWhen != _record.Formula)
        {
            _record = new Condition(profile.RecordWhen);
            if (takesOver)
            {
                _record.StartFrom(_toRecord, now);
            }
        }

        if (profile.PausedWhen != _paused.Formula)
        {
            _paused = new Condition(profile.PausedWhen);
        }

        if (profile.Clock.Trim() != _clockName)
        {
            _clockName = profile.Clock.Trim();
            _clock = null;
            _clockMovedAt = takesOver && !_isPaused ? now : null;
        }

        var before = _rules.ToList();
        _rules.Clear();
        _rules.AddRange(profile.SceneRules.Where(r => r.IsUsed()).Select(r => (
            before.Select(b => b.When).FirstOrDefault(c => c.Formula == r.When) ?? new Condition(r.When),
            r.Scene.Trim())));
        Profile = profile;
    }

    /// <summary>
    /// Whether the running game says by now if anything is to be recorded: a yes is believed at once, a no only when the game
    /// has had time to report.
    /// </summary>
    /// <param name="now">The time of the look.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    private bool RecordIsSaid(DateTime now) => _toRecord || (_clockName.Length > 0
        ? _firstMovedAt is { } moved && now - moved >= RecordSettles
        : _gameFoundAt is { } found && now - found >= RecordSettlesWithoutClock);

    /// <summary>
    /// The scene while the game goes on. After a SimHub start in a recording, the formulas for other scenes may not know yet:
    /// OBS then keeps the scene it has.
    /// </summary>
    /// <param name="formulas">SimHub's formula engine.</param>
    /// <param name="now">The time of the look.</param>
    /// <returns>The scene, or <see langword="null"/> to leave it.</returns>
    private string? SceneNow(IFormulas formulas, DateTime now)
    {
        string? other = null;
        foreach (var (when, scene) in _rules)
        {
            if (when.Ask(formulas, now))
            {
                other ??= scene;
            }
        }

        return !_known && _rules.Count > 0 ? null : other ?? Profile?.Scene;
    }

    /// <summary>Finds the first formula without an answer.</summary>
    /// <returns>Its name on the page and why, or <see langword="null"/>.</returns>
    private string? FindProblem()
    {
        var all = new[] { ("Record when", _record), ("Paused when", _paused) }.Concat(_rules.Select(r => ("Scene " + r.Scene, r.When)));
        return all.Where(c => c.Item2.Problem is not null).Select(c => $"Profile {Profile?.Name}, {c.Item1}: {c.Item2.Problem}").FirstOrDefault();
    }

    /// <summary>
    /// Whether the game is paused: the profile's formula says so, or its clock stands still, which also covers a game that is
    /// loading or not connected.
    /// </summary>
    /// <param name="formulas">SimHub's formula engine.</param>
    /// <param name="now">The time of the look.</param>
    /// <returns><see langword="true"/> when it is, or went on only just now.</returns>
    private bool IsPaused(IFormulas formulas, DateTime now)
    {
        var standsStill = _clockName.Length > 0 && StandsStill(SimHubValue.Number(formulas.Read(_clockName)), now);
        if (_paused.Ask(formulas, now) || standsStill)
        {
            _runsSince = null;
            return true;
        }

        _runsSince ??= now;
        return now - _runsSince < ResumeAfter;
    }

    /// <summary>
    /// Whether the game's clock stands still. Until it was seen to move the game counts as paused; any change counts as a
    /// move, a lower value after a game switch too.
    /// </summary>
    /// <param name="clock">The clock.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when it stands still.</returns>
    private bool StandsStill(double? clock, DateTime now)
    {
        if (clock is > 0 && _clock is null)
        {
            _clock = clock;
        }
        else if (clock is > 0 && clock != _clock)
        {
            _clock = clock;
            _clockMovedAt = now;
            _firstMovedAt ??= now;
        }

        return !Within(_clockMovedAt, PauseAfter, now);
    }
}
