using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Media;
using DevDogs.ObsRecorder.Core.Hosting;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Profiles;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Settings;
using DevDogs.ObsRecorder.Core.Updates;
using DevDogs.ObsRecorder.UI;
using GameReaderCommon;
using SimHub.Plugins;

namespace DevDogs.ObsRecorder;

/// <summary>
/// SimHub entry point. The class name is the prefix of every property (<c>DDObsRecorderPlugin.*</c>) and of the settings
/// file, so it never changes.
/// </summary>
[PluginName("DevDogs OBS Recorder")]
[PluginDescription("Records in OBS Studio while you play, with a profile per game: when to record, when to pause, which scene to show.")]
[PluginAuthor("DevilDogTG")]
public class DDObsRecorderPlugin : IPlugin, IDataPlugin, IWPFSettingsV2
{
    /// <summary>The key SimHub stores the settings under.</summary>
    private const string SettingsKey = "Settings";

    /// <summary>How often SimHub's data is looked at, in milliseconds; frames come far more often.</summary>
    private const int ReadInterval = 100;

    /// <summary>
    /// The recorder, shared by successive plugin instances: SimHub ends the plugin and makes a new one on every game
    /// switch, and a recording must live through that (docs/adr/ADR-0003).
    /// </summary>
    private static readonly SharedInstance<RecorderHost> _sharedHost = new(TimeSpan.FromSeconds(10));

    /// <summary>The updater, one for the whole SimHub session (docs/adr/ADR-0004).</summary>
    private static readonly Lazy<Updater?> _sharedUpdater = new(CreateUpdater);

    /// <summary>Guards the settings while they are written; the page and the recorder both do that.</summary>
    private static readonly object _saving = new();

    /// <summary>The newest instance: it holds the settings in effect.</summary>
    private static DDObsRecorderPlugin? _current;

    private readonly SimHubFormulas _formulas = new();
    private readonly HashSet<int> _profileButtons = [];
    private RecorderHost? _host;
    private int? _lastRead;

    /// <summary>
    /// Gets or sets the SimHub plugin manager; assigned by SimHub before <see cref="Init"/> is called.
    /// </summary>
    public PluginManager PluginManager { get; set; } = null!; // set by SimHub before Init

    /// <summary>
    /// Gets the name shown in SimHub's left menu.
    /// </summary>
    public string LeftMenuTitle => "OBS Recorder";

    /// <summary>
    /// Gets the icon shown in SimHub's left menu.
    /// </summary>
    public ImageSource PictureIcon { get; } = PluginIcon.Create();

    /// <summary>
    /// Gets the user settings; loaded in <see cref="Init"/>.
    /// </summary>
    public PluginSettings Settings { get; private set; } = new();

    /// <summary>
    /// Loads the settings, takes over the running recorder or starts it, and publishes the properties.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    public void Init(PluginManager pluginManager)
    {
        RemoveUpdateLeftovers();
        Settings = this.ReadCommonSettings(SettingsKey, () => new PluginSettings());
        var upgrade = Settings.Upgrade();
        if (upgrade != SettingsUpgrade.None)
        {
            this.SaveCommonSettings(SettingsKey, Settings);
            SimHub.Logging.Current.Info(PluginLog.Prefix + (upgrade == SettingsUpgrade.Profile
                ? $"The settings are now a profile, {Settings.Profiles[0].Name}, and Watch only is on."
                : "The profiles now have conditions with actions; they do the same as before."));
        }

        var settings = HostSettings();
        var reused = true;
        var host = _sharedHost.Acquire(() =>
        {
            reused = false;
            return new RecorderHost(settings, Settings.Own, Remember, new ProfilePicks(Settings.Picks, Remember), new PluginLog(), IsRunning, null, Settings.ChangedSounds, Remember);
        });
        lock (_saving)
        {
            _current = this;
            Settings.Own = host.Worker.Own ?? (reused ? null : Settings.Own);
            Settings.ChangedSounds = [.. host.Worker.ChangedSounds];
        }

        host.Configure(settings);
        _host = host;

        this.AttachDelegate("Connected", () => host.Worker.Status.Link == LinkState.Connected);
        this.AttachDelegate("Recording", () => host.Worker.Status.Recording == RecordingMode.Recording);
        this.AttachDelegate("RecordingPaused", () => host.Worker.Status.Recording == RecordingMode.Paused);
        this.AttachDelegate("Scene", () => host.Worker.Status.Scene ?? "");
        this.AttachDelegate("Wanted", () => Settings.Enabled ? host.Worker.Status.Wanted.ToString() : "");
        this.AttachDelegate("Enabled", () => Settings.Enabled);
        this.AttachDelegate("WatchOnly", () => host.Worker.Status.WatchOnly);
        this.AttachDelegate("Problem", () => Problem(host) ?? "");
        this.AttachDelegate("Profile", () => host.Profile?.Name ?? "");
        AddButton("NextProfile", () => host.PickNext(1));
        AddButton("PreviousProfile", () => host.PickNext(-1));
        AddButton("AutomaticProfile", () => host.Pick(null));
        SetProfileButtons();
        SimHub.Logging.Current.Info(
            $"{PluginLog.Prefix}{InformationalVersion} loaded{(reused ? "; the recorder kept running" : "")}{(Settings.Enabled ? "" : "; turned off")}{(Settings.WatchOnly ? "; watch only" : "")}.");
    }

