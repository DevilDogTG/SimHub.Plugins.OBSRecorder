using System.Collections.Generic;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// The profiles the plugin brings as a start. The user gets a copy to change; an update of the plugin never changes that.
/// </summary>
public static class ProfileTemplates
{
    /// <summary>Gets a new copy of each template, in the order the page offers them.</summary>
    public static IReadOnlyList<RecordingProfile> All => [Trucks(), Empty()];

    /// <summary>
    /// Euro Truck Simulator 2 and American Truck Simulator: one recording per job, as DevDogs Truck Simulator reports it. The
    /// game's clock stands still while it is paused, in a menu or loading. The scene row is an example without a scene.
    /// </summary>
    /// <returns>The template.</returns>
    public static RecordingProfile Trucks() => new()
    {
        Name = "Trucks",
        Games = ["ETS2", "ATS"],
        RecordWhen = new Formula("[DDTruckPlugin.Job.InProgress]"),
        PausedWhen = new Formula("[DataCorePlugin.GamePaused]"),
        Clock = "DataCorePlugin.GameRawData.Timestamp",
        SceneRules = [new SceneRule { When = new Formula("[DDTruckPlugin.SteeringLock.VehicleClass] = 'Car'") }],
    };

    /// <summary>
    /// A profile with nothing in it: it records nothing and leaves OBS's scene as it is.
    /// </summary>
    /// <returns>The template.</returns>
    public static RecordingProfile Empty() => new() { Name = "New profile" };
}
