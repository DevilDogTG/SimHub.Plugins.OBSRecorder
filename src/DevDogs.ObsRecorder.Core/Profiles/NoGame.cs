using System;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// Tells when no game runs, for a profile that is for just that time. Not thread-safe; one caller asks it.
/// </summary>
public sealed class NoGame
{
    /// <summary>What a profile has in its games for it, beside SimHub's codes. It is saved, so it never changes.</summary>
    public const string Code = "(no game)";

    /// <summary>
    /// No game runs once SimHub saw none for this long: less than <see cref="ProfileTracker.GameGoneAfter"/>, so that OBS is not
    /// sent to another scene in between.
    /// </summary>
    public static readonly TimeSpan After = TimeSpan.FromSeconds(2.5);

    private DateTime? _since;
    private bool _gameSeen;

    /// <summary>
    /// Whether no game runs. After SimHub's start that takes longer to say: a game that runs may not have been found yet.
    /// </summary>
    /// <param name="processRuns">Whether SimHub sees a game's process.</param>
    /// <param name="now">The time of the look.</param>
    /// <returns><see langword="true"/> when none does.</returns>
    public bool IsNow(bool processRuns, DateTime now)
    {
        if (processRuns)
        {
            _gameSeen = true;
            _since = null;
            return false;
        }

        _since ??= now;
        return now - _since >= (_gameSeen ? After : ProfileTracker.GameFoundBy);
    }
}
