using DevDogs.ObsRecorder.Core.Profiles;

namespace DevDogs.ObsRecorder.Core.Tests.Profiles;

/// <summary>Short ways to write a condition.</summary>
public static class Conditions
{
    public static ProfileCondition When(string formula, string? recording = null, string? scene = null, double seconds = 0, string clock = "")
    {
        var condition = new ProfileCondition { Name = formula, When = new Formula(formula), Seconds = seconds, StandsStill = clock };
        return condition.Doing(recording, scene);
    }

    public static ProfileCondition Otherwise(string? scene, string? recording = null) =>
        new ProfileCondition { Name = "Otherwise", Always = true }.Doing(recording, scene);

    private static ProfileCondition Doing(this ProfileCondition condition, string? recording, string? scene)
    {
        if (recording is not null)
        {
            condition.With(ActionTypes.Recording, recording);
        }

        return scene is null ? condition : condition.With(ActionTypes.Scene, scene);
    }
}
