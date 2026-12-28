using System.Collections.Generic;
using System.Linq;
using DevDogs.ObsRecorder.Core.Hosting;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Updates;

namespace DevDogs.ObsRecorder.Core.Settings;

/// <summary>
/// What reading settings of an earlier version changed.
/// </summary>
public enum SettingsUpgrade
{
    /// <summary>Nothing.</summary>
    None,

    /// <summary>Those of 1.0.0 became a profile, and Watch only is on.</summary>
    Profile,

    /// <summary>Profiles of an earlier test build got conditions.</summary>
    Conditions,
}

/// <summary>
/// The user's settings, as SimHub stores them. Renaming a property loses what the user had set.
/// </summary>
public sealed class PluginSettings
{
    /// <summary>The form of the settings since profiles.</summary>
    private const int WithProfiles = 1;

    // IMPORTANT: no initializer. A file of 1.0.0 lacks this, and 0 is how it is known (PluginSettingsTests).
    /// <summary>Gets or sets the form these settings were last brought to.</summary>
    public int Form { get; set; }

    /// <summary>Gets or sets the profiles; of several for one game, the first counts.</summary>
    public List<RecordingProfile> Profiles { get; set; } = [];

    /// <summary>Gets or sets the highest profile number given so far: a deleted profile's button must not pick another one.</summary>
    public int LastProfileNumber { get; set; }

    /// <summary>Gets or sets the profiles that were picked, by game.</summary>
    public List<ProfilePick> Picks { get; set; } = [];

    /// <summary>Gets or sets the name or address of the PC that runs OBS.</summary>
    public string Host { get; set; } = "";

    /// <summary>Gets or sets the port of OBS's WebSocket server.</summary>
    public int Port { get; set; } = 4455;

    /// <summary>Gets or sets the password, encrypted for the Windows user. Never the password itself: SimHub keeps backups of this file.</summary>
    public string ProtectedPassword { get; set; } = "";

    /// <summary>Gets or sets the scene for driving, as 1.0.0 had it. Now in the profile; kept for a user who goes back to 1.0.0.</summary>
    public string DrivingScene { get; set; } = "TS-GamePlay";

    /// <summary>Gets or sets the scene for a paused game, as 1.0.0 had it; see <see cref="DrivingScene"/>.</summary>
    public string PausedScene { get; set; } = "TS-Paused";

    /// <summary>Gets or sets the scene for when there is nothing to record.</summary>
    public string StoppedScene { get; set; } = "Stopped";

