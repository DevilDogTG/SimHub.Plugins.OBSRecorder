using System.Windows;
using System.Windows.Media;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// The left-menu icon: a camera with a recording dot, drawn as vectors so no image file has to ship with the plugin.
/// </summary>
internal static class PluginIcon
{
    /// <summary>
    /// Creates the icon.
    /// </summary>
    /// <returns>A frozen image.</returns>
    public static ImageSource Create()
    {
        var pen = new Pen(Brushes.White, 1.6) { LineJoin = PenLineJoin.Round };
        var drawing = new DrawingGroup();
        drawing.Children.Add(new GeometryDrawing(null, pen, new RectangleGeometry(new Rect(2.5, 6.5, 13, 11), 2, 2)));
        drawing.Children.Add(new GeometryDrawing(null, pen, Geometry.Parse("M15.5,10.5 L21.5,7.5 L21.5,16.5 L15.5,13.5")));
        drawing.Children.Add(new GeometryDrawing(Brushes.White, null, new EllipseGeometry(new Point(9, 12), 2.4, 2.4)));
        var image = new DrawingImage(drawing);
        image.Freeze();
        return image;
    }
}
