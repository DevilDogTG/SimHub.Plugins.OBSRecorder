using System;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// A formula that is asked again and again and keeps its last answer for a while when it cannot be answered: SimHub reloads
/// its plugins on every game switch, and their properties are gone for some seconds.
/// </summary>
public sealed class Condition
{
    /// <summary>An answer that is missing keeps its last value this long.</summary>
    public static readonly TimeSpan Hold = TimeSpan.FromSeconds(10);

    private bool _last;
    private DateTime? _knownAt;

    /// <summary>
    /// Initializes a new instance of the <see cref="Condition"/> class.
    /// </summary>
    /// <param name="formula">The formula.</param>
    public Condition(Formula formula) => Formula = formula;

    /// <summary>Gets the formula.</summary>
    public Formula Formula { get; }

    /// <summary>Gets a value indicating whether the answer is known: now, or a moment ago.</summary>
    public bool Known { get; private set; }

    /// <summary>Gets why there is no answer, while it is not known.</summary>
    public string? Problem { get; private set; }

    /// <summary>
    /// Gives it an answer to start from, for a profile that takes over from another one.
    /// </summary>
    /// <param name="yes">The answer.</param>
    /// <param name="now">The current time.</param>
    public void StartFrom(bool yes, DateTime now)
    {
        _last = yes;
        _knownAt = now;
    }

    /// <summary>
    /// Asks the formula.
    /// </summary>
    /// <param name="formulas">SimHub's engine.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> for yes; an answer that is not known counts as no.</returns>
    public bool Ask(IFormulas formulas, DateTime now)
    {
        var answer = FormulaAnswer.Ask(Formula, formulas);
        if (answer.Yes is { } yes)
        {
            StartFrom(yes, now);
        }

        Known = _knownAt is { } at && now - at <= Hold;
        Problem = Known ? null : answer.Problem;
        return Known && _last;
    }
}
