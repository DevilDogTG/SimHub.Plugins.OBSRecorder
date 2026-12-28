using System;
using System.Collections.Generic;
using System.Linq;
using Newtonsoft.Json;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// What to record in a game and which scenes to show, as the user set it up (docs/adr/ADR-0005, ADR-0006). SimHub stores it, so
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

    /// <summary>
    /// Gets or sets its conditions, the most important first. The last one, <see cref="ProfileCondition.Always"/>, is for what no
    /// other decides.
    /// </summary>
    public List<ProfileCondition> Conditions { get; set; } = [];

    /// <summary>Gets or sets a value indicating whether it stays in use for the game after a button picked it; when not, only until the game closes.</summary>
    public bool StaysAfterButton { get; set; } = true;

    /// <summary>Gets or sets what 1.1.0-dev.1 to dev.4 saved instead of conditions. Read, and never written again.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal Formula? RecordWhen { get; set; }

    /// <summary>Gets or sets when the game was paused; see <see cref="RecordWhen"/>.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal Formula? PausedWhen { get; set; }

    /// <summary>Gets or sets the property that stood still while the game was paused; see <see cref="RecordWhen"/>.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal string? Clock { get; set; }

    /// <summary>Gets or sets the usual scene; see <see cref="RecordWhen"/>.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal string? Scene { get; set; }

    /// <summary>Gets or sets the scene while the game was paused; see <see cref="RecordWhen"/>.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal string? PausedScene { get; set; }

    /// <summary>Gets or sets the additional scenes; see <see cref="RecordWhen"/>.</summary>
    [JsonProperty(NullValueHandling = NullValueHandling.Ignore)]
    internal List<OldSceneRule>? SceneRules { get; set; }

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
        copy.Conditions = [.. Conditions.Select(c => c.Copy())];
        return copy;
    }

    /// <summary>
    /// The scenes it can ask for.
    /// </summary>
    /// <returns>Their names as entered.</returns>
    public IEnumerable<string> SceneNames() =>
        Conditions.Where(c => c.IsUsed()).Select(c => c.Says(ActionTypes.Scene)).Where(s => s is not null).Select(s => s!);

    /// <summary>
    /// The sound sources it can ask for.
    /// </summary>
    /// <returns>Their names as entered.</returns>
    public IEnumerable<string> SoundNames() =>
        Conditions.Where(c => c.IsUsed()).SelectMany(c => c.Actions).Select(a => a.ToSound()?.Source).OfType<string>();

    /// <summary>
    /// Fills in what a file edited by hand may lack, and turns what an earlier test build saved into conditions.
    /// </summary>
    /// <returns><see langword="true"/> when there was something to turn.</returns>
    internal bool FillGaps()
    {
        Id = string.IsNullOrEmpty(Id) ? NewId() : Id;
        Name ??= "";
        Games = [.. (Games ?? []).Where(g => !string.IsNullOrWhiteSpace(g))];
        var isOld = RecordWhen is not null || PausedWhen is not null || SceneRules is not null || Clock is not null || Scene is not null || PausedScene is not null;
        Conditions = [.. (Conditions ?? []).Where(c => c is not null)];
        if (isOld && Conditions.Count == 0)
        {
            Conditions = FromOldFields();
        }

        (RecordWhen, PausedWhen, Clock, Scene, PausedScene, SceneRules) = (null, null, null, null, null, null);
        Conditions.ForEach(c => c.FillGaps());
        var last = Conditions.FirstOrDefault(c => c.Always) ?? ProfileTemplates.Otherwise();
        Conditions.RemoveAll(c => c.Always);
        Conditions.Add(last);
        return isOld;
    }

    /// <summary>An id that no other profile has.</summary>
    /// <returns>The id.</returns>
    internal static string NewId() => Guid.NewGuid().ToString("N");

    /// <summary>
    /// The conditions that do what the fields of the earlier test builds did: a pause came before the additional scenes, those
    /// before the usual one.
    /// </summary>
    /// <returns>The conditions.</returns>
    private List<ProfileCondition> FromOldFields()
    {
        var conditions = new List<ProfileCondition>();
        var (paused, record, clock) = (Formula.Filled(PausedWhen), Formula.Filled(RecordWhen), Clock?.Trim() ?? "");
        if (!paused.IsEmpty || clock.Length > 0)
        {
            conditions.Add(new ProfileCondition { Name = NameOf(paused, "Paused"), When = paused, StandsStill = clock }
                .With(ActionTypes.Recording, ActionTypes.Pause)
                .With(ActionTypes.Scene, PausedScene ?? ""));
        }

        foreach (var rule in (SceneRules ?? []).Where(r => r is not null))
        {
            var (when, scene) = (Formula.Filled(rule.When), rule.Scene?.Trim() ?? "");
            conditions.Add(new ProfileCondition { Name = NameOf(when, scene.Length > 0 ? scene : "Another scene"), When = when }
                .With(ActionTypes.Scene, scene));
        }

        if (!record.IsEmpty)
        {
            conditions.Add(new ProfileCondition { Name = NameOf(record, "To be recorded"), When = record }
                .With(ActionTypes.Recording, ActionTypes.Record));
        }

        conditions.Add(ProfileTemplates.Otherwise().With(ActionTypes.Scene, Scene ?? ""));
        return conditions;
    }

    /// <summary>The name a template gives a condition with this formula.</summary>
    /// <param name="formula">The formula.</param>
    /// <param name="other">The name when no template has it.</param>
    /// <returns>The name.</returns>
    private static string NameOf(Formula formula, string other) => formula.IsEmpty
        ? other
        : ProfileTemplates.All.SelectMany(t => t.Conditions).FirstOrDefault(c => c.When == formula)?.Name ?? other;

    /// <summary>
    /// An additional scene of the earlier test builds.
    /// </summary>
    internal sealed class OldSceneRule
    {
        /// <summary>Gets or sets when it was shown.</summary>
        public Formula? When { get; set; }

        /// <summary>Gets or sets the scene.</summary>
        public string? Scene { get; set; }
    }
}
