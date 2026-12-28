using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;

namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// The scenes that OBS should have: all that the settings name. Two with the same names are equal.
/// </summary>
public sealed class SceneSet : IReadOnlyCollection<string>, IEquatable<SceneSet>
{
    private readonly List<string> _names;

    /// <summary>
    /// Initializes a new instance of the <see cref="SceneSet"/> class.
    /// </summary>
    /// <param name="names">The names as entered; empty ones are left out.</param>
    public SceneSet(IEnumerable<string> names) =>
        _names = [.. names.Select(n => n.Trim()).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal)];

    /// <inheritdoc />
    public int Count => _names.Count;

    /// <inheritdoc />
    public IEnumerator<string> GetEnumerator() => _names.GetEnumerator();

    /// <inheritdoc />
    public bool Equals(SceneSet? other) => other is not null && new HashSet<string>(_names).SetEquals(other._names);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SceneSet);

    /// <inheritdoc />
    public override int GetHashCode() => _names.Aggregate(0, (hash, name) => hash ^ StringComparer.Ordinal.GetHashCode(name));

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}
