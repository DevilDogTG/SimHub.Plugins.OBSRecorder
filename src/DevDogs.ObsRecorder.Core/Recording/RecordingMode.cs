namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// What OBS's recording does, or should do.
/// </summary>
public enum RecordingMode
{
    /// <summary>Not recording.</summary>
    Off,

    /// <summary>Recording.</summary>
    Recording,

    /// <summary>A recording is open and paused.</summary>
    Paused,
}
