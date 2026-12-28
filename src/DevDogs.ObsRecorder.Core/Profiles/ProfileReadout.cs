using System.Collections.Generic;
using System.Linq;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// What each formula of a profile says right now, for the page; the profile need not be in use.
/// </summary>
/// <param name="Record">The answer of <see cref="RecordingProfile.RecordWhen"/>.</param>
/// <param name="Paused">The answer of <see cref="RecordingProfile.PausedWhen"/>.</param>
/// <param name="Clock">The value of <see cref="RecordingProfile.Clock"/>.</param>
/// <param name="Rules">The answers of <see cref="RecordingProfile.SceneRules"/>, in their order.</param>
public sealed record ProfileReadout(
    FormulaAnswer Record,
    FormulaAnswer Paused,
    object? Clock,
    IReadOnlyList<FormulaAnswer> Rules)
{
    /// <summary>
    /// Asks a profile's formulas.
    /// </summary>
    /// <param name="profile">The profile.</param>
    /// <param name="formulas">SimHub's formula engine.</param>
    /// <returns>The answers.</returns>
    public static ProfileReadout Of(RecordingProfile profile, IFormulas formulas) => new(
        FormulaAnswer.Ask(profile.RecordWhen, formulas),
        FormulaAnswer.Ask(profile.PausedWhen, formulas),
        profile.Clock.Trim().Length == 0 ? null : formulas.Read(profile.Clock.Trim()),
        profile.SceneRules.Select(r => FormulaAnswer.Ask(r.When, formulas)).ToList());
}
