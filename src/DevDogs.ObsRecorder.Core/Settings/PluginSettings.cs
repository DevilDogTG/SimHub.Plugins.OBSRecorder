using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Updates;

namespace DevDogs.ObsRecorder.Core.Settings;

/// <summary>
/// The user's settings, as SimHub stores them. Renaming a property loses what the user had set.
/// </summary>
public sealed class PluginSettings
{
    /// <summary>Gets or sets the name or address of the PC that runs OBS.</summary>
    public string Host { get; set; } = "";

    /// <summary>Gets or sets the port of OBS's WebSocket server.</summary>
    public int Port { get; set; } = 4455;

    /// <summary>Gets or sets the password, encrypted for the Windows user. Never the password itself: SimHub keeps backups of this file.</summary>
    public string ProtectedPassword { get; set; } = "";

    /// <summary>Gets or sets the scene for driving.</summary>
    public string DrivingScene { get; set; } = "TS-GamePlay";

    /// <summary>Gets or sets the scene for a paused game.</summary>
    public string PausedScene { get; set; } = "TS-Paused";

    /// <summary>Gets or sets the scene for when there is nothing to record.</summary>
    public string StoppedScene { get; set; } = "Stopped";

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

    /// <summary>Gets or sets a value indicating whether the page's RECORDING section is open.</summary>
    public bool RecordingSectionExpanded { get; set; } = true;

    /// <summary>Gets or sets a value indicating whether the page's UPDATES section is open.</summary>
    public bool UpdatesSectionExpanded { get; set; } = true;

    /// <summary>Gets or sets the recording the plugin started, so it knows it again after a SimHub restart.</summary>
    public OwnRecording? Own { get; set; }

    /// <summary>
    /// The settings the recorder needs.
    /// </summary>
    /// <param name="password">The password, decrypted.</param>
    /// <returns>The recorder's settings.</returns>
    public RecorderOptions ToOptions(string password) => new(
        new ObsEndpoint(Host.Trim(), Port, password),
        new SceneNames(DrivingScene.Trim(), PausedScene.Trim(), StoppedScene.Trim()),
        WatchOnly);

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
}
