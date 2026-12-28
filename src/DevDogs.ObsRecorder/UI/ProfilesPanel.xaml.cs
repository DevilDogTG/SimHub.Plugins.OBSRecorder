using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DevDogs.ObsRecorder.Core.Hosting;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Settings;
using SimHub.Plugins.Styles;
using SimHub.Plugins.UI;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// The page's PROFILES section: the profiles, and one of them to change. Each change is applied at once.
/// </summary>
public partial class ProfilesPanel : UserControl
{
    private readonly ConditionsPanel _conditions;
    private readonly PageTable _gamesTable = new(("Game", new GridLength(1, GridUnitType.Star)), ("SimHub's code", new GridLength(180)), ("", GridLength.Auto))
    {
        Width = 560,
        HorizontalAlignment = HorizontalAlignment.Left,
    };

    private PluginSettings _settings = new();
    private Action<Action> _change = edit => edit();
    private Func<RecorderHost?> _host = () => null;
    private IReadOnlyList<GameOption> _games = [];
    private RecordingProfile? _profile;
    private bool _filling;

    /// <summary>
    /// Initializes a new instance of the <see cref="ProfilesPanel"/> class.
    /// </summary>
    public ProfilesPanel()
    {
        InitializeComponent();
        _conditions = new ConditionsPanel(edit => Change(_ => edit()));
        ConditionsPlace.Content = _conditions;
    }

    /// <summary>
    /// Gives it the profiles.
    /// </summary>
    /// <param name="settings">The settings that hold them.</param>
    /// <param name="change">Runs a change to the settings, saves them and puts them into effect.</param>
    /// <param name="host">The recorder; <see langword="null"/> while the plugin is not running.</param>
    internal void Attach(
        PluginSettings settings,
        Action<Action> change,
        Func<RecorderHost?> host)
    {
        _settings = settings;
        _change = change;
        _host = host;
        _games = [new GameOption(NoGame.Code, "No game running"), .. SimHubGames.All()];
        TemplateBox.ItemsSource = ProfileTemplates.All;
        TemplateBox.SelectedIndex = 0;
        ListProfiles(settings.Profiles.FirstOrDefault(p => p.Id == host()?.Profile?.Id) ?? settings.Profiles.FirstOrDefault());
    }

    /// <summary>The page is shown: asks OBS for its scenes and sound sources, and the formulas for their answers.</summary>
    internal void Start()
    {
        _host()?.Worker.RefreshNames();
        _host()?.Show(_profile?.Copy());
    }

    /// <summary>The page is no longer shown.</summary>
    internal void Stop() => _host()?.Show(null);

    /// <summary>Shows how things stand right now.</summary>
    internal void Refresh()
    {
        if (_host() is not { } host)
        {
            return;
        }

        var game = host.Playing;
        InUseText.Text = string.IsNullOrEmpty(game)
            ? "SimHub has no game selected"
            : host.Profile is not { } used ? NameOf(game!) + ": no profile, nothing is recorded"
            : (used.Name == NameOf(game!) ? "" : NameOf(game!) + ": ") + used.Name + (host.IsPicked ? ", picked by you" : "");
        AutomaticButton.Visibility = host.IsPicked ? Visibility.Visible : Visibility.Collapsed;
        UseButton.IsEnabled = _profile is not null && !string.IsNullOrEmpty(game) && host.Profile?.Id != _profile.Id
            && (game != NoGame.Code || _profile.IsFor(game)); // else it would count for the next game only
        _conditions.Refresh(host.Readout, host.Worker.Status);
    }

