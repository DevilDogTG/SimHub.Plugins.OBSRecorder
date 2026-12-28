using System.Linq;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// What a formula says right now. It has three answers: a value that is not there yet is not a no (docs/adr/ADR-0005).
/// </summary>
/// <param name="Yes">Yes or no; <see langword="null"/> when it cannot be said.</param>
/// <param name="Value">The formula's value.</param>
/// <param name="Problem">Why it cannot be said, for the page; <see langword="null"/> when it can.</param>
public sealed record FormulaAnswer(
    bool? Yes,
    object? Value,
    string? Problem)
{
    /// <summary>Gets the answer of a formula that was not entered.</summary>
    public static FormulaAnswer Empty { get; } = new(false, null, null);

    /// <summary>
    /// Asks a formula, once every property it needs has a value.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <param name="formulas">SimHub's engine.</param>
    /// <returns>The answer.</returns>
    public static FormulaAnswer Ask(Formula formula, IFormulas formulas)
    {
        if (formula.IsEmpty)
        {
            return Empty;
        }

        if (formula.Needs().FirstOrDefault(name => formulas.Read(name) is null) is { } missing)
        {
            return new FormulaAnswer(null, null, $"SimHub has no value for {missing}. Is the plugin or game that provides it running?");
        }

        var (value, error) = formulas.Evaluate(formula);
        if (error is not null)
        {
            return new FormulaAnswer(null, null, "The formula does not work: " + error);
        }

        return ToYesOrNo(value) is { } yes
            ? new FormulaAnswer(yes, value, null)
            : new FormulaAnswer(null, value, value is null ? "The formula has no value." : $"The formula gives \"{value}\", which is neither yes nor no.");
    }

    /// <summary>Reads a value as yes or no: SimHub gives some of them as numbers, and JavaScript may give text.</summary>
    /// <param name="value">The value.</param>
    /// <returns>Yes or no, or <see langword="null"/> when it is neither.</returns>
    private static bool? ToYesOrNo(object? value) => value switch
    {
        bool flag => flag,
        string text => bool.TryParse(text, out var flag) ? flag : null,
        _ => SimHubValue.Number(value) is { } number && !double.IsNaN(number) ? number != 0 : null,
    };
}
