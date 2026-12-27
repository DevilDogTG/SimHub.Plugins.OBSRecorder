using System;

namespace DevDogs.ObsRecorder.Core.Obs;

/// <summary>
/// Why talking to OBS failed.
/// </summary>
public enum ObsFailure
{
    /// <summary>OBS could not be reached.</summary>
    Unreachable,

    /// <summary>OBS did not accept the password.</summary>
    WrongPassword,

    /// <summary>Something answered that is not OBS's WebSocket server, or a version the plugin cannot talk to.</summary>
    NotObs,

    /// <summary>OBS did not answer in time.</summary>
    TimedOut,

    /// <summary>The connection ended.</summary>
    Closed,

    /// <summary>OBS refused a request.</summary>
    Refused,
}

/// <summary>
/// A failure of the OBS link; the message is shown on the plugin page.
/// </summary>
public sealed class ObsException : Exception
{
    /// <summary>OBS's code for a request that names something it does not have.</summary>
    public const int NotFoundCode = 600;

    /// <summary>OBS's code for resuming a recording that is not paused.</summary>
    public const int NotPausedCode = 503;

    /// <summary>Initializes a new instance of the <see cref="ObsException"/> class.</summary>
    /// <param name="failure">What went wrong.</param>
    /// <param name="message">What went wrong, for the user.</param>
    /// <param name="code">OBS's status code of a refused request, else 0.</param>
    /// <param name="inner">The cause.</param>
    public ObsException(
        ObsFailure failure,
        string message,
        int code = 0,
        Exception? inner = null)
        : base(message, inner)
    {
        Failure = failure;
        Code = code;
    }

    /// <summary>Gets what went wrong.</summary>
    public ObsFailure Failure { get; }

    /// <summary>Gets OBS's status code of a refused request, else 0.</summary>
    public int Code { get; }
}
