namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// The names of the three OBS scenes to show right now; <see langword="null"/> leaves OBS's scene as it is.
/// </summary>
/// <param name="Driving">Shown while the game goes on.</param>
/// <param name="Paused">Shown while the game is paused, or in its menu.</param>
/// <param name="Stopped">Shown when there is nothing to record.</param>
public sealed record SceneNames(
    string? Driving,
    string? Paused,
    string? Stopped)
{
    /// <summary>Gets the names while nothing is known yet.</summary>
    public static SceneNames None { get; } = new(null, null, null);
}

/// <summary>
/// What the player is doing, as far as recording cares.
/// </summary>
/// <param name="GameOn">Whether a game with a profile runs, or none does and a profile is for that.</param>
/// <param name="OnJob">Whether to record: a job, a race or whatever the profile's formula says.</param>
/// <param name="Paused">Whether the game stands still: paused, in a menu or loading.</param>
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

        return state.Paused
            ? new WantedState(true, scenes.Paused, state.OnJob ? RecordingMode.Paused : RecordingMode.Off, state.Known)
            : new WantedState(true, scenes.Driving, state.OnJob ? RecordingMode.Recording : RecordingMode.Off, state.Known);
    }

    /// <summary>
    /// The state in words, for the page, the log and the <c>Wanted</c> property.
    /// </summary>
    /// <returns>For example <c>Recording on TS-GamePlay</c>.</returns>
    public override string ToString() => Scene is null ? Recording.ToString() : $"{Recording} on {Scene}";
}
