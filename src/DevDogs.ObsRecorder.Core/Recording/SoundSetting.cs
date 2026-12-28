using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// What can be set for a sound source in OBS.
/// </summary>
public enum SoundKind
{
    /// <summary>Whether it is muted: 1 for yes, 0 for no.</summary>
    Mute,

    /// <summary>Its volume in dB.</summary>
    Volume,
}

/// <summary>
/// One setting of a sound source in OBS.
/// </summary>
/// <param name="Kind">What is set.</param>
/// <param name="Source">The source's name in OBS.</param>
/// <param name="Value">What it is set to; see <see cref="SoundKind"/>.</param>
public sealed record SoundSetting(
    SoundKind Kind,
    string Source,
    double Value)
{
    /// <summary>The lowest volume OBS takes, in dB: silence.</summary>
    public const double Silent = -100;

    /// <summary>The highest volume OBS takes, in dB.</summary>
    public const double Loudest = 26;

    /// <summary>
    /// Whether a value is the same as this one's. OBS keeps a volume as a factor, so in dB it comes back a little different.
    /// </summary>
    /// <param name="value">The value.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool Is(double value) => Math.Abs(value - Value) < 0.05;

    /// <summary>
    /// The setting in words, for the page, the log and the <c>Wanted</c> property.
    /// </summary>
    /// <returns>For example <c>Mic/Aux muted</c>.</returns>
    public override string ToString() => Kind == SoundKind.Mute
        ? $"{Source} {(Value > 0 ? "muted" : "unmuted")}"
        : $"{Source} at {Value.ToString("0.#", CultureInfo.InvariantCulture)} dB";
}

/// <summary>
/// What the sound sources in OBS should be set to. Two with the same settings are equal.
/// </summary>
public sealed class SoundSet : IReadOnlyCollection<SoundSetting>, IEquatable<SoundSet>
{
    private readonly List<SoundSetting> _settings;

    /// <summary>
    /// Initializes a new instance of the <see cref="SoundSet"/> class.
    /// </summary>
    /// <param name="settings">The settings, the most important first: of several for one thing the first counts.</param>
    public SoundSet(IEnumerable<SoundSetting> settings) =>
        _settings = [.. settings.GroupBy(s => (s.Kind, s.Source)).Select(g => g.First())];

    /// <summary>Gets the one that leaves all sound as it is.</summary>
    public static SoundSet None { get; } = new([]);

    /// <inheritdoc />
    public int Count => _settings.Count;

    /// <inheritdoc />
    public IEnumerator<SoundSetting> GetEnumerator() => _settings.GetEnumerator();

    /// <inheritdoc />
    public bool Equals(SoundSet? other) => other is not null && new HashSet<SoundSetting>(_settings).SetEquals(other._settings);

    /// <inheritdoc />
    public override bool Equals(object? obj) => Equals(obj as SoundSet);

    /// <inheritdoc />
    public override int GetHashCode() => _settings.Aggregate(0, (hash, setting) => hash ^ setting.GetHashCode());

    /// <inheritdoc />
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>
/// A sound setting that the plugin has changed in OBS and will put back. It is kept over a SimHub restart: a muted microphone
/// must not stay muted because SimHub was closed.
/// </summary>
/// <param name="Kind">What was changed.</param>
/// <param name="Source">The source's name in OBS.</param>
/// <param name="Before">What it was before.</param>
/// <param name="Set">What the plugin set it to.</param>
/// <param name="ChangedAtUtc">When it was changed.</param>
public sealed record ChangedSound(
    SoundKind Kind,
    string Source,
    double Before,
    double Set,
    DateTime ChangedAtUtc);
