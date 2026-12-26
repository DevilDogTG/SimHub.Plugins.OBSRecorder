using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Settings;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// The plugin's page in SimHub. The fields are bound to the settings; each change is applied at once. The live status is
/// read twice a second while the page is shown.
/// </summary>
public partial class SettingsControl : UserControl
{
    private readonly PluginSettings _settings;
    private readonly Action _apply;
    private readonly Func<(RecorderStatus Status, DriveState Drive, string? Problem)?> _read;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsControl"/> class.
    /// </summary>
    /// <param name="settings">The settings to show and change.</param>
    /// <param name="apply">Saves the settings and puts them into effect.</param>
    /// <param name="read">Reads how things stand; <see langword="null"/> while the plugin is not running.</param>
    /// <param name="updates">The update check and install.</param>
    internal SettingsControl(
        PluginSettings settings,
        Action apply,
        Func<(RecorderStatus Status, DriveState Drive, string? Problem)?> read,
        PageUpdates updates)
    {
        _settings = settings;
        _apply = apply;
        _read = read;
        _updates = updates;
        DataContext = settings;
        InitializeComponent();
        InitializeUpdates();
        ShowPasswordNote();
        Binding.AddSourceUpdatedHandler(this, (_, _) => Changed());
        AddHandler(KeyDownEvent, new KeyEventHandler(CommitOnEnter));
        _timer.Tick += (_, _) => ShowStatus();
        Loaded += (_, _) =>
        {
            ShowStatus();
            _timer.Start();
            AttachUpdates();
        };
        Unloaded += (_, _) =>
        {
            _timer.Stop();
            DetachUpdates();
        };
    }

    /// <summary>Enter applies the text field it is pressed in, as leaving the field does.</summary>
    /// <param name="sender">The page.</param>
    /// <param name="e">The key.</param>
    private static void CommitOnEnter(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && e.OriginalSource is TextBox box)
        {
            box.GetBindingExpression(TextBox.TextProperty)?.UpdateSource();
        }
    }

    /// <summary>What the player is doing, in words.</summary>
    /// <param name="drive">What the player is doing.</param>
    /// <returns>The text.</returns>
    private static string Describe(DriveState drive) => !drive.GameOn
        ? "No truck game"
        : (drive.OnJob ? "On a job" : "No job")
            + (drive.Paused ? ", paused" : ", driving")
            + (drive.SenderOn ? "" : "; the program that sends the picture is closed");

    /// <summary>Puts a change into effect.</summary>
    private void Changed()
    {
        _apply();
        SettingsSaved(_settings);
    }

    /// <summary>Shows how things stand.</summary>
    private void ShowStatus()
    {
        if (_read() is not var (status, drive, problem))
        {
            return;
        }

        LinkText.Text = status.Link switch
        {
            LinkState.Connected => "Connected, OBS " + status.ObsVersion,
            LinkState.NotSetUp => "Not set up: enter the PC that runs OBS below",
            _ => "Not connected, trying again",
        };
        GameText.Text = Describe(drive);
        WantedText.Text = Describe(status.Wanted.Recording, status.Wanted.Scene);
        ObsText.Text = status.Recording is { } recording ? Describe(recording, status.Scene ?? "?") : "Unknown";
        var watching = status.WatchOnly ? Visibility.Visible : Visibility.Collapsed;
        WatchLabel.Visibility = watching;
        WatchText.Visibility = watching;
        WatchText.Text = $"OBS did the same: {status.Matches}, something else: {status.Differences} (details in SimHub's log)";
        ProblemText.Text = problem ?? "";
        ProblemText.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A recording and scene, in words.</summary>
    /// <param name="recording">The recording.</param>
    /// <param name="scene">The scene.</param>
    /// <returns>The text.</returns>
    private static string Describe(RecordingMode recording, string scene) => recording switch
    {
        RecordingMode.Recording => "Recording",
        RecordingMode.Paused => "Recording, paused",
        _ => "Not recording",
    } + ", on scene " + scene;

    /// <summary>Says whether a password is saved, without showing it.</summary>
    private void ShowPasswordNote() =>
        PasswordNote.Text = _settings.ProtectedPassword.Length > 0 ? "Saved. Type a new one to replace it." : "None saved.";

    /// <summary>Applies the password when its field is left.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">Not used.</param>
    private void PasswordField_LostKeyboardFocus(object sender, KeyboardFocusChangedEventArgs e) => TakePassword();

    /// <summary>Applies the password on Enter.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">The key.</param>
    private void PasswordField_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TakePassword();
        }
    }

    /// <summary>Encrypts and saves the typed password and empties the field.</summary>
    private void TakePassword()
    {
        if (PasswordField.Password.Length == 0)
        {
            return;
        }

        _settings.ProtectedPassword = Secret.Protect(PasswordField.Password);
        PasswordField.Clear();
        ShowPasswordNote();
        Changed();
    }
}