    /// <summary>
    /// Called by SimHub on every frame, whether or not a game is running. Asks the profile's formulas and leaves a note for the
    /// recorder; never waits for OBS.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    /// <param name="data">The current game data.</param>
    public void DataUpdate(PluginManager pluginManager, ref GameData data)
    {
        var tick = Environment.TickCount;
        if (_host is not { } host || (_lastRead is { } last && unchecked(tick - last) < ReadInterval))
        {
            return;
        }

        _lastRead = tick;
        host.Observe(
            new GameLook(data.GameName, data.RunningGameProcessDetected),
            _formulas,
            DateTime.UtcNow);
    }

    /// <summary>
    /// Returns the settings page.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    /// <returns>The page.</returns>
    public Control GetWPFSettingsControl(PluginManager pluginManager) => new SettingsControl(
        Settings,
        ChangeSettings,
        new ConnectionForm(
            new ObsEndpoint(Settings.Host, Settings.Port, Secret.Read(Settings.ProtectedPassword) ?? ""),
            SaveConnection,
            endpoint => ObsConnection.CheckAsync(endpoint, new RecorderTimings().Request)),
        () => _host,
        Problem,
        new PageUpdates(InformationalVersion, _sharedUpdater.Value, () => Settings, RestartSimHub));

    /// <summary>
    /// Called by SimHub when this instance ends: on every game switch and on exit. The recorder waits a moment for the
    /// next instance, and a recording goes on in OBS.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    public void End(PluginManager pluginManager)
    {
        if (_host is { } host)
        {
            Remember(host.Worker.Own); // with its length by now: the next run knows it by that
        }

        _host = null;
        _sharedHost.Release();
    }

    /// <summary>What is wrong, the most basic thing first.</summary>
    /// <param name="host">The recorder.</param>
    /// <returns>The text, or <see langword="null"/> when all is well.</returns>
    private static string? Problem(RecorderHost host)
    {
        var status = host.Worker.Status;
        if (status.Link == LinkState.Off)
        {
            return status.Problem;
        }

        return status.LinkProblem
            ?? host.FormulaProblem
            ?? status.Trouble;
    }

    /// <summary>Whether a process of a name runs.</summary>
    /// <param name="name">The name without <c>.exe</c>.</param>
    /// <returns><see langword="true"/> when one does.</returns>
    private static bool IsRunning(string name)
    {
        var processes = Process.GetProcessesByName(name);
        foreach (var process in processes)
        {
            process.Dispose();
        }

        return processes.Length > 0;
    }

    /// <summary>Keeps the recording the plugin started, over a SimHub restart. Called from any thread.</summary>
    /// <param name="own">The recording, or <see langword="null"/> when there is none.</param>
    private static void Remember(OwnRecording? own)
    {
        lock (_saving)
        {
            if (_current is { } plugin && plugin.Settings.Own != own)
            {
                plugin.Settings.Own = own;
                plugin.SaveCommonSettings(SettingsKey, plugin.Settings);
            }
        }
    }

    /// <summary>Keeps the profiles that were picked, over a SimHub restart. Called from any thread.</summary>
    /// <param name="picks">The picks.</param>
    private static void Remember(IReadOnlyList<ProfilePick> picks)
    {
        lock (_saving)
        {
            if (_current is { } plugin)
            {
                plugin.Settings.Picks = [.. picks];
                plugin.SaveCommonSettings(SettingsKey, plugin.Settings);
            }
        }
    }

    /// <summary>Keeps the sound settings that have to be put back, over a SimHub restart. Called from any thread.</summary>
    /// <param name="sounds">The settings.</param>
    private static void Remember(IReadOnlyList<ChangedSound> sounds)
    {
        lock (_saving)
        {
            if (_current is { } plugin)
            {
                plugin.Settings.ChangedSounds = [.. sounds];
                plugin.SaveCommonSettings(SettingsKey, plugin.Settings);
            }
        }
    }

    /// <summary>Offers an action that the user can put on a button, under SimHub's Controls and events and on the page.</summary>
    /// <param name="name">Its name; bindings use it, so it never changes.</param>
    /// <param name="press">What it does.</param>
    private void AddButton(string name, Action press) =>
        PluginManager.AddAction(name, typeof(DDObsRecorderPlugin), (_, _) => press(), (_, _) => { });

    /// <summary>Offers a button for each profile, and takes back those of deleted ones.</summary>
    private void SetProfileButtons()
    {
        var numbers = Settings.Profiles.Select(p => p.Number).ToList();
        foreach (var number in _profileButtons.Except(numbers).ToList())
        {
            PluginManager.RemoveAction("UseProfile" + number, typeof(DDObsRecorderPlugin));
            _profileButtons.Remove(number);
        }

        foreach (var number in numbers.Except(_profileButtons).ToList())
        {
            AddButton("UseProfile" + number, () => _host?.Pick(number));
            _profileButtons.Add(number);
        }
    }

