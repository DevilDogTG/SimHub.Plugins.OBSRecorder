using System.Collections.Generic;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// How a condition stands right now, for the page; its profile need not be in use.
/// </summary>
/// <param name="Answer">What its formula says.</param>
/// <param name="Clock">The value of <see cref="ProfileCondition.StandsStill"/>.</param>
/// <param name="IsActive">Whether it is active.</param>
/// <param name="InEffect">For each of its actions whether that one decides, or would if the profile were in use.</param>
public sealed record ConditionReadout(
    FormulaAnswer Answer,
    object? Clock,
    bool IsActive,
    IReadOnlyList<bool> InEffect);
