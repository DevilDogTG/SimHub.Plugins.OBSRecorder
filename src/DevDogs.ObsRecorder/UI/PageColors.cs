using System.Windows.Media;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// The colours of the lines that say how something stands.
/// </summary>
internal static class PageColors
{
    /// <summary>Gets the colour of what is right.</summary>
    public static Brush Good { get; } = Tone(0x51, 0xD3, 0x66);

    /// <summary>Gets the colour of what may be wrong.</summary>
    public static Brush Warning { get; } = Tone(0xFF, 0xC8, 0x57);

    /// <summary>Gets the colour of what is wrong.</summary>
    public static Brush Bad { get; } = Tone(0xFF, 0x7B, 0x72);

    /// <summary>Gets the colour of what is off.</summary>
    public static Brush Off { get; } = Tone(0x80, 0x80, 0x80);

    /// <summary>Gets the colour of a button that deletes, dark enough for white text.</summary>
    public static Brush Delete { get; } = Tone(0xB3, 0x26, 0x1E);

    /// <summary>Makes a colour.</summary>
    /// <param name="red">Red.</param>
    /// <param name="green">Green.</param>
    /// <param name="blue">Blue.</param>
    /// <returns>The brush.</returns>
    private static Brush Tone(
        byte red,
        byte green,
        byte blue)
    {
        var brush = new SolidColorBrush(Color.FromRgb(red, green, blue));
        brush.Freeze();
        return brush;
    }
}