    /// <summary>What the recorder needs from the user's settings.</summary>
    /// <returns>A copy of it.</returns>
    private HostSettings HostSettings()
    {
        var password = Secret.Read(Settings.ProtectedPassword);
        if (password is null)
        {
            SimHub.Logging.Current.Warn(PluginLog.Prefix + "The saved OBS password cannot be read on this PC or by this Windows user: enter it again.");
        }

        return Settings.ToHost(password ?? "");
    }

    /// <summary>Changes the settings, saves them and hands them to the recorder.</summary>
    /// <param name="change">The change; the recorder may save them too, from another thread, so it waits for this.</param>
    private void ChangeSettings(Action change)
    {
        lock (_saving)
        {
            change();
            this.SaveCommonSettings(SettingsKey, Settings);
        }

        _host?.Configure(HostSettings());
        SetProfileButtons();
    }

    /// <summary>Saves the connection the page's form was given, the password encrypted, and connects at once.</summary>
    /// <param name="endpoint">The connection.</param>
    private void SaveConnection(ObsEndpoint endpoint)
    {
        ChangeSettings(() =>
        {
            Settings.Host = endpoint.Host;
            Settings.Port = endpoint.Port;
            Settings.ProtectedPassword = Secret.Protect(endpoint.Password);
        });
        _host?.Worker.ConnectNow();
    }

    /// <summary>
    /// Gets the version including any pre-release suffix, for example <c>1.0.0-dev.1</c>.
    /// </summary>
    private static string InformationalVersion =>
        typeof(DDObsRecorderPlugin).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0]
        ?? "unknown";

    /// <summary>
    /// Gets the folder SimHub loaded this plugin from (its install folder), where updates replace the plugin files.
    /// </summary>
    private static string PluginFolder => Path.GetDirectoryName(typeof(DDObsRecorderPlugin).Assembly.Location) ?? "";

    /// <summary>
    /// Creates the shared updater and logs what it finds and does.
    /// </summary>
    /// <returns>The updater, or <see langword="null"/> when the plugin's version or folder is unknown.</returns>
    private static Updater? CreateUpdater()
    {
        if (!SemanticVersion.TryParse(InformationalVersion, out var installed))
        {
            SimHub.Logging.Current.Warn($"{PluginLog.Prefix}Version '{InformationalVersion}' is not X.Y.Z; update checks are off.");
            return null;
        }

        if (PluginFolder.Length == 0)
        {
            SimHub.Logging.Current.Warn($"{PluginLog.Prefix}The plugin's folder is unknown; update checks are off.");
            return null;
        }

        var updater = Updater.ForGitHub(installed!, PluginFolder);
        var logged = (UpdateStage.Idle, UpdateChannel.Stable);
        updater.StatusChanged += (_, _) =>
        {
            var status = updater.Status;
            if ((status.Stage, status.Channel) == logged || status.Stage is UpdateStage.Checking or UpdateStage.Installing)
            {
                return;
            }

            logged = (status.Stage, status.Channel);
            var message = $"{PluginLog.Prefix}Update ({status.Channel}): {status.Stage}"
                + (status.Release is { } release ? $" {release.Version}" : "")
                + (status.Error is { } error ? $": {error}" : "");
            if (status.Stage is UpdateStage.CheckFailed or UpdateStage.InstallFailed)
            {
                SimHub.Logging.Current.Warn(message);
            }
            else
            {
                SimHub.Logging.Current.Info(message);
            }
        };
        return updater;
    }

    /// <summary>
    /// Deletes the plugin files an earlier update replaced (docs/adr/ADR-0004). One SimHub still has loaded (a game
    /// switch after an install, before the restart) stays for the next start.
    /// </summary>
    private static void RemoveUpdateLeftovers()
    {
        if (PluginFolder.Length == 0)
        {
            return;
        }

        try
        {
            var removed = PluginFileSwap.RemoveLeftovers(PluginFolder);
            if (removed > 0)
            {
                SimHub.Logging.Current.Info($"{PluginLog.Prefix}Removed {removed} file(s) the last update replaced.");
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            SimHub.Logging.Current.Warn($"{PluginLog.Prefix}Could not look for files the last update replaced: {ex.Message}");
        }
    }

    /// <summary>
    /// Asks SimHub to exit and start again, so it loads the plugin files an update installed.
    /// </summary>
    /// <returns><see langword="false"/> when this SimHub has no way for a plugin to restart it.</returns>
    private bool RestartSimHub()
    {
        try
        {
            RequestRestart(PluginManager);
            return true;
        }
        catch (MissingMethodException)
        {
            return false;
        }
    }

    /// <summary>
    /// Calls <c>PluginManager.RequestApplicationExit(true)</c>. Kept in its own method so that a SimHub without it fails
    /// with <see cref="MissingMethodException"/> when this method is compiled, which <see cref="RestartSimHub"/> catches.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private static void RequestRestart(PluginManager pluginManager) => pluginManager.RequestApplicationExit(true);
}
