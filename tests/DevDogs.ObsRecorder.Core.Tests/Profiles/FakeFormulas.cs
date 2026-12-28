using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using DevDogs.ObsRecorder.Core.Profiles;

namespace DevDogs.ObsRecorder.Core.Tests.Profiles;

/// <summary>
/// Plays SimHub's properties and the few formulas the tests use, with SimHub's own answers for a missing value: it is no, and
/// its opposite yes.
/// </summary>
public sealed class FakeFormulas : IFormulas
{
    private static readonly Regex _one = new(@"^(!?)\[([^\]]+)\]$");
    private static readonly Regex _is = new(@"^\[([^\]]+)\] = '([^']*)'$");

    public Dictionary<string, object?> Values { get; } = [];

    /// <summary>Gets answers for formulas by their text; an exception's message is the engine's error.</summary>
    public Dictionary<string, Func<object?>> Others { get; } = [];

    public object? Read(string property) => Values.TryGetValue(property, out var value) ? value : null;

    public (object? Value, string? Error) Evaluate(Formula formula)
    {
        if (Others.TryGetValue(formula.Text, out var other))
        {
            try
            {
                return (other(), null);
            }
            catch (InvalidOperationException ex)
            {
                return (null, ex.Message);
            }
        }

        if (_one.Match(formula.Text) is { Success: true } one)
        {
            var value = Read(one.Groups[2].Value);
            return (one.Groups[1].Length == 0 ? value : value is not true, null);
        }

        return _is.Match(formula.Text) is { Success: true } same
            ? (Equals(Read(same.Groups[1].Value), same.Groups[2].Value), null)
            : (null, "unknown to the fake");
    }
}
