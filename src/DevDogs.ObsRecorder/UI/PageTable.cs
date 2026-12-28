using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// A small table with a header and lines between its rows. Its cells hold the page's own fields, which can be changed at once.
/// </summary>
internal sealed class PageTable : Border
{
    private readonly Grid _grid = new();
    private readonly string[] _headers;

    /// <summary>
    /// Initializes a new instance of the <see cref="PageTable"/> class.
    /// </summary>
    /// <param name="columns">Each column's header and width.</param>
    public PageTable(params (string Header, GridLength Width)[] columns)
    {
        _headers = new string[columns.Length];
        for (var i = 0; i < columns.Length; i++)
        {
            _headers[i] = columns[i].Header;
            _grid.ColumnDefinitions.Add(new ColumnDefinition { Width = columns[i].Width });
        }

        BorderBrush = Line;
        BorderThickness = new Thickness(1);
        Child = _grid;
        Clear();
    }

    /// <summary>Gets the colour of its lines.</summary>
    internal static Brush Line { get; } = Shade(0x30);

    /// <summary>Gets what is behind its header.</summary>
    internal static Brush HeaderFill { get; } = Shade(0x14);

    /// <summary>Takes all rows out; the header stays.</summary>
    public void Clear()
    {
        _grid.Children.Clear();
        _grid.RowDefinitions.Clear();
        AddLine(28, HeaderFill);
        for (var i = 0; i < _headers.Length; i++)
        {
            Place(new TextBlock { Text = _headers[i], Opacity = 0.7 }, i);
        }
    }

    /// <summary>
    /// Adds a row.
    /// </summary>
    /// <param name="cells">What is in it, one for each column.</param>
    public void AddRow(params FrameworkElement[] cells)
    {
        AddLine(36, null);
        for (var i = 0; i < cells.Length; i++)
        {
            Place(cells[i], i);
        }
    }

    /// <summary>
    /// Adds a row that is one text, for a table without any.
    /// </summary>
    /// <param name="text">The text.</param>
    public void AddNote(string text)
    {
        AddLine(36, null);
        var note = new TextBlock { Text = text, Opacity = 0.7, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumnSpan(note, _headers.Length);
        Place(note, 0);
    }

    /// <summary>A light shade over SimHub's dark page.</summary>
    /// <param name="alpha">How much of it.</param>
    /// <returns>The brush.</returns>
    private static Brush Shade(byte alpha)
    {
        var brush = new SolidColorBrush(Color.FromArgb(alpha, 0xFF, 0xFF, 0xFF));
        brush.Freeze();
        return brush;
    }

    /// <summary>Begins a row, with a line above it unless it is the first.</summary>
    /// <param name="height">Its least height.</param>
    /// <param name="fill">What is behind it.</param>
    private void AddLine(double height, Brush? fill)
    {
        var line = new Border
        {
            Background = fill,
            BorderBrush = Line,
            BorderThickness = new Thickness(0, _grid.RowDefinitions.Count == 0 ? 0 : 1, 0, 0),
        };
        _grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto, MinHeight = height });
        Grid.SetRow(line, _grid.RowDefinitions.Count - 1);
        Grid.SetColumnSpan(line, _headers.Length);
        _grid.Children.Add(line);
    }

    /// <summary>Puts something into the last row.</summary>
    /// <param name="cell">What.</param>
    /// <param name="column">The column.</param>
    private void Place(FrameworkElement cell, int column)
    {
        cell.Margin = new Thickness(8, 4, 8, 4);
        cell.VerticalAlignment = VerticalAlignment.Center;
        Grid.SetRow(cell, _grid.RowDefinitions.Count - 1);
        Grid.SetColumn(cell, column);
        _grid.Children.Add(cell);
    }
}
