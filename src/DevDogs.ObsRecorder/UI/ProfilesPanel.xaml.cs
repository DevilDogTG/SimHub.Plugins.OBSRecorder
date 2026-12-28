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
    private readonly List<(FormulaField When, SceneField Scene)> _rules = [];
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
        RecordField.Edited += (_, _) => Change(p => p.RecordWhen = RecordField.Formula);
        PausedField.Edited += (_, _) => Change(p => p.PausedWhen = PausedField.Formula);
        SceneBox.Edited += (_, _) => Change(p => p.Scene = SceneBox.Scene);
        PausedSceneBox.Edited += (_, _) => Change(p => p.PausedScene = PausedSceneBox.Scene);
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
        AddButtonEditors();
        ListProfiles(settings.Profiles.FirstOrDefault(p => p.Id == host()?.Profile?.Id) ?? settings.Profiles.FirstOrDefault());
    }

    /// <summary>The page is shown: asks OBS for its scenes, and the formulas for their answers.</summary>
    internal void Start()
    {
        _host()?.Worker.RefreshScenes();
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

        var (game, car) = host.Playing;
        InUseText.Text = string.IsNullOrEmpty(game)
            ? "SimHub has no game selected"
            : host.Profile is not { } used ? NameOf(game!) + ": no profile, nothing is recorded"
            : (used.Name == NameOf(game!) ? "" : NameOf(game!) + ": ") + used.Name + (host.IsPicked ? ", picked by you" : "");
        AutomaticButton.Visibility = host.IsPicked ? Visibility.Visible : Visibility.Collapsed;
        UseButton.IsEnabled = _profile is not null && !string.IsNullOrEmpty(game) && host.Profile?.Id != _profile.Id
            && (game != NoGame.Code || _profile.IsFor(game)); // else it would count for the next game only
        CarText.Text = string.IsNullOrEmpty(car) ? "" : "Now: " + car;

        var scenes = host.Worker.Status.Scenes;
        SceneBox.Offer(scenes);
        PausedSceneBox.Offer(scenes);
        var readout = host.Readout;
        RecordField.ShowAnswer(readout?.Record);
        PausedField.ShowAnswer(readout?.Paused);
        ClockText.Text = _profile is { Clock.Length: > 0 } && readout is not null ? $"Now: {readout.Clock ?? "no value"}" : "";
        for (var i = 0; i < _rules.Count; i++)
        {
            _rules[i].Scene.Offer(scenes);
            _rules[i].When.ShowAnswer(readout?.Rules.Count == _rules.Count ? readout.Rules[i] : null);
        }
    }

    /// <summary>A small button with SimHub's look.</summary>
    /// <param name="content">Its text.</param>
    /// <param name="hint">What it does.</param>
    /// <param name="click">Does it.</param>
    /// <returns>The button.</returns>
    private static SHButtonSecondary SmallButton(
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
            Margin = new Thickness(0, 0, 8, 0),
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
    private static ControlsEditor ButtonEditor(string action, string label) =>
        new() { ActionName = nameof(DDObsRecorderPlugin) + "." + action, FriendlyName = label };

    /// <summary>Adds the fields for the buttons that no profile owns. SimHub lists the same under Controls and events.</summary>
    private void AddButtonEditors()
    {
        ButtonsPlace.Children.Clear();
        ButtonsPlace.Children.Add(ButtonEditor("NextProfile", "Next profile for this game"));
        ButtonsPlace.Children.Add(ButtonEditor("PreviousProfile", "Previous profile for this game"));
        ButtonsPlace.Children.Add(ButtonEditor("AutomaticProfile", "Let the game choose"));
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
        CarField.Text = profile.Car;
        RecordField.Formula = profile.RecordWhen;
        PausedField.Formula = profile.PausedWhen;
        ClockField.Text = profile.Clock;
        SceneBox.Scene = profile.Scene;
        PausedSceneBox.Scene = profile.PausedScene;
        StayBox.SelectedIndex = profile.StaysAfterButton ? 0 : 1;
        ProfileButtonPlace.Content = ButtonEditor("UseProfile" + profile.Number, "Button for this profile");
        ShowGames(profile);
        ShowRules(profile);
        _filling = false;
        Refresh();
    }

    /// <summary>Shows the profile's games, each with a button to take it out, and a list to add one from.</summary>
    /// <param name="profile">The profile.</param>
    private void ShowGames(RecordingProfile profile)
    {
        GamesPlace.Children.Clear();
        foreach (var code in profile.Games.ToList())
        {
            var button = SmallButton(NameOf(code) + "  \u2715", "Take it out", () => Change(p =>
            {
                p.Games.Remove(code);
                ShowGames(p);
            }));
            button.Margin = new Thickness(0, 6, 8, 6);
            GamesPlace.Children.Add(button);
        }

        // SimHub's current game stands first: a new custom game may not be in the list yet.
        var current = _host()?.Playing.Game;
        var offered = _games.Where(g => !profile.IsFor(g.Code) && !g.Code.Equals(current, StringComparison.OrdinalIgnoreCase)).ToList();
        if (!string.IsNullOrEmpty(current) && !profile.IsFor(current))
        {
            offered.Insert(0, new GameOption(current!, NameOf(current!) + " (now)"));
        }

        var add = new ComboBox
        {
            Width = 200,
            Margin = new Thickness(0, 6, 0, 6),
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
        GamesPlace.Children.Add(add);
    }

    /// <summary>Shows the profile's other scenes, a formula and a scene each.</summary>
    /// <param name="profile">The profile.</param>
    private void ShowRules(RecordingProfile profile)
    {
        RulesPlace.Children.Clear();
        _rules.Clear();
        foreach (var rule in profile.SceneRules.ToList())
        {
            var when = new FormulaField { Formula = rule.When };
            var scene = new SceneField { EmptyNote = "Not used: choose a scene", Scene = rule.Scene };
            when.Edited += (_, _) => Change(_ => rule.When = when.Formula);
            scene.Edited += (_, _) => Change(_ => rule.Scene = scene.Scene);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 12) };
            row.Children.Add(SmallButton("\u2191", "Ask this one earlier", () => ChangeRules(rules =>
            {
                var at = rules.IndexOf(rule);
                rules.RemoveAt(at);
                rules.Insert(Math.Max(at - 1, 0), rule);
            })));
            row.Children.Add(SmallButton("\u2715", "Take it out", () => ChangeRules(rules => rules.Remove(rule))));
            row.Children.Add(scene);
            RulesPlace.Children.Add(when);
            RulesPlace.Children.Add(row);
            _rules.Add((when, scene));
        }
    }

    /// <summary>Changes which other scenes there are, or their order.</summary>
    /// <param name="edit">The change.</param>
    private void ChangeRules(Action<List<SceneRule>> edit) => Change(p =>
    {
        edit(p.SceneRules);
        ShowRules(p);
    });

    /// <summary>Adds another scene, at first without a formula and a name.</summary>
    /// <param name="sender">The button.</param>
    /// <param name="e">Not used.</param>
    private void AddRuleButton_Click(object sender, RoutedEventArgs e) => ChangeRules(rules => rules.Add(new SceneRule()));

    /// <summary>Takes the text fields' contents.</summary>
    private void TakeTexts()
    {
        if (_profile is not { } profile || _filling)
        {
            return;
        }

        var (name, car, clock) = (NameField.Text.Trim(), CarField.Text.Trim(), ClockField.Text.Trim().Trim('[', ']'));
        if ((name.Length == 0 || name == profile.Name) && car == profile.Car && clock == profile.Clock)
        {
            return;
        }

        var renamed = name.Length > 0 && name != profile.Name;
        Change(p => (p.Name, p.Car, p.Clock) = (renamed ? name : p.Name, car, clock));
        if (renamed)
        {
            ListProfiles(profile);
        }
    }

    /// <summary>Takes a text field when it is left.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">Not used.</param>
    private void Text_Commit(object sender, RoutedEventArgs e) => TakeTexts();

    /// <summary>Takes a text field on Enter.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">The key.</param>
    private void Text_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            TakeTexts();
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
