using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Controls;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// The list of a profile's conditions, the most important on top. Each change is applied at once.
/// </summary>
internal sealed class ConditionsPanel : StackPanel
{
    private readonly Action<Action> _change;
    private List<ProfileCondition> _conditions = [];
    private RecorderStatus? _obs;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConditionsPanel"/> class.
    /// </summary>
    /// <param name="change">Runs a change to the profile that is shown, saves it and puts it into effect.</param>
    public ConditionsPanel(Action<Action> change) => _change = change;

    /// <summary>
    /// Shows the conditions of a profile.
    /// </summary>
    /// <param name="conditions">The profile's own list.</param>
    public void Show(List<ProfileCondition> conditions)
    {
        _conditions = conditions;
        Children.Clear();
        for (var i = 0; i < conditions.Count; i++)
        {
            Children.Add(new ConditionCard(
                this,
                conditions[i],
                i + 1,
                i < conditions.Count - 2)); // the last one stays the last
        }

        Refresh(null, _obs);
    }

    /// <summary>
    /// Shows how the conditions stand right now.
    /// </summary>
    /// <param name="readouts">One for each; <see langword="null"/> or another number while they are not known.</param>
    /// <param name="obs">What OBS has; <see langword="null"/> before anything is known.</param>
    public void Refresh(IReadOnlyList<ConditionReadout>? readouts, RecorderStatus? obs)
    {
        _obs = obs;
        var cards = Children.OfType<ConditionCard>().ToList();
        for (var i = 0; i < cards.Count; i++)
        {
            cards[i].Refresh(readouts?.Count == cards.Count ? readouts[i] : null, obs);
        }
    }

    /// <summary>
    /// Adds a condition above the last one.
    /// </summary>
    public void Add() => Rebuild(() => _conditions.Insert(
        _conditions.Count - 1,
        new ProfileCondition { Name = "New condition" }.With(ActionTypes.Scene, "")));

    /// <summary>
    /// Changes something that the list need not be drawn again for.
    /// </summary>
    /// <param name="edit">The change.</param>
    public void Change(Action edit) => _change(edit);

    /// <summary>
    /// Changes something and draws the list again.
    /// </summary>
    /// <param name="edit">The change.</param>
    public void Rebuild(Action edit)
    {
        _change(edit);
        Show(_conditions);
    }

    /// <summary>
    /// Moves a condition up or down.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <param name="by">How many places down.</param>
    public void Move(ProfileCondition condition, int by) => Rebuild(() =>
    {
        var to = _conditions.IndexOf(condition) + by;
        if (_conditions.Remove(condition))
        {
            _conditions.Insert(Math.Min(Math.Max(to, 0), _conditions.Count - 1), condition);
        }
    });

    /// <summary>
    /// Takes a condition out.
    /// </summary>
    /// <param name="condition">The condition.</param>
    public void Remove(ProfileCondition condition) => Rebuild(() => _conditions.Remove(condition));
}