    /// <summary>A small button with SimHub's look.</summary>
    /// <param name="content">Its text.</param>
    /// <param name="hint">What it does.</param>
    /// <param name="click">Does it.</param>
    /// <returns>The button.</returns>
    internal static SHButtonSecondary SmallButton(
        string content,
        string hint,
        Action click)
    {
        var button = new SHButtonSecondary
        {
            Content = content,
            ToolTip = hint,
            Height = 28,
            Padding = new Thickness(8, 0, 8, 0),
            Margin = new Thickness(0, 0, 4, 0),
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        button.Click += (_, _) => click();
        return button;
    }

    /// <summary>SimHub's own field for putting an action on a button.</summary>
    /// <param name="action">The action's name.</param>
    /// <param name="label">Its text.</param>
    /// <returns>The field.</returns>
    internal static ControlsEditor ButtonEditor(string action, string label) =>
        new() { ActionName = nameof(DDObsRecorderPlugin) + "." + action, FriendlyName = label };

    /// <summary>A small button that takes something out of a list.</summary>
    /// <param name="hint">What it does.</param>
    /// <param name="click">Does it.</param>
    /// <returns>The button.</returns>
    internal static SHButtonSecondary TakeOutButton(string hint, Action click)
    {
        var button = SmallButton("\u2715", hint, click);
        button.Background = button.BorderBrush = PageColors.Delete;
        return button;
    }

    /// <summary>A game's name, or its code when SimHub does not list it.</summary>
    /// <param name="code">SimHub's code.</param>
    /// <returns>The name.</returns>
    private string NameOf(string code) =>
        _games.FirstOrDefault(g => g.Code.Equals(code, StringComparison.OrdinalIgnoreCase))?.Name ?? code;

    /// <summary>Changes the profile that is shown.</summary>
    /// <param name="edit">The change.</param>
    private void Change(Action<RecordingProfile> edit)
    {
        if (_filling || _profile is not { } profile)
        {
            return;
        }

        _change(() => edit(profile));
        _host()?.Show(profile.Copy());
    }

    /// <summary>Lists the profiles and shows one.</summary>
    /// <param name="selected">The one to show.</param>
    private void ListProfiles(RecordingProfile? selected)
    {
        _filling = true;
        ProfileBox.ItemsSource = _settings.Profiles.ToList();
        ProfileBox.SelectedItem = selected;
        _filling = false;
        ShowProfile(selected);
    }

    /// <summary>Shows a profile in the fields.</summary>
    /// <param name="profile">The profile, or <see langword="null"/> when there is none.</param>
    private void ShowProfile(RecordingProfile? profile)
    {
        _profile = profile;
        DeleteButton.Content = "Delete";
        CopyButton.IsEnabled = DeleteButton.IsEnabled = profile is not null;
        ProfileBlock.Visibility = profile is null ? Visibility.Collapsed : Visibility.Visible;
        _host()?.Show(profile?.Copy());
        if (profile is null)
        {
            return;
        }

        _filling = true;
        ProfileBlock.Title = profile.Name;
        NameField.Text = profile.Name;
        StayBox.SelectedIndex = profile.StaysAfterButton ? 0 : 1;
        ProfileButtonPlace.Content = ButtonEditor("UseProfile" + profile.Number, "Button for this profile");
        ShowGames(profile);
        _conditions.Show(profile.Conditions);
        _filling = false;
        Refresh();
    }

    /// <summary>Shows a list to add a game from, and below it the profile's games.</summary>
    /// <param name="profile">The profile.</param>
    private void ShowGames(RecordingProfile profile)
    {
        _gamesTable.Clear();
        foreach (var code in profile.Games.ToList())
        {
            _gamesTable.AddRow(
                new TextBlock { Text = NameOf(code), TextTrimming = TextTrimming.CharacterEllipsis },
                new TextBlock { Text = code == NoGame.Code ? "" : code, Opacity = 0.7, TextTrimming = TextTrimming.CharacterEllipsis },
                TakeOutButton("Take this game out", () => Change(p =>
                {
                    p.Games.Remove(code);
                    ShowGames(p);
                })));
        }

        if (profile.Games.Count == 0)
        {
            _gamesTable.AddNote("None yet. Without a game only its button picks this profile.");
        }

        // SimHub's current game stands first: a new custom game may not be in the list yet.
        var current = _host()?.Playing;
        var offered = _games.Where(g => !profile.IsFor(g.Code) && !g.Code.Equals(current, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!string.IsNullOrEmpty(current) && !profile.IsFor(current))
        {
            offered.Insert(0, new GameOption(current!, NameOf(current!) + " (now)"));
        }

        var add = new ComboBox
        {
            Width = 200,
            Margin = new Thickness(0, 6, 0, 8),
            HorizontalAlignment = HorizontalAlignment.Left,
            ItemsSource = offered,
            DisplayMemberPath = nameof(GameOption.Name),
            IsEditable = true,
            IsReadOnly = true,
            Text = "Add a game...",
        };
        add.DropDownClosed += (_, _) =>
        {
            if (add.SelectedItem is GameOption game)
            {
                Change(p =>
                {
                    p.Games.Add(game.Code);
                    ShowGames(p);
                });
            }
        };
        GamesPlace.Children.Clear();
        GamesPlace.Children.Add(add);
        GamesPlace.Children.Add(_gamesTable);
    }

    /// <summary>Adds a condition, at first without a formula.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void AddConditionButton_Click(object sender, RoutedEventArgs e) => _conditions.Add();

    /// <summary>Takes the profile's name.</summary>
    private void TakeName()
    {
        var name = NameField.Text.Trim();
        if (_filling || _profile is not { } profile || name.Length == 0 || name == profile.Name)
        {
            return;
        }

        Change(p => p.Name = name);
        ListProfiles(profile);
    }

    /// <summary>Takes the name when its field is left.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">Not used.</param>
    private void Text_Commit(object sender, RoutedEventArgs e) => TakeName();

    /// <summary>Takes the name on Enter.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">The key.</param>
    private void Text_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TakeName();
        }
    }

