using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder;

/// <summary>
/// Writes to SimHub's log, each line marked with the plugin's name.
/// </summary>
internal sealed class PluginLog : IRecorderLog
{
    /// <summary>The mark in front of every line.</summary>
    public const string Prefix = "[OBSRecorder] ";

    /// <summary>
    /// Writes an information line.
    /// </summary>
    /// <param name="message">The line.</param>
    public void Info(string message) => SimHub.Logging.Current.Info(Prefix + message);

    /// <summary>
    /// Writes a warning.
    /// </summary>
    /// <param name="message">The line.</param>
    public void Warn(string message) => SimHub.Logging.Current.Warn(Prefix + message);
}
