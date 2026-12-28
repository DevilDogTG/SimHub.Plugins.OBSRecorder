using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// The kinds of action and what they can say, as the settings store them. A kind that this version does not know stays in the
/// settings and does nothing.
/// </summary>
public static class ActionTypes
{
    /// <summary>What the recording does: <see cref="Record"/>, <see cref="Pause"/> or <see cref="DoNotRecord"/>.</summary>
    public const string Recording = "Recording";

    /// <summary>Which scene is shown; the value is its name.</summary>
    public const string Scene = "Scene";

    /// <summary>One file runs for as long as this counts.</summary>
    public const string Record = "Record";

    /// <summary>The recording pauses, if a condition further down wants one.</summary>
    public const string Pause = "Pause";

    /// <summary>Nothing is recorded, whatever the conditions further down say.</summary>
    public const string DoNotRecord = "DoNotRecord";

    /// <summary>Gets the kinds of action that this version knows, in the order the page offers them.</summary>
    public static IReadOnlyList<string> All { get; } = [Recording, Scene];
}

/// <summary>
/// One thing that OBS should do or be while a condition is active.
/// </summary>
public sealed class ConditionAction
{
    /// <summary>Gets or sets the kind, one of <see cref="ActionTypes"/>.</summary>
    public string Type { get; set; } = "";

    /// <summary>Gets or sets what it is about, for a kind that needs that; the present ones do not.</summary>
    public string Target { get; set; } = "";

    /// <summary>Gets or sets what it says. Without a value it is not used, so a template can bring an example.</summary>
    public string Value { get; set; } = "";
}

/// <summary>
/// A condition and what OBS should do while it is active (docs/adr/ADR-0006).
/// </summary>
public sealed class ProfileCondition
{
    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Gets or sets the formula that makes it active.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)] // else Json.NET fills the shared Formula.None
    public Formula When { get; set; } = Formula.None;

    /// <summary>
    /// Gets or sets a SimHub property that moves while the game goes on: while it stands still the condition is active too, which
    /// also covers a game that is loading. May be empty.
    /// </summary>
    public string StandsStill { get; set; } = "";

    /// <summary>Gets or sets for how many seconds it is active each time the formula begins to say yes; 0 for as long as it does.</summary>
    public double Seconds { get; set; }

    /// <summary>Gets or sets a value indicating whether it is always active: the last one, for what no other decides.</summary>
    public bool Always { get; set; }

    /// <summary>Gets or sets a value indicating whether the page shows it in one line.</summary>
    public bool Folded { get; set; }

    /// <summary>Gets or sets its actions, one of a kind.</summary>
    public List<ConditionAction> Actions { get; set; } = [];

    /// <summary>Gets a value indicating whether it pauses the recording.</summary>
    [JsonIgnore]
    public bool Pauses => Says(ActionTypes.Recording) == ActionTypes.Pause;

    /// <summary>
    /// What its action of a kind says.
    /// </summary>
    /// <param name="type">The kind.</param>
    /// <returns>The value; <see langword="null"/> without such an action, or while nothing was chosen for it.</returns>
    public string? Says(string type) =>
        Actions.Where(a => a.Type == type).Select(a => a.Value.Trim()).FirstOrDefault(v => v.Length > 0);

    /// <summary>
    /// Whether it can do anything.
    /// </summary>
    /// <returns><see langword="true"/> when it can become active and has an action with a value.</returns>
    public bool IsUsed() =>
        (Always || !When.IsEmpty || StandsStill.Trim().Length > 0) && ActionTypes.All.Any(type => Says(type) is not null);

    /// <summary>
    /// A copy that shares nothing with this one.
    /// </summary>
    /// <returns>The copy.</returns>
    public ProfileCondition Copy()
    {
        var copy = (ProfileCondition)MemberwiseClone();
        copy.Actions = [.. Actions.Select(a => new ConditionAction { Type = a.Type, Target = a.Target, Value = a.Value })];
        return copy;
    }

    /// <summary>
    /// Sets what an action says, and adds the action when there is none.
    /// </summary>
    /// <param name="type">The kind of action.</param>
    /// <param name="value">What it says.</param>
    /// <returns>This condition.</returns>
    public ProfileCondition With(string type, string value)
    {
        if (Actions.FirstOrDefault(a => a.Type == type) is { } action)
        {
            action.Value = value;
        }
        else
        {
            Actions.Add(new ConditionAction { Type = type, Value = value });
        }

        return this;
    }

    /// <summary>Fills in what a file edited by hand may lack.</summary>
    internal void FillGaps()
    {
        Name ??= "";
        When = Formula.Filled(When);
        StandsStill ??= "";
        Seconds = Seconds > 0 ? Seconds : 0;
        Actions = [.. (Actions ?? []).Where(a => a is not null)];
        foreach (var action in Actions)
        {
            (action.Type, action.Target, action.Value) = (action.Type ?? "", action.Target ?? "", action.Value ?? "");
        }
    }
}
