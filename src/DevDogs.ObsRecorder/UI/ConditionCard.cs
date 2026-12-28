using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using SimHub.Plugins.Styles;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// One condition: a line with its name, its formula and whether it is active, and below it a line for each of its actions.
/// </summary>
internal sealed class ConditionCard : Border
{
    private static readonly IReadOnlyList<(string Value, string Text)> RecordingChoices =
    [
        (ActionTypes.Record, "Record"),
        (ActionTypes.Pause, "Pause"),
        (ActionTypes.DoNotRecord, "Do not record"),
    ];

    private static readonly IReadOnlyList<(string Value, string Text)> SoundChoices =
    [
        (ActionTypes.Mute, "Mute"),
        (ActionTypes.Unmute, "Unmute"),
    ];

    private readonly ConditionsPanel _list;
    private readonly ProfileCondition _condition;
    private readonly List<(ConditionAction Action, Ellipse Dot, ObsNameField? Name)> _actions = [];
    private readonly Ellipse _dot = Dot();
    private readonly TextBlock _status = new() { Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _statusPlace = new() { Orientation = Orientation.Horizontal, Width = 82, Margin = new Thickness(12, 0, 0, 0), Background = Brushes.Transparent };
    private readonly TextBlock _clockNow = new() { Margin = new Thickness(12, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, Opacity = 0.7 };

    /// <summary>
    /// Initializes a new instance of the <see cref="ConditionCard"/> class.
    /// </summary>
    /// <param name="list">The list it is in.</param>
    /// <param name="condition">The condition.</param>
    /// <param name="number">Its place in the list, from 1.</param>
    /// <param name="canGoDown">Whether there is one below that it can change places with.</param>
    public ConditionCard(
        ConditionsPanel list,
        ProfileCondition condition,
        int number,
        bool canGoDown)
    {
        _list = list;
        _condition = condition;
        BorderBrush = PageTable.Line;
        BorderThickness = new Thickness(1, number == 1 ? 1 : 0, 1, 1);
        var lines = new StackPanel();
        lines.Children.Add(new Border { Background = PageTable.HeaderFill, Child = Header(number, canGoDown) });
        Child = lines;
        if (condition.Folded)
        {
            return;
        }

        if (condition.Pauses || condition.StandsStill.Length > 0)
        {
            lines.Children.Add(ClockLine());
        }

        foreach (var action in condition.Actions)
        {
            lines.Children.Add(ActionLine(action));
        }
    }

    /// <summary>
    /// Shows how it stands.
    /// </summary>
    /// <param name="readout">How; <see langword="null"/> while it is not known.</param>
    /// <param name="obs">What OBS has; <see langword="null"/> before anything is known.</param>
    public void Refresh(ConditionReadout? readout, RecorderStatus? obs)
    {
        var isEmpty = !_condition.Always && _condition.When.IsEmpty && _condition.StandsStill.Length == 0;
        var problem = _condition.When.IsEmpty ? null : readout?.Answer.Problem;
        _status.Text = isEmpty ? "No formula" : readout is null ? "" : problem is not null ? "Problem" : readout.IsActive ? "Active" : "Inactive";
        Light(_dot, problem is not null, readout?.IsActive == true && !isEmpty, null);
        _statusPlace.ToolTip = problem
            ?? (_condition.Always || _condition.When.IsEmpty || readout is null ? null : "The formula says " + FormulaField.Say(readout.Answer));
        _clockNow.Text = readout is null || _condition.StandsStill.Length == 0 ? "" : $"Now: {readout.Clock ?? "no value"}";
        for (var i = 0; i < _actions.Count; i++)
        {
            var (action, dot, name) = _actions[i];
            name?.Offer(action.Type == ActionTypes.Scene ? obs?.Scenes : obs?.SoundSources);
            var isKnown = ActionTypes.All.Contains(action.Type);
            var isInEffect = readout?.InEffect.Count == _actions.Count && readout.InEffect[i];
            Light(dot, name?.IsMissing == true || !isKnown, isInEffect, !isKnown ? "This version of the plugin does not know this action"
                : name?.IsMissing == true ? name.MissingNote
                : !action.IsUsed() ? "Not used: not all is chosen yet"
                : isInEffect ? "In effect" : "Not in effect");
        }
    }

    /// <summary>Gets what stands before the decimals where the user lives.</summary>
    private static string Decimals => CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator;

    /// <summary>A dot that says how something stands.</summary>
    /// <returns>The dot.</returns>
    private static Ellipse Dot() => new() { Width = 9, Height = 9, VerticalAlignment = VerticalAlignment.Center, Fill = PageColors.Off };

    /// <summary>Gives a dot its colour and its words.</summary>
    /// <param name="dot">The dot.</param>
    /// <param name="isWrong">Whether something does not work.</param>
    /// <param name="isOn">Whether it is on.</param>
    /// <param name="words">What it says; <see langword="null"/> when a text beside it does.</param>
    private static void Light(
        Ellipse dot,
        bool isWrong,
        bool isOn,
        string? words)
    {
        dot.Fill = isWrong ? PageColors.Warning : isOn ? PageColors.Good : PageColors.Off;
        dot.ToolTip = words;
        AutomationProperties.SetName(dot, words ?? "");
    }

    /// <summary>A list to pick one from. It tells after it has closed: what follows may take it off the page.</summary>
    /// <param name="choices">What is in it.</param>
    /// <param name="selected">The one that is picked; another text for none.</param>
    /// <param name="width">Its width.</param>
    /// <param name="picked">Takes the new one.</param>
    /// <returns>The list.</returns>
    private static ComboBox Choice(
        IReadOnlyList<(string Value, string Text)> choices,
        string selected,
        double width,
        Action<string> picked)
    {
        var box = new ComboBox
        {
            Width = width,
            HorizontalAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            ItemsSource = choices.Select(c => c.Text).ToList(),
            SelectedIndex = choices.ToList().FindIndex(c => c.Value == selected),
        };
        var taken = box.SelectedIndex;
        void Take()
        {
            if (!box.IsDropDownOpen && box.SelectedIndex >= 0 && box.SelectedIndex != taken)
            {
                taken = box.SelectedIndex;
                picked(choices[taken].Value);
            }
        }

        box.SelectionChanged += (_, _) => Take();
        box.DropDownClosed += (_, _) => Take();
        return box;
    }

    /// <summary>A text field that is taken when it is left, and on Enter.</summary>
    /// <param name="text">What is in it.</param>
    /// <param name="width">Its width.</param>
    /// <param name="take">Takes the text and gives back what the field should show.</param>
    /// <returns>The field.</returns>
    private static TextBox Text(
        string text,
        double width,
        Func<string, string> take)
    {
        var field = new TextBox
        {
            Text = text,
            Width = width,
            Height = 28,
            Padding = new Thickness(4, 0, 4, 0),
            HorizontalContentAlignment = HorizontalAlignment.Left,
            VerticalAlignment = VerticalAlignment.Center,
            VerticalContentAlignment = VerticalAlignment.Center,
        };
        field.LostFocus += (_, _) => field.Text = take(field.Text.Trim());
        field.KeyDown += (_, e) =>
        {
            if (e.Key == Key.Enter)
            {
                field.Text = take(field.Text.Trim());
            }
        };
        return field;
    }

    /// <summary>Adds something to a grid's column.</summary>
    /// <param name="grid">The grid.</param>
    /// <param name="column">The column.</param>
    /// <param name="cell">What.</param>
    private static void Place(
        Grid grid,
        int column,
        UIElement cell)
    {
        Grid.SetColumn(cell, column);
        grid.Children.Add(cell);
    }

    /// <summary>A line of the card.</summary>
    /// <param name="left">How far it is indented.</param>
    /// <param name="columns">The columns' widths.</param>
    /// <returns>The line.</returns>
    private static Grid Line(double left, params GridLength[] columns)
    {
        var grid = new Grid { MinHeight = 32, Margin = new Thickness(left, 2, 8, 2) };
        foreach (var width in columns)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
        }

        return grid;
    }

    /// <summary>The first line: what it is called, when it is active and whether it is now, and the buttons.</summary>
    /// <param name="number">Its place in the list.</param>
    /// <param name="canGoDown">Whether it can go down.</param>
    /// <returns>The line.</returns>
    private Grid Header(int number, bool canGoDown)
    {
        var line = Line(4, GridLength.Auto, new GridLength(22), new GridLength(178), new GridLength(1, GridUnitType.Star), GridLength.Auto, GridLength.Auto);
        var fold = ProfilesPanel.SmallButton(
            _condition.Folded ? "\u25B8" : "\u25BE",
            _condition.Folded ? "Show its actions" : "Show it in one line",
            () => _list.Rebuild(() => _condition.Folded = !_condition.Folded));
        Place(line, 0, fold);
        Place(line, 1, new TextBlock { Text = _condition.Always ? "" : $"{number}", Opacity = 0.7, Margin = new Thickness(4, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        Place(line, 2, _condition.Always || _condition.Folded
            ? new TextBlock { Text = _condition.Name, ToolTip = _condition.Name, FontWeight = FontWeights.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }
            : NameField());
        Place(line, 3, _condition.Folded ? Note("\u2192 " + Summary()) : _condition.Always ? Note("When nothing above decides it") : WhenField());
        _statusPlace.Children.Add(_dot);
        _statusPlace.Children.Add(_status);
        Place(line, 4, _statusPlace);
        Place(line, 5, Buttons(number, canGoDown));
        return line;
    }

    /// <summary>A quiet text in the place of the formula.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The text on the page.</returns>
    private static TextBlock Note(string text) => new()
    {
        Text = text,
        ToolTip = text,
        Opacity = 0.7,
        TextTrimming = TextTrimming.CharacterEllipsis,
        VerticalAlignment = VerticalAlignment.Center,
    };

    /// <summary>The field for its name.</summary>
    /// <returns>The field.</returns>
    private TextBox NameField() => Text(_condition.Name, 170, name =>
    {
        if (name.Length > 0 && name != _condition.Name)
        {
            _list.Change(() => _condition.Name = name);
        }

        return _condition.Name;
    });

    /// <summary>The fields for its formula and for how long that counts.</summary>
    /// <returns>The fields.</returns>
    private DockPanel WhenField()
    {
        var formula = new FormulaField { Formula = _condition.When, VerticalAlignment = VerticalAlignment.Center };
        formula.Edited += (_, _) => _list.Change(() => _condition.When = formula.Formula);
        var seconds = Text(SecondsText(), 44, TakeSeconds);
        seconds.Margin = new Thickness(6, 0, 6, 0);
        var place = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(10, 0, 0, 0),
            ToolTip = "Active for so many seconds each time the formula begins to say yes. Empty: for as long as it says yes.",
        };
        place.Children.Add(new TextBlock { Text = "for", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center });
        place.Children.Add(seconds);
        place.Children.Add(new TextBlock { Text = "s", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center });
        DockPanel.SetDock(place, Dock.Right);
        var both = new DockPanel();
        both.Children.Add(place);
        both.Children.Add(formula);
        return both;
    }

    /// <summary>The seconds as the field shows them.</summary>
    /// <returns>The number, or nothing for as long as the formula says yes.</returns>
    private string SecondsText() => _condition.Seconds > 0 ? _condition.Seconds.ToString("0.###", CultureInfo.CurrentCulture) : "";

    /// <summary>Takes the seconds. What is no number is not taken.</summary>
    /// <param name="text">The text.</param>
    /// <returns>What the field should show.</returns>
    private string TakeSeconds(string text)
    {
        var isNumber = double.TryParse(text.Replace(',', '.'), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var seconds);
        if ((isNumber || text.Length == 0) && seconds != _condition.Seconds)
        {
            _list.Change(() => _condition.Seconds = seconds);
        }

        return SecondsText();
    }

    /// <summary>The buttons at the end of the first line. One that does not fit keeps its place, so the lines stand straight.</summary>
    /// <param name="number">Its place in the list.</param>
    /// <param name="canGoDown">Whether it can go down.</param>
    /// <returns>The buttons.</returns>
    private StackPanel Buttons(int number, bool canGoDown)
    {
        var add = ProfilesPanel.SmallButton(
            "+ Action",
            "Add an action",
            () => _list.Rebuild(() => _condition.Actions.Add(new ConditionAction { Type = ActionTypes.All.First(IsFree) })));
        add.Visibility = _condition.Folded ? Visibility.Hidden : Visibility.Visible;
        var up = ProfilesPanel.SmallButton("\u2191", "More important", () => _list.Move(_condition, -1));
        var down = ProfilesPanel.SmallButton("\u2193", "Less important", () => _list.Move(_condition, 1));
        up.IsEnabled = number > 1;
        down.IsEnabled = canGoDown;
        var delete = DeleteButton();
        up.Visibility = down.Visibility = delete.Visibility = _condition.Always ? Visibility.Hidden : Visibility.Visible;
        var buttons = new StackPanel { Orientation = Orientation.Horizontal };
        buttons.Children.Add(add);
        buttons.Children.Add(up);
        buttons.Children.Add(down);
        buttons.Children.Add(delete);
        return buttons;
    }

    /// <summary>Whether the condition can have one more action of a kind.</summary>
    /// <param name="type">The kind.</param>
    /// <returns><see langword="true"/> when it can.</returns>
    private bool IsFree(string type) => ActionTypes.HasSource(type) || _condition.Actions.All(a => a.Type != type);

    /// <summary>The button that deletes the condition at the second click: there is no way back.</summary>
    /// <returns>The button.</returns>
    private SHButtonSecondary DeleteButton()
    {
        SHButtonSecondary? button = null;
        button = ProfilesPanel.TakeOutButton("Delete this condition", () =>
        {
            if (button!.Content is "Delete?") // set before anyone can click it
            {
                _list.Remove(_condition);
            }
            else
            {
                button.Content = "Delete?";
            }
        });
        button.LostFocus += (_, _) => button.Content = "\u2715";
        return button;
    }

    /// <summary>The line for what else makes a pause: a value that stands still.</summary>
    /// <returns>The line.</returns>
    private Grid ClockLine()
    {
        var line = Line(54, new GridLength(190), new GridLength(1, GridUnitType.Star));
        line.ToolTip = "A SimHub property with a number that moves while the game goes on, for example its clock. Empty: only the formula counts.";
        Place(line, 0, new TextBlock { Text = "or while this stands still", Opacity = 0.7, VerticalAlignment = VerticalAlignment.Center });
        var place = new StackPanel { Orientation = Orientation.Horizontal };
        place.Children.Add(Text(_condition.StandsStill, 360, text =>
        {
            var name = text.Trim('[', ']');
            if (name != _condition.StandsStill)
            {
                _list.Change(() => _condition.StandsStill = name);
            }

            return name;
        }));
        place.Children.Add(_clockNow);
        Place(line, 1, place);
        return line;
    }

    /// <summary>The line of an action: whether it is in effect, its kind and what it says.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The line.</returns>
    private Grid ActionLine(ConditionAction action)
    {
        var line = Line(32, new GridLength(22), new GridLength(190), new GridLength(1, GridUnitType.Star), GridLength.Auto);
        var dot = Dot();
        dot.HorizontalAlignment = HorizontalAlignment.Left;
        Place(line, 0, dot);
        ObsNameField? name = null;
        if (ActionTypes.All.Contains(action.Type))
        {
            var kinds = ActionTypes.All.Where(type => type == action.Type || IsFree(type)).Select(type => (type, type)).ToList();
            Place(line, 1, Choice(
                kinds,
                action.Type,
                170,
                type => _list.Rebuild(() => (action.Type, action.Target, action.Value) = (type, "", ""))));
        }
        else
        {
            Place(line, 1, Note(action.Type));
        }

        if (action.Type == ActionTypes.Scene)
        {
            name = new ObsNameField { EmptyNote = "Empty: not used", Value = action.Value };
            name.Edited += (_, _) => _list.Change(() => action.Value = name.Value);
            Place(line, 2, name);
        }
        else if (action.Type == ActionTypes.Recording)
        {
            Place(line, 2, Choice(
                RecordingChoices,
                action.Value,
                200,
                value => _list.Rebuild(() => action.Value = value))); // a pause has a line more
        }
        else if (ActionTypes.HasSource(action.Type))
        {
            name = new ObsNameField
            {
                EmptyNote = "Choose a sound source of OBS",
                MissingNote = "OBS has no sound source of that name",
                Value = action.Target,
                Beside = action.Type == ActionTypes.Sound ? MuteChoice(action) : VolumeField(action),
            };
            name.Edited += (_, _) => _list.Change(() => action.Target = name.Value);
            Place(line, 2, name);
        }
        else
        {
            Place(line, 2, Note($"{action.Target} {action.Value}".Trim()));
        }

        Place(line, 3, ProfilesPanel.TakeOutButton("Take this action out", () => _list.Rebuild(() => _condition.Actions.Remove(action))));
        _actions.Add((action, dot, name));
        return new Grid { Children = { new Border { BorderBrush = PageTable.Line, BorderThickness = new Thickness(0, 1, 0, 0) }, line } };
    }

    /// <summary>The list for whether a sound source is muted.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The list.</returns>
    private ComboBox MuteChoice(ConditionAction action)
    {
        var box = Choice(SoundChoices, action.Value, 100, value => _list.Change(() => action.Value = value));
        box.Margin = new Thickness(8, 0, 0, 0);
        return box;
    }

    /// <summary>The field for how loud a sound source is. What OBS would not take is not taken.</summary>
    /// <param name="action">The action.</param>
    /// <returns>The field.</returns>
    private StackPanel VolumeField(ConditionAction action)
    {
        var place = new StackPanel
        {
            Orientation = Orientation.Horizontal,
            Margin = new Thickness(8, 0, 0, 0),
            ToolTip = "As in OBS's mixer: 0 dB is as loud as the source is, -20 dB is quiet, -100 dB is silent. The loudest is 26 dB.",
        };
        place.Children.Add(Text(action.Value.Replace(".", Decimals), 60, text =>
        {
            var value = text.Replace(',', '.');
            if (value != action.Value && (value.Length == 0 || new ConditionAction { Type = action.Type, Target = "any", Value = value }.IsUsed()))
            {
                _list.Change(() => action.Value = value);
            }

            return action.Value.Replace(".", Decimals);
        }));
        place.Children.Add(new TextBlock { Text = "dB", Opacity = 0.7, Margin = new Thickness(6, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center });
        return place;
    }

    /// <summary>What it does, for the folded line.</summary>
    /// <returns>Its actions in words.</returns>
    private string Summary()
    {
        var says = _condition.Actions
            .Where(a => a.Value.Length > 0)
            .Select(a => a.Type == ActionTypes.Recording
                ? RecordingChoices.FirstOrDefault(c => c.Value == a.Value).Text ?? a.Value
                : a.ToSound()?.ToString() ?? $"{a.Target} {a.Value}".Trim())
            .ToList();
        return says.Count == 0 ? "nothing yet" : string.Join(", ", says);
    }
}
