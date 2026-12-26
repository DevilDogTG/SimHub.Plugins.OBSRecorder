using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Windows.Controls;
using System.Windows.Media;
using DevDogs.ObsRecorder.Core.Hosting;
using DevDogs.ObsRecorder.Core.Obs;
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
[PluginDescription("Records Euro Truck Simulator 2 and American Truck Simulator jobs in OBS Studio.")]
[PluginAuthor("DevilDogTG")]
public class DDObsRecorderPlugin : IPlugin, IDataPlugin, IWPFSettingsV2
{
    /// <summary>The key SimHub stores the settings under.</summary>
    private const string SettingsKey = "Settings";

    /// <summary>DevDogs Truck Simulator's property that says whether a job is under way.</summary>
    private const string JobProperty = "DDTruckPlugin.Job.InProgress";

    /// <summary>The truck games' telemetry clock; it stands still while the game is paused.</summary>
    private const string ClockProperty = "DataCorePlugin.GameRawData.Timestamp";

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

    private RecorderHost? _host;
    private int? _lastRead;
    private (bool Still, bool Paused, bool Running)? _lastPause;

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
        var (options, process) = Options();
        var reused = true;
        var host = _sharedHost.Acquire(() =>
        {
            reused = false;
            return new RecorderHost(options, process, Settings.Own, Remember, new PluginLog(), IsRunning);
        });
        lock (_saving)
        {
            _current = this;
            Settings.Own = host.Worker.Own ?? (reused ? null : Settings.Own);
        }

        host.Configure(options, process);
        _host = host;

        this.AttachDelegate("Connected", () => host.Worker.Status.Link == LinkState.Connected);
        this.AttachDelegate("Recording", () => host.Worker.Status.Recording == RecordingMode.Recording);
        this.AttachDelegate("RecordingPaused", () => host.Worker.Status.Recording == RecordingMode.Paused);
        this.AttachDelegate("Scene", () => host.Worker.Status.Scene ?? "");
        this.AttachDelegate("Wanted", () => host.Worker.Status.Wanted.ToString());
        this.AttachDelegate("WatchOnly", () => host.Worker.Status.WatchOnly);
        this.AttachDelegate("Problem", () => Problem(host) ?? "");
        SimHub.Logging.Current.Info(
            $"{PluginLog.Prefix}{InformationalVersion} loaded{(reused ? "; the recorder kept running" : "")}{(Settings.WatchOnly ? "; watch only" : "")}.");
    }

    /// <summary>
    /// Called by SimHub on every frame, whether or not a game is running. Only leaves a note for the recorder.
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
            data.GameName,
            data.RunningGameProcessDetected,
            pluginManager.GetPropertyValue(JobProperty),
            pluginManager.GetPropertyValue(ClockProperty),
            DateTime.UtcNow);
        LogPause(host.Drive, data);
    }

    /// <summary>
    /// Returns the settings page.
    /// </summary>
    /// <param name="pluginManager">The SimHub plugin manager.</param>
    /// <returns>The page.</returns>
    public Control GetWPFSettingsControl(PluginManager pluginManager) => new SettingsControl(
        Settings,
        ApplySettings,
        new ConnectionForm(
            new ObsEndpoint(Settings.Host, Settings.Port, Secret.Read(Settings.ProtectedPassword) ?? ""),
            SaveConnection,
            endpoint => ObsConnection.CheckAsync(endpoint, new RecorderTimings().Request)),
        () => _host is { } host ? (host.Worker.Status, host.Drive, Problem(host)) : null,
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
        return status.LinkProblem
            ?? (host.JobUnknown ? "DevDogs Truck Simulator does not say whether a job is on. Is it installed and enabled in SimHub?" : null)
            ?? status.Problem;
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

    /// <summary>The recorder's settings and the program it needs, from the user's settings.</summary>
    /// <returns>Both.</returns>
    private (RecorderOptions Options, string? Process) Options()
    {
        var password = Secret.Read(Settings.ProtectedPassword);
        if (password is null)
        {
            SimHub.Logging.Current.Warn(PluginLog.Prefix + "The saved OBS password cannot be read on this PC or by this Windows user: enter it again.");
        }

        return (Settings.ToOptions(password ?? ""), Settings.RequiredProcess());
    }

    /// <summary>Saves the settings the page changed and hands them to the recorder.</summary>
    private void ApplySettings()
    {
        lock (_saving)
        {
            this.SaveCommonSettings(SettingsKey, Settings);
        }

        var (options, process) = Options();
        _host?.Configure(options, process);
    }

    /// <summary>Saves the connection the page's form was given, the password encrypted, and connects at once.</summary>
    /// <param name="endpoint">The connection.</param>
    private void SaveConnection(ObsEndpoint endpoint)
    {
        Settings.Host = endpoint.Host;
        Settings.Port = endpoint.Port;
        Settings.ProtectedPassword = Secret.Protect(endpoint.Password);
        ApplySettings();
        _host?.Worker.ConnectNow();
    }

    /// <summary>
    /// Watch only: logs the plugin's reading of the pause next to SimHub's own flags whenever one changes, to find out
    /// whether those flags would do.
    /// </summary>
    /// <param name="drive">What the plugin makes of it.</param>
    /// <param name="data">SimHub's data.</param>
    private void LogPause(DriveState drive, GameData data)
    {
        var pause = (drive.Paused, data.GamePaused, data.GameRunning);
        if (!Settings.WatchOnly || !drive.GameOn || pause == _lastPause)
        {
            return;
        }

        _lastPause = pause;
        SimHub.Logging.Current.Info(
            $"{PluginLog.Prefix}Pause: clock stands={drive.Paused}, SimHub paused={data.GamePaused}, SimHub running={data.GameRunning}.");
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
