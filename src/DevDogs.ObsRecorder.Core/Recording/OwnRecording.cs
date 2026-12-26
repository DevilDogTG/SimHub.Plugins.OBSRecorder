using System;

namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// The recording the plugin started. It is kept over a SimHub restart, so the plugin can still pause and stop it.
/// </summary>
/// <param name="StartedAtUtc">When the plugin started it.</param>
/// <param name="Seen">The length it had when it was last looked at.</param>
public sealed record OwnRecording(
    DateTime StartedAtUtc,
    TimeSpan Seen)
{
    /// <summary>After this long a kept recording is no longer taken for the plugin's own.</summary>
    private static readonly TimeSpan _longest = TimeSpan.FromHours(12);

    /// <summary>How far OBS's length and this PC's clock may differ.</summary>
    private static readonly TimeSpan _slack = TimeSpan.FromSeconds(5);

    /// <summary>
    /// Whether the recording that is open in OBS can still be this one: not longer than the time since the start, and not
    /// shorter than it already was. OBS does not say which file is open.
    /// </summary>
    /// <param name="length">The open recording's length.</param>
    /// <param name="nowUtc">The current time.</param>
    /// <returns><see langword="true"/> when it can.</returns>
    public bool CanBe(TimeSpan length, DateTime nowUtc)
    {
        var age = nowUtc - StartedAtUtc;
        return age <= _longest && length <= age + _slack && length >= Seen - _slack;
    }
}