    /// <summary>Gets or sets a value indicating whether the plugin is on. Off, it has no link to OBS and leaves it alone.</summary>
    public bool Enabled { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the plugin only logs what it would do.</summary>
    public bool WatchOnly { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether to record only while a program runs on this PC.</summary>
    public bool NeedsSender { get; set; }

    /// <summary>Gets or sets the process name of that program.</summary>
    public string SenderProcess { get; set; } = "obs64";

    /// <summary>Gets or sets a value indicating whether the page looks for updates when it opens.</summary>
    public bool CheckForUpdates { get; set; } = true;

    /// <summary>Gets or sets which releases are offered.</summary>
    public UpdateChannel UpdateChannel { get; set; }

    /// <summary>Gets or sets a value indicating whether the page's STATUS section is open.</summary>
    public bool StatusSectionExpanded { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the page's OBS section is open.</summary>
    public bool ObsSectionExpanded { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the page's PROFILES section is open.</summary>
    public bool ProfilesSectionExpanded { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the page's BUTTONS section is open.</summary>
    public bool ButtonsSectionExpanded { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the page's RECORDING section is open.</summary>
    public bool RecordingSectionExpanded { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the page's UPDATES section is open.</summary>
    public bool UpdatesSectionExpanded { get; set; } = true;

    /// <summary>Gets or sets the recording the plugin started, so it knows it again after a SimHub restart.</summary>
    public OwnRecording? Own { get; set; }

    /// <summary>Gets or sets the sound settings the plugin changed in OBS and has to put back, over a SimHub restart too.</summary>
    public List<ChangedSound> ChangedSounds { get; set; } = [];

    /// <summary>
    /// Brings settings as read, or new ones, to their present form. Those of 1.0.0, which knew the truck games only, become the
    /// profile for them with the same scenes, and Watch only is switched on once, so that the user can compare first. Profiles of
    /// 1.1.0's first test builds become ones with conditions that do the same.
    /// </summary>
    /// <returns>What had to be changed; the settings should be saved then.</returns>
    public SettingsUpgrade Upgrade()
    {
        Profiles = [.. (Profiles ?? []).Where(p => p is not null)];
        Picks = [.. (Picks ?? []).Where(p => p is { Game: not null, Profile: not null })];
        ChangedSounds = [.. (ChangedSounds ?? []).Where(c => c is { Source: not null })];
        var old = Profiles.Count(p => p.FillGaps()); // each of them, so not Any
        if (Form >= WithProfiles)
        {
            return old > 0 ? SettingsUpgrade.Conditions : SettingsUpgrade.None;
        }

        var trucks = ProfileTemplates.Trucks();
        trucks.Conditions.First(c => c.Pauses).With(ActionTypes.Scene, PausedScene);
        trucks.Conditions.Last().With(ActionTypes.Scene, DrivingScene);
        Add(trucks);
        WatchOnly = true;
        Form = WithProfiles;
        return SettingsUpgrade.Profile;
    }

    /// <summary>
    /// Adds a profile at the end, with an id and number of its own.
    /// </summary>
    /// <param name="template">What to start from: a template or another profile. It is not changed.</param>
    /// <returns>The new profile.</returns>
    public RecordingProfile Add(RecordingProfile template)
    {
        var profile = template.Copy();
        profile.Id = RecordingProfile.NewId();
        profile.Number = LastProfileNumber = Profiles.Select(p => p.Number).Append(LastProfileNumber).Max() + 1;
        profile.Name = FreeName(template.Name);
        Profiles.Add(profile);
        return profile;
    }

    /// <summary>
    /// Adds a profile from a template. One for the time without a game starts with the scene that is shown then until now, so that
    /// adding it changes nothing in OBS.
    /// </summary>
    /// <param name="template">The template. It is not changed.</param>
    /// <returns>The new profile.</returns>
    public RecordingProfile AddFromTemplate(RecordingProfile template)
    {
        var profile = Add(template);
        if (profile.IsFor(NoGame.Code))
        {
            profile.Conditions.Last().With(ActionTypes.Scene, StoppedScene);
        }

        return profile;
    }

    /// <summary>
    /// The settings the recorder needs.
    /// </summary>
    /// <param name="password">The password, decrypted.</param>
    /// <returns>A copy that later changes do not reach.</returns>
    public HostSettings ToHost(string password)
    {
        var profiles = Profiles.Select(p => p.Copy()).ToList();
        var scenes = new NameSet(profiles.SelectMany(p => p.SceneNames()).Append(StoppedScene));
        return new HostSettings(
            new RecorderOptions(new ObsEndpoint(Host.Trim(), Port, password), scenes, WatchOnly, Enabled, new NameSet(profiles.SelectMany(p => p.SoundNames()))),
            RequiredProcess(),
            profiles,
            StoppedScene);
    }

    /// <summary>
    /// The program that has to run for recording.
    /// </summary>
    /// <returns>Its process name without <c>.exe</c>, or <see langword="null"/> when none is needed.</returns>
    public string? RequiredProcess()
    {
        var name = SenderProcess.Trim();
        if (name.EndsWith(".exe", System.StringComparison.OrdinalIgnoreCase))
        {
            name = name.Substring(0, name.Length - 4);
        }

        return NeedsSender && name.Length > 0 ? name : null;
    }

    /// <summary>A name that no profile has yet.</summary>
    /// <param name="name">The wanted name.</param>
    /// <returns>The name, with a number when it is taken.</returns>
    private string FreeName(string name)
    {
        var free = name;
        for (var i = 2; Profiles.Any(p => p.Name == free); i++)
        {
            free = $"{name} {i}";
        }

        return free;
    }
}
