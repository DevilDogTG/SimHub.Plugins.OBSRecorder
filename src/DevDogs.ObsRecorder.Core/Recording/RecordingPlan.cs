namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// One command to OBS's recording.
/// </summary>
public enum RecordingStep
{
    /// <summary>Nothing to do.</summary>
    None,

    /// <summary>Start a recording.</summary>
    Start,

    /// <summary>Stop the recording.</summary>
    Stop,

    /// <summary>Pause the recording.</summary>
    Pause,

    /// <summary>Resume the recording.</summary>
    Resume,
}

/// <summary>
/// The next step from what OBS does to what it should do (docs/adr/ADR-0003).
/// </summary>
public static class RecordingPlan
{
    /// <summary>
    /// The next step. A recording the plugin did not start is never touched, and one that was stopped in OBS during a job
    /// is not started again. One that should be paused is not started either: it would begin with nothing in it, and stay a file without a
    /// picture when the game never goes on. An OBS whose pause is stuck says paused whatever it does, and refuses to resume. Nothing is
    /// started or stopped while it is not known whether a job is on.
    /// </summary>
    /// <param name="wanted">What the recording should do.</param>
    /// <param name="now">What it does.</param>
    /// <param name="own">Whether the plugin started the recording that is open.</param>
    /// <param name="heldOff">Whether the recording of this job was stopped in OBS.</param>
    /// <param name="pauseStuck">Whether OBS's pause is stuck.</param>
    /// <param name="known">Whether <paramref name="wanted"/> is certain.</param>
    /// <returns>The step.</returns>
    public static RecordingStep Next(
        RecordingMode wanted,
        RecordingMode now,
        bool own,
        bool heldOff,
        bool pauseStuck,
        bool known)
    {
        if (now == RecordingMode.Off)
        {
            return wanted == RecordingMode.Recording && !heldOff && known ? RecordingStep.Start : RecordingStep.None;
        }

        if (!own)
        {
            return RecordingStep.None;
        }

        return (wanted, now) switch
        {
            (RecordingMode.Off, _) => known ? RecordingStep.Stop : RecordingStep.None,
            (RecordingMode.Paused, RecordingMode.Recording) => RecordingStep.Pause,
            (RecordingMode.Recording, RecordingMode.Paused) when !pauseStuck => RecordingStep.Resume,
            _ => RecordingStep.None,
        };
    }
}