    /// <summary>Shows the profile that was picked from the list.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Not used.</param>
    private void ProfileBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_filling)
        {
            ShowProfile(ProfileBox.SelectedItem as RecordingProfile);
        }
    }

    /// <summary>Takes what happens after a button.</summary>
    /// <param name="sender">The list.</param>
    /// <param name="e">Not used.</param>
    private void StayBox_SelectionChanged(object sender, SelectionChangedEventArgs e) =>
        Change(p => p.StaysAfterButton = StayBox.SelectedIndex == 0);

    /// <summary>Picks the shown profile, as its button does.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void UseButton_Click(object sender, RoutedEventArgs e)
    {
        _host()?.Pick(_profile?.Number);
        Refresh();
    }

    /// <summary>Goes back to the game's own choice.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void AutomaticButton_Click(object sender, RoutedEventArgs e)
    {
        _host()?.Pick(null);
        Refresh();
    }

    /// <summary>Adds a profile from the chosen template.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void AddButton_Click(object sender, RoutedEventArgs e) => Add(TemplateBox.SelectedItem as RecordingProfile, _settings.AddFromTemplate);

    /// <summary>Adds a copy of the shown profile.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void CopyButton_Click(object sender, RoutedEventArgs e) => Add(_profile, _settings.Add);

    /// <summary>Adds a profile and shows it.</summary>
    /// <param name="template">What to start from.</param>
    /// <param name="add">Adds it to the settings.</param>
    private void Add(RecordingProfile? template, Func<RecordingProfile, RecordingProfile> add)
    {
        if (template is null)
        {
            return;
        }

        RecordingProfile? added = null;
        _change(() => added = add(template));
        ListProfiles(added);
    }

    /// <summary>Deletes the shown profile at the second click: there is no way back.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void DeleteButton_Click(object sender, RoutedEventArgs e)
    {
        if (_profile is not { } profile)
        {
            return;
        }

        if (DeleteButton.Content is not "Really delete it")
        {
            DeleteButton.Content = "Really delete it";
            return;
        }

        _change(() => _settings.Profiles.Remove(profile));
        ListProfiles(_settings.Profiles.FirstOrDefault());
    }

    /// <summary>Forgets the first click when the user goes elsewhere.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void DeleteButton_LostFocus(object sender, RoutedEventArgs e) => DeleteButton.Content = "Delete";
}
