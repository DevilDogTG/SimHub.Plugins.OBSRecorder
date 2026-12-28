using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.CompilerServices;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// A game as SimHub lists it.
/// </summary>
/// <param name="Code">SimHub's code, for example <c>ETS2</c>.</param>
/// <param name="Name">The name to show.</param>
internal sealed record GameOption(
    string Code,
    string Name);

/// <summary>
/// The games SimHub knows, custom ones included.
/// </summary>
internal static class SimHubGames
{
    /// <summary>
    /// Reads the games SimHub shows in its game list, by name.
    /// </summary>
    /// <returns>The games; none when SimHub's list cannot be read, and the page then still offers the current game.</returns>
    public static IReadOnlyList<GameOption> All()
    {
        try
        {
            return FromSimHub();
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException or InvalidOperationException or NullReferenceException)
        {
            SimHub.Logging.Current.Warn(PluginLog.Prefix + "Could not read SimHub's game list: " + ex.Message);
            return [];
        }
    }

    /// <summary>
    /// Asks SimHub. Its game list is no documented plugin API: in its own method a missing member fails when this is compiled,
    /// which <see cref="All"/> catches.
    /// </summary>
    /// <returns>The games.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static IReadOnlyList<GameOption> FromSimHub() =>
        SimHub.Plugins.Configuration.GetGamesSnapshot()
            .Where(g => g.IsShown && !string.IsNullOrWhiteSpace(g.Code))
            .Select(g => new GameOption(g.Code, string.IsNullOrWhiteSpace(g.Name) ? g.Code : g.Name))
            .OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
}
