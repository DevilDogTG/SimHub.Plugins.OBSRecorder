using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Threading;
using DevDogs.ObsRecorder.Core.Hosting;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Settings;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// The plugin's page in SimHub. The fields are bound to the settings and each change is applied at once, but for the
/// connection form. The live status is read twice a second while the page is shown.
/// </summary>
public partial class SettingsControl : UserControl
{
    private readonly PluginSettings _settings;
    private readonly Action<Action> _change;
    private readonly Func<RecorderHost?> _host;
    private readonly Func<RecorderHost, string?> _problem;
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromMilliseconds(500) };

    /// <summary>
    /// Initializes a new instance of the <see cref="SettingsControl"/> class.
    /// </summary>
    /// <param name="settings">The settings to show and change.</param>
    /// <param name="change">Runs a change to the settings, saves them and puts them into effect.</param>
    /// <param name="connection">The form for OBS's address, port and password.</param>
    /// <param name="host">The recorder; <see langword="null"/> while the plugin is not running.</param>
    /// <param name="problem">Says what is wrong with it.</param>
    /// <param name="updates">The update check and install.</param>
    internal SettingsControl(
        PluginSettings settings,
        Action<Action> change,
        ConnectionForm connection,
        Func<RecorderHost?> host,
        Func<RecorderHost, string?> problem,
        PageUpdates updates)
    {
        _settings = settings;
        _change = change;
        _connection = connection;
        _host = host;
        _problem = problem;
        _updates = updates;
        DataContext = settings;
        InitializeComponent();
        InitializeUpdates();
        FillConnection();
        StoppedSceneBox.Value = settings.StoppedScene;
        StoppedSceneBox.Edited += (_, _) => _change(() => _settings.StoppedScene = StoppedSceneBox.Value);
        Profiles.Attach(settings, change, host);
        AddButtonEditors();
        Header.IsOn = settings.Enabled;
        Header.Turned += (_, _) => Turn(Header.IsOn);
        Binding.AddSourceUpdatedHandler(this, (_, _) => Changed());
        AddHandler(KeyDownEvent, new KeyEventHandler(CommitOnEnter));
        _timer.Tick += (_, _) => ShowStatus();
        Loaded += (_, _) =>
        {
            Profiles.Start();
            ShowStatus();
            _timer.Start();
            AttachUpdates();
        };
        Unloaded += (_, _) =>
        {
            _timer.Stop();
            Profiles.Stop();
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
        ? (drive.Known ? "No game with a profile runs" : "Looking for the game: SimHub was started during a recording")
        : (drive.OnJob ? "To be recorded" : "Not to be recorded")
            + (drive.Paused ? ", paused" : "")
            + (drive.SenderOn ? "" : "; the program that sends the picture is closed");

    /// <summary>Adds the fields for the buttons that no profile owns. SimHub lists the same under Controls and events.</summary>
    private void AddButtonEditors()
    {
        ButtonsPlace.Children.Add(ProfilesPanel.ButtonEditor("NextProfile", "Next profile for this game"));
        ButtonsPlace.Children.Add(ProfilesPanel.ButtonEditor("PreviousProfile", "Previous profile for this game"));
        ButtonsPlace.Children.Add(ProfilesPanel.ButtonEditor("AutomaticProfile", "Let the game choose"));
    }

    /// <summary>Turns the plugin off or on.</summary>
    /// <param name="on">Whether it is to be on.</param>
    private void Turn(bool on)
    {
        _change(() => _settings.Enabled = on);
        ShowStatus();
    }

    /// <summary>Puts a change into effect.</summary>
    private void Changed()
    {
        _change(() => { });
        SettingsSaved(_settings);
    }

    /// <summary>Shows how things stand.</summary>
    private void ShowStatus()
    {
        if (_host() is not { } host)
        {
            return;
        }

        var status = host.Worker.Status;
        var problem = _problem(host);
        var off = !_settings.Enabled;
        Header.ShowStatus(HeaderStatus.Of(status, _settings.Enabled), problem);
        Profiles.Refresh();
        StoppedSceneBox.Offer(status.Scenes);

        _connection.Observe(status.Link, status.LinkFailure);
        ShowConnectionNote();
        LinkText.Text = status.Link switch
        {
            LinkState.Connected => "Connected, OBS " + status.ObsVersion,
            LinkState.Off => "None, the plugin is off",
            LinkState.NotSetUp => "Not set up: enter the PC that runs OBS below",
            _ => "Not connected, trying again",
        };
        GameText.Text = Describe(host.Drive);
        WantedText.Text = off
            ? "Left alone while the plugin is off"
            : status.Wanted is { Active: false, Known: false }
            ? "Left as it is until the game is found"
            : status.Wanted.Recording == RecordingMode.Paused && status.Recording == RecordingMode.Off
            ? Describe(RecordingMode.Off, status.Wanted.Scene) + ", records once the game goes on"
            : Describe(status.Wanted.Recording, status.Wanted.Scene);
        ObsText.Text = status.Recording is { } recording ? Describe(recording, status.Scene ?? "?") : "Unknown";
        var watching = When(status.WatchOnly && !off);
        WatchLabel.Visibility = watching;
        WatchText.Visibility = watching;
        WatchText.Text = $"OBS did the same: {status.Matches}, something else: {status.Differences} (details in SimHub's log)";
        ProblemText.Text = problem ?? "";
        ProblemText.Visibility = problem is null ? Visibility.Collapsed : Visibility.Visible;
    }

    /// <summary>A recording and scene, in words.</summary>
    /// <param name="recording">The recording.</param>
    /// <param name="scene">The scene; <see langword="null"/> when it is left as it is.</param>
    /// <returns>The text.</returns>
    private static string Describe(RecordingMode recording, string? scene) => recording switch
    {
        RecordingMode.Recording => "Recording",
        RecordingMode.Paused => "Recording, paused",
        _ => "Not recording",
    } + (scene is null ? "" : ", on scene " + scene);
}
