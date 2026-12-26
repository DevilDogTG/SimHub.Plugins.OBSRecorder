using System;
using System.Threading;
using System.Threading.Tasks;

namespace DevDogs.ObsRecorder.Core.Recording;

/// <summary>
/// Wakes one waiting task. Setting it several times before the task looks counts once, and setting it never blocks.
/// </summary>
internal sealed class AsyncSignal
{
    private readonly SemaphoreSlim _semaphore = new(0, 1);
    private readonly object _gate = new();

    /// <summary>
    /// Wakes the waiting task, or lets its next wait return at once.
    /// </summary>
    public void Set()
    {
        lock (_gate)
        {
            if (_semaphore.CurrentCount == 0)
            {
                _semaphore.Release();
            }
        }
    }

    /// <summary>
    /// Waits for the signal.
    /// </summary>
    /// <param name="limit">The longest wait.</param>
    /// <param name="cancellationToken">Cancels the wait.</param>
    /// <returns><see langword="true"/> when signalled, <see langword="false"/> when the time was up.</returns>
    public Task<bool> WaitAsync(TimeSpan limit, CancellationToken cancellationToken) => _semaphore.WaitAsync(limit, cancellationToken);
}
