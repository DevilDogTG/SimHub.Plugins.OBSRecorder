using System;
using System.Collections.Generic;
using DevDogs.ObsRecorder.Core.Hosting;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Tests.Profiles;

namespace DevDogs.ObsRecorder.Core.Tests.Release100;

/// <summary>
/// Lets the tests of 1.0.0, which knew the truck games only, run as they were: with the trucks profile and the same three scenes.
/// </summary>
public static class TruckGame
{
    /// <summary>Gets the three scenes.</summary>
    public static SceneNames Scenes { get; } = new("Drive", "Pause", "Stop");

    /// <summary>The trucks profile with these scenes.</summary>
    public static RecordingProfile Profile()
    {
        var profile = ProfileTemplates.Trucks();
        profile.Id = "trucks";
        profile.Number = 1;
        profile.Scene = "Drive";
        profile.PausedScene = "Pause";
        return profile;
    }

    public static RecorderOptions Options(ObsEndpoint endpoint, bool watchOnly = false) =>
        new(endpoint, new SceneSet(["Drive", "Pause", "Stop"]), watchOnly);

    public static HostSettings Settings(ObsEndpoint endpoint, string? process = null) =>
        new(Options(endpoint), process, [Profile()], "Stop");

    public static ProfilePicks NoPicks() => new([], _ => { });

    /// <summary>What SimHub's properties say, by the names the trucks profile reads.</summary>
    public static Dictionary<string, object?> Values(bool paused, object? job, object? clock) => new()
    {
        ["DataCorePlugin.GamePaused"] = paused ? 1 : 0, // a number in SimHub
        ["DDTruckPlugin.Job.InProgress"] = job,
        ["DataCorePlugin.GameRawData.Timestamp"] = clock,
        ["DDTruckPlugin.SteeringLock.VehicleClass"] = "",
    };

    /// <summary>One look, as 1.0.0 took it.</summary>
    public static void Observe(
        this RecorderHost host,
        string? game,
        bool process,
        bool paused,
        object? job,
        object? clock,
        DateTime now)
    {
        var formulas = new FakeFormulas();
        foreach (var value in Values(paused, job, clock))
        {
            formulas.Values[value.Key] = value.Value;
        }

        host.Observe(new GameLook(game, process), formulas, now);
    }

    /// <summary>A state with the three scenes, as 1.0.0's worker had them in its settings.</summary>
    public static void Observe(this RecorderWorker worker, DriveState drive) => worker.Observe(drive, Scenes);
}
