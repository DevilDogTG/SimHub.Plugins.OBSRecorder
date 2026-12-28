using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// Another scene than the usual one, for as long as a formula says yes.
/// </summary>
public sealed class SceneRule
{
    /// <summary>Gets or sets when the scene is shown.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)] // else Json.NET fills the shared Formula.None
    public Formula When { get; set; } = Formula.None;

    /// <summary>Gets or sets the scene. Without one the rule is not used, so a template can bring an example.</summary>
    public string Scene { get; set; } = "";

    /// <summary>
    /// Whether the rule is complete.
    /// </summary>
    /// <returns><see langword="true"/> when it has a formula and a scene.</returns>
    public bool IsUsed() => !When.IsEmpty && Scene.Trim().Length > 0;
}

/// <summary>
/// What to record in a game and which scenes to show, as the user set it up (docs/adr/ADR-0005). SimHub stores it, so
/// renaming a property loses what the user had set.
/// </summary>
public sealed class RecordingProfile
{
    /// <summary>Gets or sets what tells it from the others; it never changes.</summary>
    public string Id { get; set; } = "";

    /// <summary>Gets or sets the number in its button's name, <c>UseProfile3</c>; it never changes and is never given again.</summary>
    public int Number { get; set; }

    /// <summary>Gets or sets the name.</summary>
    public string Name { get; set; } = "";

    /// <summary>Gets or sets SimHub's codes of the games it is for, and <see cref="NoGame.Code"/>. Without one only a button picks it.</summary>
    public List<string> Games { get; set; } = [];

    /// <summary>Gets or sets SimHub's id of the only car it is for; empty for every car.</summary>
    public string Car { get; set; } = "";

    /// <summary>Gets or sets when to record. One file runs for as long as this says yes.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)] // else Json.NET fills the shared Formula.None
    public Formula RecordWhen { get; set; } = Formula.None;

    /// <summary>Gets or sets when the game is paused.</summary>
    [JsonProperty(ObjectCreationHandling = ObjectCreationHandling.Replace)] // else Json.NET fills the shared Formula.None
    public Formula PausedWhen { get; set; } = Formula.None;

    /// <summary>Gets or sets a SimHub property that moves while the game goes on: while it stands still the game is paused. May be empty.</summary>
    public string Clock { get; set; } = "";

    /// <summary>Gets or sets the usual scene. Without one OBS's scene is left as it is, here and below.</summary>
    public string Scene { get; set; } = "";

    /// <summary>Gets or sets the scene while the game is paused.</summary>
    public string PausedScene { get; set; } = "";

    /// <summary>Gets or sets other scenes than the usual one; the first that says yes is shown.</summary>
    public List<SceneRule> SceneRules { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether it stays in use for the game after a button picked it; when not, only until the game closes.</summary>
    public bool StaysAfterButton { get; set; } = true;

    /// <summary>
    /// Whether it is for a game.
    /// </summary>
    /// <param name="game">SimHub's code of the game.</param>
    /// <returns><see langword="true"/> when it is.</returns>
    public bool IsFor(string? game) => Games.Contains(game ?? "", StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// A copy that shares nothing with this one, id and number included.
    /// </summary>
    /// <returns>The copy.</returns>
    public RecordingProfile Copy()
    {
        var copy = (RecordingProfile)MemberwiseClone();
        copy.Games = [.. Games];
        copy.SceneRules = [.. SceneRules.Select(r => new SceneRule { When = r.When, Scene = r.Scene })];
        return copy;
    }

    /// <summary>
    /// The scenes it can ask for.
    /// </summary>
    /// <returns>Their names as entered.</returns>
    public IEnumerable<string> SceneNames() =>
        new[] { Scene, PausedScene }.Concat(SceneRules.Where(r => r.IsUsed()).Select(r => r.Scene));

    /// <summary>Fills in what a file edited by hand may lack.</summary>
    internal void FillGaps()
    {
        Id = string.IsNullOrEmpty(Id) ? NewId() : Id;
        Name ??= "";
        Car ??= "";
        Clock ??= "";
        Scene ??= "";
        PausedScene ??= "";
        Games = [.. (Games ?? []).Where(g => !string.IsNullOrWhiteSpace(g))];
        RecordWhen = Filled(RecordWhen);
        PausedWhen = Filled(PausedWhen);
        SceneRules = [.. (SceneRules ?? []).Where(r => r is not null).Select(r => new SceneRule { When = Filled(r.When), Scene = r.Scene ?? "" })];
    }

    /// <summary>An id that no other profile has.</summary>
    /// <returns>The id.</returns>
    internal static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>A formula that has a text.</summary>
    /// <param name="formula">The formula as read.</param>
    /// <returns>The formula, or the one that says nothing.</returns>
    private static Formula Filled(Formula? formula) => formula?.Text is null ? Formula.None : formula;
}
