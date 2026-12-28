using System.Collections.Generic;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// The profiles the plugin brings as a start. The user gets a copy to change; an update of the plugin never changes that.
/// </summary>
public static class ProfileTemplates
{
    /// <summary>Gets a new copy of each template, in the order the page offers them.</summary>
    public static IReadOnlyList<RecordingProfile> All => [Trucks(), AssettoCorsa(), WithoutGame(), Empty()];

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
    /// Assetto Corsa: records while the player is on the track, one recording for each time. SimHub says <c>GameRunning</c> there
    /// only, and in a replay or a menu it keeps the last <c>GamePaused</c>, so that alone would not do. The scene row is an
    /// example for right-hand-drive cars, without a scene; SimHub has no car id while the player is not on the track.
    /// </summary>
    /// <returns>The template.</returns>
    public static RecordingProfile AssettoCorsa() => new()
    {
        Name = "Assetto Corsa",
        Games = ["AssettoCorsa"],
        RecordWhen = new Formula("[DataCorePlugin.GameRunning]"),
        PausedWhen = new Formula("[DataCorePlugin.GameRunning] = 0 || [DataCorePlugin.GamePaused]"),
        SceneRules =
        [
            new SceneRule { When = new Formula("in(isnull([DataCorePlugin.GameData.CarId], ''), 'ks_toyota_ae86', 'ks_toyota_supra_mkiv')") },
        ],
    };

    /// <summary>
    /// While no game runs: records a program that is no game. DevDogs System Info says whether one runs, for each name that the
    /// user has it watch; <c>myprogram</c> stands for that name, so the template records nothing as it is.
    /// </summary>
    /// <returns>The template.</returns>
    public static RecordingProfile WithoutGame() => new()
    {
        Name = "No game running",
        Games = [NoGame.Code],
        RecordWhen = new Formula("isnull([DDSystemInfoPlugin.Process.myprogram.Running], false)"),
        SceneRules = [new SceneRule { When = new Formula("isnull([DDSystemInfoPlugin.Process.myprogram.Running], false)") }],
    };

    /// <summary>
    /// A profile with nothing in it: it records nothing and leaves OBS's scene as it is.
    /// </summary>
    /// <returns>The template.</returns>
    public static RecordingProfile Empty() => new() { Name = "New profile" };
}
