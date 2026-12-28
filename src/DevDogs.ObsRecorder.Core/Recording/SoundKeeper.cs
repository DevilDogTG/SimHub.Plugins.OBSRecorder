using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using DevDogs.ObsRecorder.Core.Obs;

namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// Sets the sound in OBS and puts it back when nothing asks for it any more (docs/adr/ADR-0006). It acts when what is wanted for a
/// source changes and on a new link; what the user changes in between stays. Used by the worker's task only.
/// </summary>
internal sealed class SoundKeeper
{
    /// <summary>After this long the state before is no longer worth going back to.</summary>
    private static readonly TimeSpan Longest = TimeSpan.FromHours(12);

    private readonly Action<IReadOnlyList<ChangedSound>> _remember;
    private readonly IRecorderLog _log;
    private readonly HashSet<SoundSetting> _done = [];
    private volatile IReadOnlyList<ChangedSound> _changed;

    /// <summary>
    /// Initializes a new instance of the <see cref="SoundKeeper"/> class.
    /// </summary>
    /// <param name="changed">What the plugin had changed when SimHub last ran.</param>
    /// <param name="remember">Keeps that for the next run.</param>
    /// <param name="log">Where to write what happens.</param>
    public SoundKeeper(
        IReadOnlyList<ChangedSound> changed,
        Action<IReadOnlyList<ChangedSound>> remember,
        IRecorderLog log)
    {
        _changed = [.. changed.Where(c => DateTime.UtcNow - c.ChangedAtUtc <= Longest)];
        _remember = remember;
        _log = log;
    }

    /// <summary>Gets what is to be put back; read from any thread.</summary>
    public IReadOnlyList<ChangedSound> Changed => _changed;

    /// <summary>Notes that the link is new: OBS may have been restarted since.</summary>
    public void StartLink() => _done.Clear();

    /// <summary>
    /// Brings the sound to what is wanted. When it is there already, OBS is not asked.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="wanted">What is wanted.</param>
    /// <param name="missing">The sources that OBS does not have or that have no sound; one that is refused is added.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>What OBS refused, or <see langword="null"/>.</returns>
    public async Task<string?> BringAboutAsync(
        ObsConnection connection,
        SoundSet wanted,
        ISet<string> missing,
        CancellationToken cancellationToken)
    {
        _done.IntersectWith(wanted);
        foreach (var changed in _changed.Where(c => !wanted.Any(w => (w.Kind, w.Source) == (c.Kind, c.Source))).ToList())
        {
            await PutBackAsync(connection, changed, cancellationToken).ConfigureAwait(false);
        }

        string? problem = null;
        foreach (var setting in wanted.Where(w => !_done.Contains(w) && !missing.Contains(w.Source)))
        {
            try
            {
                await SetAsync(connection, setting, cancellationToken).ConfigureAwait(false);
                _done.Add(setting);
            }
            catch (ObsException ex) when (ex.Failure == ObsFailure.Refused)
            {
                missing.Add(setting.Source); // not asked for again until OBS's sources are read again
                problem = $"The sound of {setting.Source} cannot be set: {ex.Message}";
            }
        }

        return problem;
    }

    /// <summary>Sets one setting, and first notes what it was: the link may break right after.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="setting">The setting.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>A task that completes when OBS has accepted it.</returns>
    private async Task SetAsync(
        ObsConnection connection,
        SoundSetting setting,
        CancellationToken cancellationToken)
    {
        var now = await connection.GetSoundAsync(setting.Kind, setting.Source, cancellationToken).ConfigureAwait(false);
        var before = _changed.FirstOrDefault(c => (c.Kind, c.Source) == (setting.Kind, setting.Source));
        if (setting.Is(now) && before is null)
        {
            return; // it was so without the plugin, so there is nothing to put back
        }

        Remember(_changed.Where(c => c != before).Append(new ChangedSound(
            setting.Kind,
            setting.Source,
            before?.Before ?? now,
            setting.Value,
            DateTime.UtcNow)));
        if (!setting.Is(now))
        {
            await connection.SetSoundAsync(setting, cancellationToken).ConfigureAwait(false);
            _log.Info($"Sound: {setting}.");
        }
    }

    /// <summary>Puts one setting back, unless someone has changed it since.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="changed">What the plugin did.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>A task that completes when it is done.</returns>
    private async Task PutBackAsync(
        ObsConnection connection,
        ChangedSound changed,
        CancellationToken cancellationToken)
    {
        var before = new SoundSetting(changed.Kind, changed.Source, changed.Before);
        try
        {
            var now = await connection.GetSoundAsync(changed.Kind, changed.Source, cancellationToken).ConfigureAwait(false);
            if (new SoundSetting(changed.Kind, changed.Source, changed.Set).Is(now) && !before.Is(now))
            {
                await connection.SetSoundAsync(before, cancellationToken).ConfigureAwait(false);
                _log.Info($"Sound: {before}, as before.");
            }
        }
        catch (ObsException ex) when (ex.Failure == ObsFailure.Refused)
        {
            _log.Info($"Sound: {before.Source} was not put back: {ex.Message}"); // the source is gone, for example
        }

        Remember(_changed.Where(c => c != changed));
    }

    /// <summary>Keeps what is to be put back.</summary>
    /// <param name="changed">All of it.</param>
    private void Remember(IEnumerable<ChangedSound> changed)
    {
        _changed = [.. changed];
        _remember(_changed);
    }
}
