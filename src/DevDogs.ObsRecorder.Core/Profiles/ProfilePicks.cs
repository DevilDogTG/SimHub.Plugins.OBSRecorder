using System;
using System.Collections.Generic;
using System.Linq;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// A profile that the user picked for a game, by button or on the page.
/// </summary>
/// <param name="Game">SimHub's code of the game.</param>
/// <param name="Profile">The profile's id.</param>
public sealed record ProfilePick(
    string Game,
    string Profile);

/// <summary>
/// Remembers what the user picked. A profile that does not stay goes when its game closes, also when SimHub was not there to
/// see that. Not thread-safe; its owner guards it.
/// </summary>
public sealed class ProfilePicks
{
    private readonly Dictionary<string, string> _picks = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _fromLastRun;
    private readonly Action<IReadOnlyList<ProfilePick>> _remember;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProfilePicks"/> class.
    /// </summary>
    /// <param name="picks">What was picked when SimHub last ran.</param>
    /// <param name="remember">Keeps the picks for the next run.</param>
    public ProfilePicks(IEnumerable<ProfilePick> picks, Action<IReadOnlyList<ProfilePick>> remember)
    {
        foreach (var pick in picks)
        {
            _picks[pick.Game] = pick.Profile;
        }

        _fromLastRun = new HashSet<string>(_picks.Keys, StringComparer.OrdinalIgnoreCase);
        _remember = remember;
    }

    /// <summary>
    /// What was picked for a game.
    /// </summary>
    /// <param name="game">SimHub's code of the game.</param>
    /// <returns>The profile's id, or <see langword="null"/>.</returns>
    public string? For(string? game) => game is not null && _picks.TryGetValue(game, out var id) ? id : null;

    /// <summary>
    /// Picks a profile for a game.
    /// </summary>
    /// <param name="game">SimHub's code of the game.</param>
    /// <param name="profile">The profile's id; <see langword="null"/> goes back to the automatic choice.</param>
    public void Pick(string game, string? profile)
    {
        _fromLastRun.Remove(game);
        if (For(game) == profile)
        {
            return;
        }

        if (profile is null)
        {
            _picks.Remove(game);
        }
        else
        {
            _picks[game] = profile;
        }

        Remember();
    }

    /// <summary>
    /// A game has closed: a profile that does not stay goes.
    /// </summary>
    /// <param name="game">SimHub's code of the game.</param>
    /// <param name="profiles">The user's profiles.</param>
    public void Closed(string game, IReadOnlyList<RecordingProfile> profiles)
    {
        if (For(game) is { } id && !Stays(id, profiles))
        {
            Pick(game, null);
        }
    }

    /// <summary>
    /// SimHub has had time to find a game: the others from its last run have closed.
    /// </summary>
    /// <param name="running">SimHub's code of the game that runs, or <see langword="null"/>.</param>
    /// <param name="profiles">The user's profiles.</param>
    public void Started(string? running, IReadOnlyList<RecordingProfile> profiles)
    {
        var closed = _fromLastRun.Where(g => !g.Equals(running, StringComparison.OrdinalIgnoreCase)).ToList();
        _fromLastRun.Clear();
        foreach (var game in closed)
        {
            Closed(game, profiles);
        }
    }

    /// <summary>Whether a profile stays in use after its game has closed; one that was deleted does not.</summary>
    /// <param name="id">The profile's id.</param>
    /// <param name="profiles">The user's profiles.</param>
    /// <returns><see langword="true"/> when it does.</returns>
    private static bool Stays(string id, IReadOnlyList<RecordingProfile> profiles) =>
        profiles.FirstOrDefault(p => p.Id == id) is { StaysAfterButton: true };

    /// <summary>Hands the picks over to be kept.</summary>
    private void Remember() => _remember([.. _picks.Select(p => new ProfilePick(p.Key, p.Value))]);
}
