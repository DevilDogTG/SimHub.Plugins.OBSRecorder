using System;
using System.Globalization;

namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// Reads SimHub property values, which come as objects of any type or as <see langword="null"/>.
/// </summary>
public static class SimHubValue
{
    /// <summary>
    /// A yes/no value.
    /// </summary>
    /// <param name="value">The property's value.</param>
    /// <returns>The value; <see langword="null"/> when it is no yes/no value.</returns>
    public static bool? Flag(object? value) => value as bool?;

    /// <summary>
    /// A number.
    /// </summary>
    /// <param name="value">The property's value.</param>
    /// <returns>The number; <see langword="null"/> when it is none.</returns>
    public static double? Number(object? value) => value switch
    {
        null or string or bool or char or DateTime => null,
        IConvertible number => number.ToDouble(CultureInfo.InvariantCulture),
        _ => null,
    };
}
