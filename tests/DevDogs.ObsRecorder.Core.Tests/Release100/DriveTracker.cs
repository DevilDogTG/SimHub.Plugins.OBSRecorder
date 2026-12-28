using System;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Tests.Release100;

/// <summary>
/// One look at SimHub's data.
/// </summary>
/// <param name="GameName">SimHub's code of the selected game, for example <c>ETS2</c>.</param>
/// <param name="GameProcessRunning">Whether the game's process runs.</param>
/// <param name="GamePaused">Whether SimHub calls the game paused; it says no while the game is loading or not connected.</param>
/// <param name="JobInProgress">Whether a job is under way; <see langword="null"/> when DevDogs Truck Simulator does not say.</param>
/// <param name="GameClock">The game's telemetry clock; <see langword="null"/> when there is none.</param>
/// <param name="SenderRunning">Whether the sending program runs; <see langword="null"/> when none is needed.</param>
public sealed record DriveReading(
    string? GameName,
    bool GameProcessRunning,
    bool GamePaused,
    bool? JobInProgress,
    double? GameClock,
    bool? SenderRunning);

/// <summary>
/// 1.0.0's own, unchanged, to compare the trucks profile with. It turned SimHub's readings into a steady <see cref="DriveState"/>: short gaps while SimHub reloads its plugins do not end
/// a recording. Not thread-safe; one caller updates it.
/// </summary>
public sealed class DriveTracker
{
    /// <summary>A clock that stands still this long means that the game is paused.</summary>
    public static readonly TimeSpan PauseAfter = TimeSpan.FromMilliseconds(500);

    /// <summary>The game counts as going on once it did so for this long: menus and loading let it run for an instant.</summary>
    public static readonly TimeSpan ResumeAfter = TimeSpan.FromMilliseconds(300);

    /// <summary>The game counts as closed once its process was gone this long.</summary>
    public static readonly TimeSpan GameGoneAfter = TimeSpan.FromSeconds(3);

    /// <summary>A job value that is missing keeps its last value this long.</summary>
    public static readonly TimeSpan JobHold = TimeSpan.FromSeconds(10);

    /// <summary>After SimHub's start a game that it has not found by now does not run; it takes about five seconds to find one.</summary>
    public static readonly TimeSpan GameFoundBy = TimeSpan.FromSeconds(30);

    /// <summary>The game says that no job is on once its clock went on this long ago: the first readings may lack the job.</summary>
    public static readonly TimeSpan JobSettles = TimeSpan.FromSeconds(2);

    private DateTime? _gameSeenAt;
    private DateTime? _jobKnownAt;
    private DateTime? _clockMovedAt;
    private DateTime? _runsSince;
    private DateTime? _firstAt;
    private DateTime? _firstMovedAt;
    private double? _clock;
    private bool _onJob;
    private bool _known;

    /// <summary>
    /// Initializes a new instance of the <see cref="DriveTracker"/> class.
    /// </summary>
    /// <param name="midJob">
    /// Whether SimHub was closed during a job that is being recorded. The job then counts as on until the game says
    /// otherwise: SimHub takes some seconds to find a game, and hears nothing from one that is paused.
    /// </param>
    public DriveTracker(bool midJob = false) => _known = !midJob;

    /// <summary>
    /// Gets a value indicating whether the job state is known (now, or a moment ago). When it is not, nothing is recorded.
    /// </summary>
    public bool JobKnown { get; private set; }

    /// <summary>
    /// Takes one reading.
    /// </summary>
    /// <param name="reading">The reading.</param>
    /// <param name="now">The time of the reading.</param>
    /// <returns>What the player is doing.</returns>
    public DriveState Update(DriveReading reading, DateTime now)
    {
        if (reading.GameProcessRunning && reading.GameName is "ETS2" or "ATS")
        {
            _gameSeenAt = now;
        }

        if (reading.JobInProgress is { } onJob)
        {
            _onJob = onJob;
            _jobKnownAt = now;
        }

        JobKnown = Within(_jobKnownAt, JobHold, now);
        _firstAt ??= now;
        var gameOn = Within(_gameSeenAt, GameGoneAfter, now);
        var paused = IsPaused(reading, now);
        _known = _known || (gameOn ? JobIsSaid(now) : _gameSeenAt is not null || !Within(_firstAt, GameFoundBy, now));
        return new DriveState(gameOn, _known ? JobKnown && _onJob : gameOn, paused, reading.SenderRunning ?? true, _known);
    }

    /// <summary>
    /// Whether the running game says by now if a job is on: a job is believed at once, no job only when the game's clock went
    /// on some moments ago.
    /// </summary>
    /// <param name="now">The time of the reading.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    private bool JobIsSaid(DateTime now) =>
        (JobKnown && _onJob) || (_firstMovedAt is { } moved && now - moved >= JobSettles);

    /// <summary>Whether something happened no longer ago than a span.</summary>
    /// <param name="at">When it happened, or <see langword="null"/> for never.</param>
    /// <param name="span">The span.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when it did.</returns>
    private static bool Within(DateTime? at, TimeSpan span, DateTime now) => at is { } time && now - time <= span;

    /// <summary>
    /// Whether the game is paused: SimHub says so, about half a second before the clock shows it, or the clock stands still,
    /// which also covers a game that is loading or not connected.
    /// </summary>
    /// <param name="reading">The reading.</param>
    /// <param name="now">The time of the reading.</param>
    /// <returns><see langword="true"/> when it is, or went on only just now.</returns>
    private bool IsPaused(DriveReading reading, DateTime now)
    {
        if (StandsStill(reading.GameClock, now) || reading.GamePaused)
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
