using System;
using System.Collections.Generic;
using System.Linq;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// The conditions of a profile, asked again and again, and what they say together: of several that are active the first that says
/// something about the recording, or the scene, decides it. Not thread-safe; one caller updates it.
/// </summary>
public sealed class ConditionList
{
    private readonly List<(ProfileCondition Condition, ConditionState State)> _all = [];
    private DateTime? _goesOnSince;

    /// <summary>Gets a value indicating whether to record, paused or not.</summary>
    public bool Records { get; private set; }

    /// <summary>Gets a value indicating whether a recording should be paused.</summary>
    public bool IsPaused { get; private set; }

    /// <summary>Gets a value indicating whether that is so only because what paused it has ended just now.</summary>
    public bool GoesOnSoon { get; private set; }

    /// <summary>Gets a value indicating whether a clock that stands still pauses the recording.</summary>
    public bool HasClock => _all.Any(c => c.Condition.Pauses && c.Condition.StandsStill.Trim().Length > 0);

    /// <summary>Gets a value indicating whether such a clock moved at the last look.</summary>
    public bool ClockMoved => _all.Any(c => c.Condition.Pauses && c.State.ClockMoved);

    /// <summary>
    /// Takes the conditions of a profile. Those that were there before keep how they stand.
    /// </summary>
    /// <param name="conditions">The conditions.</param>
    /// <param name="takesOver">Whether a game goes on in which another profile was in use, or the same one before a change.</param>
    /// <param name="records">Whether that one recorded.</param>
    /// <param name="now">The current time.</param>
    public void Use(
        IEnumerable<ProfileCondition> conditions,
        bool takesOver,
        bool records,
        DateTime now)
    {
        var clockMovedAt = takesOver && !IsPaused ? now : (DateTime?)null;
        var before = _all.Select(c => c.State).ToList();
        var left = before.ToList();
        _all.Clear();
        foreach (var condition in conditions)
        {
            var state = left.FirstOrDefault(s => s.IsOf(condition));
            if (state is not null)
            {
                left.Remove(state);
            }
            else
            {
                state = new ConditionState(
                    condition,
                    before,
                    _goesOnSince,
                    clockMovedAt);
                if (takesOver && state.IsNewFormula && condition.Says(ActionTypes.Recording) == ActionTypes.Record)
                {
                    state.StartFrom(records, now);
                }
            }

            _all.Add((condition, state));
        }
    }

    /// <summary>
    /// Takes one look.
    /// </summary>
    /// <param name="formulas">SimHub's formula engine.</param>
    /// <param name="now">The time of the look.</param>
    public void Look(IFormulas formulas, DateTime now)
    {
        foreach (var (_, state) in _all)
        {
            state.Look(formulas, now);
        }

        var pausing = _all.Where(IsActive).TakeWhile(c => Recording(c) is null or ActionTypes.Pause).Where(c => c.Condition.Pauses).ToList();
        IsPaused = pausing.Count > 0;
        GoesOnSoon = IsPaused && pausing.All(c => !c.State.Holds);
        _goesOnSince = IsPaused && !GoesOnSoon ? null : _goesOnSince ?? now;
        Records = Decides(c => Recording(c) is ActionTypes.Record or ActionTypes.DoNotRecord) is { } decides
            && decides.Says(ActionTypes.Recording) == ActionTypes.Record;
    }

    /// <summary>
    /// The scene to show.
    /// </summary>
    /// <param name="known">
    /// Whether it is known what the game does. While it is not, a condition that says no may only not know yet: OBS then keeps its
    /// scene, but for a pause.
    /// </param>
    /// <returns>The scene, or <see langword="null"/> to leave it.</returns>
    public string? Scene(bool known)
    {
        var decides = Decides(c => c.Condition.Says(ActionTypes.Scene) is not null);
        var others = _all.Any(c => c.Condition is { Always: false, Pauses: false } used && used.IsUsed() && used.Says(ActionTypes.Scene) is not null);
        return !known && others && decides?.Pauses != true ? null : decides?.Says(ActionTypes.Scene);
    }

    /// <summary>
    /// How the sound should be: for each source what the first active condition with an action for it says.
    /// </summary>
    /// <returns>The settings.</returns>
    public SoundSet Sounds() => new(SoundActions().Select(a => a.Setting));

    /// <summary>
    /// Finds the first condition whose formula has no answer.
    /// </summary>
    /// <returns>Its name and why, or <see langword="null"/>.</returns>
    public string? FindProblem() => _all
        .Where(c => c.State.Problem is not null && c.Condition.IsUsed())
        .Select(c => $"condition {c.Condition.Name}: {c.State.Problem}")
        .FirstOrDefault();

    /// <summary>
    /// How each condition stands, for the page.
    /// </summary>
    /// <param name="formulas">SimHub's formula engine.</param>
    /// <returns>One for each, in their order.</returns>
    public IReadOnlyList<ConditionReadout> Read(IFormulas formulas)
    {
        var scene = Decides(c => c.Condition.Says(ActionTypes.Scene) is not null);
        var recording = Decides(c => Recording(c) is { } says && (says != ActionTypes.Pause || Records));
        var inEffect = new HashSet<ConditionAction?>(SoundActions().GroupBy(a => (a.Setting.Kind, a.Setting.Source)).Select(g => g.First().Action))
        {
            scene?.Actions.First(a => a.Type == ActionTypes.Scene && a.IsUsed()),
            recording?.Actions.First(a => a.Type == ActionTypes.Recording && a.IsUsed()),
        };
        return _all.Select(c => new ConditionReadout(
            c.Condition.Always ? new FormulaAnswer(true, null, null) : FormulaAnswer.Ask(c.Condition.When, formulas),
            c.State.Clock,
            IsActive(c),
            c.Condition.Actions.Select(inEffect.Contains).ToList())).ToList();
    }

    /// <summary>Whether a condition is active. What pauses ends an instant later: menus and loading let the game run for a moment.</summary>
    /// <param name="item">The condition and how it stands.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    private static bool IsActive((ProfileCondition Condition, ConditionState State) item) =>
        item.Condition.Pauses ? item.State.HoldsOrJustDid : item.State.Holds;

    /// <summary>What a condition says about the recording.</summary>
    /// <param name="item">The condition and how it stands.</param>
    /// <returns>The value, or <see langword="null"/>.</returns>
    private static string? Recording((ProfileCondition Condition, ConditionState State) item) => item.Condition.Says(ActionTypes.Recording);

    /// <summary>What the active conditions want for the sound, the most important first.</summary>
    /// <returns>The actions and what they set.</returns>
    private IEnumerable<(ConditionAction Action, SoundSetting Setting)> SoundActions() => _all
        .Where(IsActive)
        .SelectMany(c => c.Condition.Actions)
        .Select(a => (Action: a, Setting: a.ToSound()))
        .Where(a => a.Setting is not null)
        .Select(a => (a.Action, a.Setting!)); // checked in the line above

    /// <summary>The first active condition of some.</summary>
    /// <param name="some">Which ones.</param>
    /// <returns>The condition, or <see langword="null"/>.</returns>
    private ProfileCondition? Decides(Func<(ProfileCondition Condition, ConditionState State), bool> some) =>
        _all.Where(IsActive).Where(some).Select(c => c.Condition).FirstOrDefault();
}
