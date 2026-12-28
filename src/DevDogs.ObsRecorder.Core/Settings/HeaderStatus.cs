using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Settings;

/// <summary>
/// The few words on top of the page that say how the plugin stands; the STATUS section has the rest.
/// </summary>
public static class HeaderStatus
{
    /// <summary>
    /// Sums up how things stand.
    /// </summary>
    /// <param name="status">The recorder.</param>
    /// <param name="enabled">Whether the user has the plugin on.</param>
    /// <returns>The words, and the tone for the dot beside them.</returns>
    public static FormNote Of(RecorderStatus status, bool enabled) => (enabled, status.Link) switch
    {
        (false, LinkState.Off) => new FormNote("Off", status.Problem is null ? NoteTone.Plain : NoteTone.Warning),
        (false, _) => new FormNote("Turning off", NoteTone.Warning),
        (_, LinkState.Off) => new FormNote("Turning on", NoteTone.Warning),
        (_, LinkState.NotSetUp) => new FormNote("Not set up", NoteTone.Warning),
        (_, LinkState.Away) => new FormNote("Not connected", NoteTone.Bad),
        _ => new FormNote(Connected(status), status.Trouble is null ? NoteTone.Good : NoteTone.Warning),
    };

    /// <summary>What is going on while there is a link.</summary>
    /// <param name="status">The recorder.</param>
    /// <returns>The words.</returns>
    private static string Connected(RecorderStatus status) => status switch
    {
        { WatchOnly: true } => "Connected, watch only",
        { Recording: RecordingMode.Recording } => "Connected, recording",
        { Recording: RecordingMode.Paused } => "Connected, recording paused",
        _ => "Connected",
    };
}
