using System;
using System.Collections.Generic;
using System.Linq;
using DevDogs.ObsRecorder.Core.Obs;

namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// How the link to OBS stands.
/// </summary>
public enum LinkState
{
    /// <summary>No address was entered yet.</summary>
    NotSetUp,

    /// <summary>Not connected; the plugin keeps trying.</summary>
    Away,

    /// <summary>Connected.</summary>
    Connected,

    /// <summary>The user turned the plugin off: there is no link, and OBS is left alone.</summary>
    Off,
}

/// <summary>
/// Everything the worker needs to know from the settings.
/// </summary>
/// <param name="Endpoint">Where OBS is.</param>
/// <param name="Scenes">Every scene the settings name, to say which of them OBS lacks.</param>
/// <param name="WatchOnly">Whether to only log what would be done, and send OBS no command.</param>
/// <param name="Enabled">Whether the plugin is on; when not, it ends its own recording and leaves OBS alone.</param>
/// <param name="Sounds">Every sound source the settings name, to say which of them OBS lacks.</param>
public sealed record RecorderOptions(
    ObsEndpoint Endpoint,
    NameSet Scenes,
    bool WatchOnly,
    bool Enabled = true,
    NameSet? Sounds = null);

/// <summary>
/// A snapshot of the recorder, for the page and the SimHub properties.
/// </summary>
/// <param name="Link">The link to OBS.</param>
/// <param name="ObsVersion">OBS's version, once connected.</param>
/// <param name="Scene">The scene OBS showed when last asked.</param>
/// <param name="Recording">What OBS's recording did when last asked.</param>
/// <param name="Wanted">What OBS should be doing.</param>
/// <param name="LinkProblem">Why there is no link.</param>
/// <param name="LinkFailure">The kind of <paramref name="LinkProblem"/>, when it is a known one.</param>
/// <param name="Problem">What OBS did not do, or lacks.</param>
/// <param name="WatchOnly">Whether the plugin only watches.</param>
/// <param name="Matches">Watch only: how often OBS did what the plugin would have done.</param>
/// <param name="Differences">Watch only: how often it did something else.</param>
/// <param name="PauseStuck">Whether OBS's pause is stuck, so that it neither pauses nor resumes until it is restarted.</param>
/// <param name="NotOwn">Whether something should be recorded while OBS has a recording open that the plugin did not start.</param>
/// <param name="Scenes">The scenes OBS has, when last asked; <see langword="null"/> before that.</param>
/// <param name="SoundSources">The sources with sound that OBS has, when last asked; <see langword="null"/> before that.</param>
/// <param name="StopStuck">Whether OBS was told to stop the plugin's recording and does not finish that.</param>
public sealed record RecorderStatus(
    LinkState Link,
    string? ObsVersion,
    string? Scene,
    RecordingMode? Recording,
    WantedState Wanted,
    string? LinkProblem,
    ObsFailure? LinkFailure,
    string? Problem,
    bool WatchOnly,
    int Matches,
    int Differences,
    bool PauseStuck,
    bool NotOwn,
    IReadOnlyList<string>? Scenes = null,
    IReadOnlyList<string>? SoundSources = null,
    bool StopStuck = false)
{
    /// <summary>What to say while <see cref="StopStuck"/>.</summary>
    public const string StopStuckText =
        "OBS does not finish its recording: it was told to stop and has not done it. Nothing new is recorded until it has. "
        + "If this stays, restart the OBS that records, and check its last file.";

    /// <summary>What to say while <see cref="PauseStuck"/>.</summary>
    public const string PauseStuckText =
        "OBS's pause is stuck: it says paused, and neither pauses nor resumes. Recordings should still run, with the pauses in them. "
        + "To fix it, restart the OBS that records while no recording runs.";

    /// <summary>What to say while <see cref="NotOwn"/>.</summary>
    public const string NotOwnText =
        "OBS has a recording open that this plugin did not start, so it neither pauses nor stops it. "
        + "Stop it in OBS if the plugin should record: it starts its own when the game next pauses or goes on.";

    /// <summary>Gets everything that is wrong while OBS is connected, one per line; <see langword="null"/> when nothing is.</summary>
    public string? Trouble
    {
        get
        {
            var all = new[] { StopStuck ? StopStuckText : null, PauseStuck ? PauseStuckText : null, Problem, NotOwn ? NotOwnText : null }.Where(t => t is not null).ToList();
            return all.Count == 0 ? null : string.Join(Environment.NewLine, all);
        }
    }
}

/// <summary>
/// The worker's waiting times. Tests use shorter ones.
/// </summary>
public sealed record RecorderTimings
{
    /// <summary>Gets how long connecting or one request may take.</summary>
    public TimeSpan Request { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets how long OBS may take to start after it accepted the command, and how late it may still pause or resume.</summary>
    public TimeSpan Change { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets how long OBS has to report a pause or resume before it is looked at and asked again.</summary>
    public TimeSpan Confirm { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets how long OBS may take to stop, usually a second, before its recording counts as stuck.</summary>
    public TimeSpan Stop { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets the wait before a refused command is tried again.</summary>
    public TimeSpan RefusedRetry { get; init; } = TimeSpan.FromMilliseconds(500);

    /// <summary>Gets how often OBS is asked how it is while nothing changes; this also notices an OBS that hangs.</summary>
    public TimeSpan Look { get; init; } = TimeSpan.FromSeconds(10);

    /// <summary>Gets the first wait before connecting again; each failure doubles it.</summary>
    public TimeSpan FirstReconnect { get; init; } = TimeSpan.FromSeconds(1);

    /// <summary>Gets the longest wait before connecting again.</summary>
    public TimeSpan LongestReconnect { get; init; } = TimeSpan.FromSeconds(30);

    /// <summary>Gets the longest wait before connecting again while a game with a profile runs.</summary>
    public TimeSpan LongestReconnectInGame { get; init; } = TimeSpan.FromSeconds(5);

    /// <summary>Gets how long Watch only gives the current recording setup before it compares.</summary>
    public TimeSpan WatchSettle { get; init; } = TimeSpan.FromSeconds(3);

    /// <summary>Gets how shortly before a lost link a stop still counts as OBS closing, not as stopped by hand.</summary>
    public TimeSpan ClosingStop { get; init; } = TimeSpan.FromSeconds(10);
}

/// <summary>
/// Where the worker writes what it does.
/// </summary>
public interface IRecorderLog
{
    /// <summary>Writes an information line.</summary>
    /// <param name="message">The line.</param>
    void Info(string message);

    /// <summary>Writes a warning.</summary>
    /// <param name="message">The line.</param>
    void Warn(string message);
}
