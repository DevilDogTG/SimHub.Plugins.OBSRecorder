using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// Edits the name of an OBS scene, or of a sound source, and says when OBS has none of that name.
/// </summary>
public partial class ObsNameField : UserControl
{
    private string _value = "";
    private IReadOnlyList<string>? _offered;

    /// <summary>
    /// Initializes a new instance of the <see cref="ObsNameField"/> class.
    /// </summary>
    public ObsNameField() => InitializeComponent();

    /// <summary>Raised when the user has changed the name.</summary>
    public event EventHandler? Edited;

    /// <summary>Gets or sets what it says beside an empty field.</summary>
    internal string EmptyNote { get; set; } = "Empty: OBS keeps its scene";

    /// <summary>Gets or sets what it says when OBS has nothing of that name.</summary>
    internal string MissingNote { get; set; } = "OBS has no scene of that name";

    /// <summary>Gets or sets what else stands in the line, between the field and its note.</summary>
    internal UIElement? Beside
    {
        get => BesidePlace.Content as UIElement;
        set => BesidePlace.Content = value;
    }

    /// <summary>Gets a value indicating whether OBS has nothing of that name.</summary>
    internal bool IsMissing => _value.Trim().Length > 0 && _offered?.Contains(_value.Trim()) == false;

    /// <summary>Gets or sets the name. Setting it raises nothing.</summary>
    public string Value
    {
        get => _value;
        set
        {
            _value = value;
            Field.Text = value;
            ShowNote();
        }
    }

    /// <summary>
    /// Offers the names OBS has.
    /// </summary>
    /// <param name="names">The names; <see langword="null"/> while OBS is away.</param>
    internal void Offer(IReadOnlyList<string>? names)
    {
        if (ReferenceEquals(names, _offered) || Field.IsDropDownOpen || Field.IsKeyboardFocusWithin)
        {
            return;
        }

        _offered = names;
        Field.ItemsSource = names;
        Field.Text = _value; // a new list empties the field
        ShowNote();
    }

    /// <summary>Says when OBS has nothing of that name.</summary>
    private void ShowNote()
    {
        var missing = IsMissing;
        NoteText.Text = missing ? MissingNote : _value.Trim().Length == 0 ? EmptyNote : "";
        NoteText.Opacity = missing ? 1 : 0.7;
        if (missing)
        {
            NoteText.Foreground = PageColors.Warning;
        }
        else
        {
            NoteText.ClearValue(ForegroundProperty);
        }
    }

    /// <summary>Takes what is in the field.</summary>
    private void Take()
    {
        var name = Field.Text.Trim();
        if (name != _value)
        {
            Value = name;
            Edited?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Takes a name that was picked from the list.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">Not used.</param>
    private void Field_DropDownClosed(object sender, EventArgs e) => Take();

    /// <summary>Takes what was typed when the field is left.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">Not used.</param>
    private void Field_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        if (!Field.IsKeyboardFocusWithin && !Field.IsDropDownOpen)
        {
            Take();
        }
    }

    /// <summary>Takes what was typed on Enter.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">The key.</param>
    private void Field_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            Take();
        }
    }
}
