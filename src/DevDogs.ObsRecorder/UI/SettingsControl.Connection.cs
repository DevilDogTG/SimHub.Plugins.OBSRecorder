using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DevDogs.ObsRecorder.Core.Settings;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// The form for OBS's address, port and password; <see cref="ConnectionForm"/> has its rules.
/// </summary>
public partial class SettingsControl
{
    private static readonly Brush _good = Tone(0x51, 0xD3, 0x66);
    private static readonly Brush _warning = Tone(0xFF, 0xC8, 0x57);
    private static readonly Brush _bad = Tone(0xFF, 0x7B, 0x72);

    private readonly ConnectionForm _connection;
    private bool _filling;

    /// <summary>Gets the password as typed, from whichever of the two fields is on.</summary>
    private string TypedPassword =>
        ShownPasswordField.Visibility == Visibility.Visible ? ShownPasswordField.Text : PasswordField.Password;

    /// <summary>A colour for the line under the form.</summary>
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

    /// <summary>Whether something is to be seen, as WPF says it.</summary>
    /// <param name="visible">Whether it is.</param>
    /// <returns>The visibility.</returns>
    private static Visibility When(bool visible) => visible ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Puts the saved connection into the fields, the password left out, and shows the form.</summary>
    private void FillConnection()
    {
        _filling = true;
        HostField.Text = _connection.Saved.Host;
        PortField.Text = _connection.Saved.Port.ToString(System.Globalization.CultureInfo.InvariantCulture);
        PasswordField.Clear();
        ShownPasswordField.Clear();
        ShownPasswordField.Visibility = Visibility.Collapsed;
        _filling = false;

        HostText.Text = HostField.Text;
        PortText.Text = PortField.Text;
        PasswordText.Text = _connection.Saved.Password.Length > 0 ? "\u2022\u2022\u2022\u2022\u2022\u2022\u2022\u2022" : "None";
        ShowConnection();
    }

    /// <summary>Shows the fields or the saved connection, and the buttons that go with it.</summary>
    private void ShowConnection()
    {
        var saved = _connection.Stage == FormStage.Saved;
        var idle = _connection.Stage != FormStage.Checking;
        var shown = ShownPasswordField.Visibility == Visibility.Visible;

        HostText.Visibility = PortText.Visibility = PasswordText.Visibility = ChangeButton.Visibility = When(saved);
        HostField.Visibility = PortField.Visibility = EyeButton.Visibility = ConnectButton.Visibility = When(!saved);
        PasswordField.Visibility = When(!saved && !shown);
        CancelButton.Visibility = When(_connection.CanCancel);
        HostField.IsEnabled = PortField.IsEnabled = ShownPasswordField.IsEnabled = idle;
        EyeButton.IsEnabled = ConnectButton.IsEnabled = idle;

        // SimHub's style turns a disabled password box light grey, so this one is only put out of reach.
        PasswordField.Focusable = PasswordField.IsHitTestVisible = idle;
        PasswordField.Opacity = idle ? 1 : 0.5;
        if (!idle && PasswordField.IsKeyboardFocused)
        {
            Keyboard.ClearFocus();
        }

        ShowConnectionNote();
    }

    /// <summary>Shows whether the connection is saved, and whether it is right.</summary>
    private void ShowConnectionNote()
    {
        var note = _connection.Note;
        ConnectionNote.Text = note.Text;
        ConnectionNote.Opacity = note.Tone == NoteTone.Plain ? 0.7 : 1;
        if (note.Tone == NoteTone.Plain)
        {
            ConnectionNote.ClearValue(ForegroundProperty);
        }
        else
        {
            ConnectionNote.Foreground = note.Tone switch
            {
                NoteTone.Good => _good,
                NoteTone.Warning => _warning,
                _ => _bad,
            };
        }
    }

    /// <summary>Tries what was typed and saves it.</summary>
    private async void SaveConnection()
    {
        var saving = _connection.SaveAsync(HostField.Text, PortField.Text, TypedPassword); // never fails
        ShowConnection();
        await saving;
        if (_connection.Stage == FormStage.Saved)
        {
            FillConnection();
        }
        else
        {
            ShowConnection(); // what was typed stays, to be corrected
        }
    }

    /// <summary>Notes that something was typed.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">Not used.</param>
    private void ConnectionField_Changed(object sender, RoutedEventArgs e)
    {
        if (!_filling)
        {
            _connection.Typed(TypedPassword.Length > 0);
            ShowConnectionNote();
        }
    }

    /// <summary>Enter does what the button does.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">The key.</param>
    private void ConnectionField_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            SaveConnection();
        }
    }

    /// <summary>Tries what was typed and saves it.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void ConnectButton_Click(object sender, RoutedEventArgs e) => SaveConnection();

    /// <summary>Opens the fields, the cursor in the password: that is what changes most.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void ChangeButton_Click(object sender, RoutedEventArgs e)
    {
        _connection.Edit();
        ShowConnection();
        PasswordField.Focus();
    }

    /// <summary>Goes back to the saved connection.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void CancelButton_Click(object sender, RoutedEventArgs e)
    {
        _connection.Cancel();
        FillConnection();
    }

    /// <summary>Shows what is typed in the password field, or hides it again.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void EyeButton_Click(object sender, RoutedEventArgs e)
    {
        var show = ShownPasswordField.Visibility != Visibility.Visible;
        _filling = true; // the same text in the other field is not typing
        if (show)
        {
            ShownPasswordField.Text = PasswordField.Password;
            PasswordField.Clear();
        }
        else
        {
            PasswordField.Password = ShownPasswordField.Text;
            ShownPasswordField.Clear();
        }

        _filling = false;
        ShownPasswordField.Visibility = When(show);
        PasswordField.Visibility = When(!show);
        if (show)
        {
            ShownPasswordField.Focus();
            ShownPasswordField.CaretIndex = ShownPasswordField.Text.Length;
        }
        else
        {
            PasswordField.Focus();
        }
    }
}
