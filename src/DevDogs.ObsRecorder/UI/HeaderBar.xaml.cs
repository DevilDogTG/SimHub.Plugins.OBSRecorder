using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using DevDogs.ObsRecorder.Core.Settings;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// The top of the page: the plugin's name, how it stands, and the switch that turns it off and on.
/// </summary>
public partial class HeaderBar : UserControl
{
    private bool _on;

    /// <summary>
    /// Initializes a new instance of the <see cref="HeaderBar"/> class.
    /// </summary>
    public HeaderBar()
    {
        InitializeComponent();
        Logo.Source = PluginIcon.Create();
    }

    /// <summary>Raised when the user has turned the plugin off or on.</summary>
    public event EventHandler? Turned;

    /// <summary>Gets or sets a value indicating whether the switch is on. Setting it raises nothing.</summary>
    public bool IsOn
    {
        get => _on;
        set
        {
            _on = value;
            OnSide.IsChecked = value;
            OffSide.IsChecked = !value;
        }
    }

    /// <summary>
    /// Shows the running version.
    /// </summary>
    /// <param name="version">The version, for example <c>1.0.0-dev.1</c>.</param>
    internal void ShowVersion(string version) => VersionText.Text = "Version " + version;

    /// <summary>
    /// Shows how the plugin stands.
    /// </summary>
    /// <param name="note">The words, and the tone for the dot.</param>
    /// <param name="problem">What is wrong, for whoever points at it.</param>
    internal void ShowStatus(FormNote note, string? problem)
    {
        StatusText.Text = note.Text;
        StatusPill.ToolTip = problem;
        Dot.Fill = note.Tone switch
        {
            NoteTone.Good => PageColors.Good,
            NoteTone.Warning => PageColors.Warning,
            NoteTone.Bad => PageColors.Bad,
            _ => Brushes.Gray,
        };
    }

    /// <summary>Takes the side that was clicked.</summary>
    /// <param name="sender">The side.</param>
    /// <param name="e">Not used.</param>
    private void Side_Click(object sender, RoutedEventArgs e)
    {
        var on = ReferenceEquals(sender, OnSide);
        if (on != _on)
        {
            IsOn = on;
            Turned?.Invoke(this, EventArgs.Empty);
        }
    }
}
