using System;
using System.Collections.Generic;
using System.Linq;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// Which profile is in use. A game that none is for has none: nothing is recorded by surprise.
/// </summary>
public static class ProfileChooser
{
    /// <summary>
    /// Chooses a profile: the one a button picked, else one for the game and the car, else one for the game.
    /// </summary>
    /// <param name="profiles">The user's profiles; of several that fit, the first counts.</param>
    /// <param name="game">SimHub's code of the game.</param>
    /// <param name="car">SimHub's id of the car.</param>
    /// <param name="picked">The id of the profile that was picked for this game, if any.</param>
    /// <returns>The profile, or <see langword="null"/> when none fits.</returns>
    public static RecordingProfile? Choose(
        IReadOnlyList<RecordingProfile> profiles,
        string? game,
        string? car,
        string? picked)
    {
        var fitting = profiles.Where(p => p.IsFor(game)).ToList();
        return profiles.FirstOrDefault(p => p.Id == picked)
            ?? fitting.FirstOrDefault(p => p.Car.Trim() is { Length: > 0 } only && only.Equals(car, StringComparison.OrdinalIgnoreCase))
            ?? fitting.FirstOrDefault(p => p.Car.Trim().Length == 0);
    }

    /// <summary>
    /// The next or previous profile for a game, round and round.
    /// </summary>
    /// <param name="profiles">The user's profiles.</param>
    /// <param name="game">SimHub's code of the game.</param>
    /// <param name="current">The profile in use.</param>
    /// <param name="step">1 for the next, -1 for the previous.</param>
    /// <returns>The profile, or <see langword="null"/> when none is for this game.</returns>
    public static RecordingProfile? Step(
        IReadOnlyList<RecordingProfile> profiles,
        string? game,
        RecordingProfile? current,
        int step)
    {
        var fitting = profiles.Where(p => p.IsFor(game)).ToList();
        if (fitting.Count == 0)
        {
            return null;
        }

        var at = fitting.FindIndex(p => p.Id == current?.Id);
        return at < 0
            ? fitting[step > 0 ? 0 : fitting.Count - 1]
            : fitting[(at + step + fitting.Count) % fitting.Count];
    }
}
