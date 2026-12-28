using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using System.Windows.Input;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// Edits the name of an OBS scene and says when OBS has none of that name.
/// </summary>
public partial class SceneField : UserControl
{
    private string _scene = "";
    private IReadOnlyList<string>? _offered;

    /// <summary>
    /// Initializes a new instance of the <see cref="SceneField"/> class.
    /// </summary>
    public SceneField() => InitializeComponent();

    /// <summary>Raised when the user has changed the scene.</summary>
    public event EventHandler? Edited;

    /// <summary>Gets a value indicating whether OBS has no scene of that name.</summary>
    internal bool IsMissing => _scene.Trim().Length > 0 && _offered?.Contains(_scene.Trim()) == false;

    /// <summary>Gets or sets the scene. Setting it raises nothing.</summary>
    public string Scene
    {
        get => _scene;
        set
        {
            _scene = value;
            Field.Text = value;
            ShowNote();
        }
    }

    /// <summary>Takes the note beside it away, for a row of a table, which says elsewhere how it stands.</summary>
    internal void MakeCompact()
    {
        Field.ToolTip = null;
        NoteText.Visibility = System.Windows.Visibility.Collapsed;
    }

    /// <summary>
    /// Offers OBS's scenes.
    /// </summary>
    /// <param name="scenes">The scenes; <see langword="null"/> while OBS is away.</param>
    internal void Offer(IReadOnlyList<string>? scenes)
    {
        if (ReferenceEquals(scenes, _offered) || Field.IsDropDownOpen || Field.IsKeyboardFocusWithin)
        {
            return;
        }

        _offered = scenes;
        Field.ItemsSource = scenes;
        Field.Text = _scene; // a new list empties the field
        ShowNote();
    }

    /// <summary>Says when OBS has no such scene.</summary>
    private void ShowNote()
    {
        var missing = IsMissing;
        NoteText.Text = missing ? "OBS has no scene of that name" : _scene.Trim().Length == 0 ? "Empty: OBS keeps its scene" : "";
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
        var scene = Field.Text.Trim();
        if (scene != _scene)
        {
            Scene = scene;
            Edited?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Takes a scene that was picked from the list.</summary>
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
