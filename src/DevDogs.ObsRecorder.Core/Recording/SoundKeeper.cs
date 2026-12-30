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

    // What the plugin has put back and nobody has changed since: an OBS that did not close properly may come back without that.
    private readonly List<ChangedSound> _putBack = [];
    private double? _frames;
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

    /// <summary>
    /// Notes that the link is new. When OBS was restarted and came back with a source as the plugin had set it, though that was put
    /// back, the plugin still has to put it back. When only the link was gone, someone has set it so: then it stays.
    /// </summary>
    /// <param name="connection">The connection.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>A task that completes when it is known.</returns>
    public async Task StartLinkAsync(ObsConnection connection, CancellationToken cancellationToken)
    {
        _done.Clear();
        var before = _frames;
        _frames = _putBack.Count == 0 ? null : await connection.GetFramesAsync(cancellationToken).ConfigureAwait(false);
        if (!(_frames < before))
        {
            return;
        }

        foreach (var putBack in _putBack.ToList())
        {
            var now = await ReadAsync(connection, putBack, cancellationToken).ConfigureAwait(false);
            if (now is { } value && DateTime.UtcNow - putBack.ChangedAtUtc <= Longest && Set(putBack).Is(value))
            {
                _log.Info($"Sound: OBS came back with {Set(putBack)}, as this plugin had it before.");
                Remember(_changed.Append(putBack));
            }

            _putBack.Remove(putBack);
        }
    }

    /// <summary>Forgets what was put back: from now on nobody looks whether it is changed.</summary>
    public void StopLooking() => _putBack.Clear();

    /// <summary>Looks whether what was put back is still so. What someone has changed since is theirs, also after OBS was restarted.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>A task that completes when it is known.</returns>
    public async Task LookAsync(ObsConnection connection, CancellationToken cancellationToken)
    {
        if (_putBack.Count > 0)
        {
            _frames = await connection.GetFramesAsync(cancellationToken).ConfigureAwait(false);
        }

        foreach (var putBack in _putBack.ToList())
        {
            var now = await ReadAsync(connection, putBack, cancellationToken).ConfigureAwait(false);
            if (now is not { } value || !Before(putBack).Is(value))
            {
                _putBack.Remove(putBack);
            }
        }
    }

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
        _putBack.RemoveAll(c => (c.Kind, c.Source) == (setting.Kind, setting.Source)); // it is changed again, or was by the user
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
        var before = Before(changed);
        try
        {
            var now = await connection.GetSoundAsync(changed.Kind, changed.Source, cancellationToken).ConfigureAwait(false);
            if (Set(changed).Is(now) && !before.Is(now))
            {
                await connection.SetSoundAsync(before, cancellationToken).ConfigureAwait(false);
                _log.Info($"Sound: {before}, as before.");
                _putBack.Add(changed);
            }
        }
        catch (ObsException ex) when (ex.Failure == ObsFailure.Refused)
        {
            _log.Info($"Sound: {before.Source} was not put back: {ex.Message}"); // the source is gone, for example
        }

        Remember(_changed.Where(c => c != changed));
    }

    /// <summary>How a source was before the plugin changed it.</summary>
    /// <param name="changed">What the plugin did.</param>
    /// <returns>The setting.</returns>
    private static SoundSetting Before(ChangedSound changed) => new(changed.Kind, changed.Source, changed.Before);

    /// <summary>How the plugin had set a source.</summary>
    /// <param name="changed">What the plugin did.</param>
    /// <returns>The setting.</returns>
    private static SoundSetting Set(ChangedSound changed) => new(changed.Kind, changed.Source, changed.Set);

    /// <summary>Reads how a source is now.</summary>
    /// <param name="connection">The connection.</param>
    /// <param name="changed">Which source, and what of it.</param>
    /// <param name="cancellationToken">Ends it.</param>
    /// <returns>The value, or <see langword="null"/> when OBS does not have the source any more.</returns>
    private static async Task<double?> ReadAsync(
        ObsConnection connection,
        ChangedSound changed,
        CancellationToken cancellationToken)
    {
        try
        {
            return await connection.GetSoundAsync(changed.Kind, changed.Source, cancellationToken).ConfigureAwait(false);
        }
        catch (ObsException ex) when (ex.Failure == ObsFailure.Refused)
        {
            return null;
        }
    }

    /// <summary>Keeps what is to be put back.</summary>
    /// <param name="changed">All of it.</param>
    private void Remember(IEnumerable<ChangedSound> changed)
    {
        _changed = [.. changed];
        _remember(_changed);
    }
}
