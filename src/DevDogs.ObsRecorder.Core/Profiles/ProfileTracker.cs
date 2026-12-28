using System;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// One look at what SimHub says about the game.
/// </summary>
/// <param name="Game">SimHub's code of the selected game, for example <c>ETS2</c>, or <see cref="NoGame.Code"/>.</param>
/// <param name="ProcessRuns">Whether the game's process runs; also <see langword="true"/> for <see cref="NoGame.Code"/>.</param>
public sealed record GameLook(string? Game, bool ProcessRuns);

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

    private readonly ConditionList _conditions = new();
    private DateTime? _gameSeenAt;
    private DateTime? _gameFoundAt;
    private DateTime? _firstAt;
    private DateTime? _firstMovedAt;
    private DateTime? _nextFileFrom;
    private bool _noGame;
    private bool _toRecord;
    private bool _known;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProfileTracker"/> class.
    /// </summary>
    /// <param name="midRecording">
    /// Whether SimHub was closed during a recording of the plugin's, or while sound was changed by it. A recording then counts as wanted until the game says otherwise:
    /// SimHub takes some seconds to find a game, and hears nothing from one that is paused.
    /// </param>
    public ProfileTracker(bool midRecording = false) => _known = !midRecording;

    /// <summary>Gets the profile in use; the last one while no game with a profile runs.</summary>
    public RecordingProfile? Profile { get; private set; }

    /// <summary>Gets the scene while a game with a profile runs; <see langword="null"/> leaves OBS's as it is.</summary>
    public string? Scene { get; private set; }

    /// <summary>Gets how the sound should be while a game with a profile runs.</summary>
    public SoundSet Sounds { get; private set; } = SoundSet.None;

    /// <summary>Gets a value indicating whether SimHub has had time to find a game that runs.</summary>
    public bool HadTimeToFindGame { get; private set; }

    /// <summary>Gets which of the profile's conditions has no answer, and why; <see langword="null"/> when all have one.</summary>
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

        _conditions.Look(formulas, now);
        _firstMovedAt ??= _conditions.ClockMoved ? now : null;

        // A recording that started just before the game counts as going on would begin with the paused scene. With a clock it
        // does, as in 1.0.0: there a job is often taken in a menu.
        var goesOnSoon = _conditions.GoesOnSoon && !_conditions.HasClock;
        _toRecord = _conditions.Records && !(now < _nextFileFrom) && (_toRecord || !goesOnSoon);
        var gameOn = GameIsOn(now);
        HadTimeToFindGame = !Within(_firstAt, GameFoundBy, now);
        _known = _known || (gameOn ? RecordIsSaid(now) : _gameSeenAt is not null || HadTimeToFindGame);
        Scene = _conditions.Scene(_known);
        Sounds = _conditions.Sounds();
        Problem = gameOn && _conditions.FindProblem() is { } problem ? $"Profile {Profile?.Name}, {problem}" : null;
        return new DriveState(gameOn, _known ? _toRecord : gameOn, _conditions.IsPaused, senderRuns, _known);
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
    /// Puts a profile into use. In a game it takes over from the one before: what was recorded goes on until its own conditions
    /// say no, a game that goes on is not taken for a paused one, and a condition both have keeps how it stands. Between a game and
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

        _conditions.Use(profile.Conditions, goesOn && !startsAnew, _toRecord, now);
        Profile = profile;
    }

    /// <summary>
    /// Whether the running game says by now if anything is to be recorded: a yes is believed at once, a no only when the game
    /// has had time to report.
    /// </summary>
    /// <param name="now">The time of the look.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    private bool RecordIsSaid(DateTime now) => _toRecord || (_conditions.HasClock
        ? _firstMovedAt is { } moved && now - moved >= RecordSettles
        : _gameFoundAt is { } found && now - found >= RecordSettlesWithoutClock);
}
