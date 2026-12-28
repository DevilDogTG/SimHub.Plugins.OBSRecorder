using System.Linq;

namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// The names of the OBS scenes to show right now, and how the sound should be; <see langword="null"/> leaves OBS's scene as it is.
/// </summary>
/// <param name="Playing">Shown while a game with a profile runs, as its conditions say.</param>
/// <param name="Stopped">Shown when there is nothing to record.</param>
public sealed record SceneNames(string? Playing, string? Stopped)
{
    /// <summary>Gets the names while nothing is known yet.</summary>
    public static SceneNames None { get; } = new(null, null);

    /// <summary>Gets how the sound should be while a game with a profile runs.</summary>
    public SoundSet Sounds { get; init; } = SoundSet.None;
}

/// <summary>
/// What the player is doing, as far as recording cares.
/// </summary>
/// <param name="GameOn">Whether a game with a profile runs, or none does and a profile is for that.</param>
/// <param name="OnJob">Whether to record: a job, a race or whatever the profile's conditions say.</param>
/// <param name="Paused">Whether a recording should be paused: the game is, or it is in a menu or loading.</param>
/// <param name="SenderOn">Whether the program that sends the picture runs; <see langword="true"/> when none is needed.</param>
/// <param name="Known">
/// Whether SimHub has had time to see the game and its data; until then a missing game may only not have been found yet, and
/// a recording is assumed to be wanted.
/// </param>
public sealed record DriveState(
    bool GameOn,
    bool OnJob,
    bool Paused,
    bool SenderOn,
    bool Known = true)
{
    /// <summary>Gets the state without a game.</summary>
    public static DriveState Nothing { get; } = new(false, false, true, true);
}

/// <summary>
/// What OBS should be doing (docs/adr/ADR-0003).
/// </summary>
/// <param name="Active">Whether there is something to show; when not, OBS is left alone once it is on the stopped scene.</param>
/// <param name="Scene">The scene; <see langword="null"/> leaves OBS's as it is.</param>
/// <param name="Recording">The recording.</param>
/// <param name="Known">Whether this is certain; when not, no recording is started or stopped for it.</param>
public sealed record WantedState(
    bool Active,
    string? Scene,
    RecordingMode Recording,
    bool Known = true)
{
    /// <summary>Gets how the sound should be. What is not in it is as it was before the plugin changed it.</summary>
    public SoundSet Sounds { get; init; } = SoundSet.None;

    /// <summary>
    /// Works out what OBS should do.
    /// </summary>
    /// <param name="state">What the player is doing.</param>
    /// <param name="scenes">The scene names.</param>
    /// <returns>The wanted state.</returns>
    public static WantedState From(DriveState state, SceneNames scenes)
    {
        if (!state.GameOn || !state.SenderOn)
        {
            return new WantedState(false, scenes.Stopped, RecordingMode.Off, state.Known);
        }

        var recording = !state.OnJob ? RecordingMode.Off : state.Paused ? RecordingMode.Paused : RecordingMode.Recording;
        return new WantedState(true, scenes.Playing, recording, state.Known) { Sounds = scenes.Sounds };
    }

    /// <summary>
    /// The state in words, for the page, the log and the <c>Wanted</c> property.
    /// </summary>
    /// <returns>For example <c>Recording on TS-GamePlay</c>.</returns>
    public override string ToString() =>
        string.Join(", ", Sounds.Select(s => s.ToString()).Prepend(Scene is null ? Recording.ToString() : $"{Recording} on {Scene}"));
}
