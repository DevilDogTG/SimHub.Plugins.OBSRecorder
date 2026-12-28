using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;
using Newtonsoft.Json;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// A formula as SimHub's own editor writes it.
/// </summary>
/// <param name="Text">The formula.</param>
/// <param name="JavaScript">Whether it is JavaScript; SimHub's formula language when not.</param>
/// <param name="Setup">JavaScript that SimHub runs once before the first time, or <see langword="null"/>.</param>
public sealed record Formula(
    string Text,
    bool JavaScript = false,
    string? Setup = null)
{
    private static readonly Regex _literal = new(@"'(?:\\.|[^'\\])*'", RegexOptions.Compiled);
    private static readonly Regex _property = new(@"\[([^\[\]]+)\]", RegexOptions.Compiled);
    private static readonly Regex _defaulted = new(@"\bisnull\s*\(\s*\[[^\[\]]+\]", RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex _scriptProperty = new(@"\$prop\(\s*(['""])(.+?)\1\s*\)", RegexOptions.Compiled);

    private static readonly Regex _scriptDefaulted = new(
        @"\bisnull\s*\(\s*\$prop\(\s*(['""]).+?\1\s*\)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    /// <summary>Gets the formula that says nothing.</summary>
    public static Formula None { get; } = new("");

    /// <summary>Gets a value indicating whether nothing was entered.</summary>
    [JsonIgnore]
    public bool IsEmpty => string.IsNullOrWhiteSpace(Text);

    /// <summary>
    /// The SimHub properties it cannot do without. SimHub reads a missing one as no, and <c>!</c> of it as yes, so each has to
    /// have a value before the formula means anything. One inside <c>isnull(…, …)</c> is left out: the formula says itself
    /// what to take instead. A name that JavaScript puts together while it runs is not seen.
    /// </summary>
    /// <returns>The names, each once.</returns>
    public IReadOnlyList<string> Needs()
    {
        var names = JavaScript
            ? _scriptProperty.Matches(_scriptDefaulted.Replace(Text, "isnull(0")).Cast<Match>().Select(m => m.Groups[2].Value)
            : _property.Matches(_defaulted.Replace(_literal.Replace(Text, "''"), "isnull(0")).Cast<Match>().Select(m => m.Groups[1].Value);
        return names.Distinct(StringComparer.Ordinal).ToList();
    }

    /// <summary>A formula that has a text.</summary>
    /// <param name="formula">The formula as read from a file.</param>
    /// <returns>The formula, or the one that says nothing.</returns>
    internal static Formula Filled(Formula? formula) => formula?.Text is null ? None : formula;
}
