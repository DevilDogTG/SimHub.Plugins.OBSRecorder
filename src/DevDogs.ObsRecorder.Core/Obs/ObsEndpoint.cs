using System;
using System.Security.Cryptography;
using System.Text;

namespace DevDogs.ObsRecorder.Core.Obs;

/// <summary>
/// Where OBS's WebSocket server is, and its password.
/// </summary>
/// <param name="Host">The PC's name or address.</param>
/// <param name="Port">The port, 4455 unless changed in OBS.</param>
/// <param name="Password">The password; empty when OBS asks for none.</param>
public sealed record ObsEndpoint(
    string Host,
    int Port,
    string Password)
{
    /// <summary>
    /// The address to connect to.
    /// </summary>
    /// <returns>The address, or <see langword="null"/> when host or port cannot be one.</returns>
    public Uri? ToUri()
    {
        var host = Host.Trim();
        return Port is > 0 and < 65536 && Uri.CheckHostName(host) != UriHostNameType.Unknown
            ? new UriBuilder("ws", host, Port).Uri
            : null;
    }

    /// <summary>
    /// The answer to OBS's password question (obs-websocket 5, "Creating an authentication string").
    /// </summary>
    /// <param name="password">The password.</param>
    /// <param name="salt">The salt OBS sent.</param>
    /// <param name="challenge">The challenge OBS sent.</param>
    /// <returns>The answer.</returns>
    public static string Answer(
        string password,
        string salt,
        string challenge) => Hash(Hash(password + salt) + challenge);

    /// <summary>
    /// Host and port. The password is left out on purpose: this text can end up in a log.
    /// </summary>
    /// <returns>The text.</returns>
    public override string ToString() => $"{Host}:{Port}";

    /// <summary>The SHA-256 of a text, in base64.</summary>
    /// <param name="text">The text.</param>
    /// <returns>The hash.</returns>
    private static string Hash(string text)
    {
        using var sha = SHA256.Create();
        return Convert.ToBase64String(sha.ComputeHash(Encoding.UTF8.GetBytes(text)));
    }
}
