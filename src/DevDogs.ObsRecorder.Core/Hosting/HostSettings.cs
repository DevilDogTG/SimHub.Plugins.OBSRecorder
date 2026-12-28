using System.Collections.Generic;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Hosting;

/// <summary>
/// What the recorder needs from the user's settings: a copy, so the page can go on changing its own.
/// </summary>
/// <param name="Options">The worker's settings.</param>
/// <param name="RequiredProcess">The program that has to run for recording, or <see langword="null"/>.</param>
/// <param name="Profiles">The profiles; of several for one game, the first counts.</param>
/// <param name="StoppedScene">The scene for when there is nothing to record.</param>
public sealed record HostSettings(
    RecorderOptions Options,
    string? RequiredProcess,
    IReadOnlyList<RecordingProfile> Profiles,
    string StoppedScene);
