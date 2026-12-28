using System.Collections.Generic;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// The profiles the plugin brings as a start. The user gets a copy to change; an update of the plugin never changes that.
/// </summary>
public static class ProfileTemplates
{
    private const string FineAmount = "[DataCorePlugin.GameRawData.GamePlay.FinedEvent.Amount]";

    /// <summary>Gets a new copy of each template, in the order the page offers them.</summary>
    public static IReadOnlyList<RecordingProfile> All => [Trucks(), AssettoCorsa(), WithoutGame(), Empty()];

    /// <summary>
    /// Euro Truck Simulator 2 and American Truck Simulator: one recording per job, as DevDogs Truck Simulator reports it. The
    /// game's clock stands still while it is paused, in a menu or loading. The fine and the car are examples without a scene. <c>changed</c> stands first there: SimHub would
    /// not ask it while the other half says no, and it would then miss the first fine.
    /// </summary>
    /// <returns>The template.</returns>
    public static RecordingProfile Trucks() => new()
    {
        Name = "Trucks",
        Games = ["ETS2", "ATS"],
        Conditions =
        [
            Paused("[DataCorePlugin.GamePaused]", "Paused or loading", "DataCorePlugin.GameRawData.Timestamp"),
            When("Fined", $"changed(1000, isnull({FineAmount}, 0)) && isnull({FineAmount}, 0) > 0", 5).With(ActionTypes.Scene, ""),
            When("Driving a car", "[DDTruckPlugin.SteeringLock.VehicleClass] = 'Car'").With(ActionTypes.Scene, ""),
            When("On a job", "[DDTruckPlugin.Job.InProgress]").With(ActionTypes.Recording, ActionTypes.Record),
            Otherwise().With(ActionTypes.Scene, ""),
        ],
    };

    /// <summary>
    /// Assetto Corsa: records while the player is on the track, one recording for each time. SimHub says <c>GameRunning</c> there
    /// only, and in a replay or a menu it keeps the last <c>GamePaused</c>, so that alone would not do. The right-hand-drive cars
    /// are an example without a scene; SimHub has no car id while the player is not on the track.
    /// </summary>
    /// <returns>The template.</returns>
    public static RecordingProfile AssettoCorsa() => new()
    {
        Name = "Assetto Corsa",
        Games = ["AssettoCorsa"],
        Conditions =
        [
            Paused("[DataCorePlugin.GameRunning] = 0 || [DataCorePlugin.GamePaused]", "Paused or not on the track"),
            When("Right-hand-drive car", "in(isnull([DataCorePlugin.GameData.CarId], ''), 'ks_toyota_ae86', 'ks_toyota_supra_mkiv')")
                .With(ActionTypes.Scene, ""),
            When("On the track", "[DataCorePlugin.GameRunning]").With(ActionTypes.Recording, ActionTypes.Record),
            Otherwise().With(ActionTypes.Scene, ""),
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
        Conditions =
        [
            When("My program runs", "isnull([DDSystemInfoPlugin.Process.myprogram.Running], false)")
                .With(ActionTypes.Recording, ActionTypes.Record)
                .With(ActionTypes.Scene, ""),
            Otherwise().With(ActionTypes.Scene, ""),
        ],
    };

    /// <summary>
    /// A profile with nothing in it: it records nothing and leaves OBS's scene as it is.
    /// </summary>
    /// <returns>The template.</returns>
    public static RecordingProfile Empty() => new() { Name = "New profile", Conditions = [Otherwise().With(ActionTypes.Scene, "")] };

    /// <summary>
    /// The condition that each profile has at its end.
    /// </summary>
    /// <returns>The condition, without an action.</returns>
    internal static ProfileCondition Otherwise() => new() { Name = "Otherwise", Always = true };

    /// <summary>A condition with a formula.</summary>
    /// <param name="name">Its name.</param>
    /// <param name="formula">The formula.</param>
    /// <param name="seconds">For how long it is active each time; 0 for as long as the formula says yes.</param>
    /// <returns>The condition, without an action.</returns>
    private static ProfileCondition When(string name, string formula, double seconds = 0) =>
        new() { Name = name, When = new Formula(formula), Seconds = seconds };

    /// <summary>A condition that pauses the recording, for a scene of its own.</summary>
    /// <param name="formula">The formula.</param>
    /// <param name="name">Its name.</param>
    /// <param name="clock">The property that stands still then too.</param>
    /// <returns>The condition.</returns>
    private static ProfileCondition Paused(string formula, string name, string clock = "")
    {
        var condition = When(name, formula).With(ActionTypes.Recording, ActionTypes.Pause).With(ActionTypes.Scene, "");
        condition.StandsStill = clock;
        return condition;
    }
}
