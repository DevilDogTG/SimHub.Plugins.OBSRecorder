using System;
using System.Security.Cryptography;
using System.Text;

namespace DevDogs.ObsRecorder;

/// <summary>
/// Keeps the OBS password encrypted for the current Windows user (DPAPI): only this user on this PC can read it back.
/// </summary>
internal static class Secret
{
    private static readonly byte[] _purpose = Encoding.UTF8.GetBytes("DevDogs.ObsRecorder/obs-password");

    /// <summary>
    /// Encrypts a password.
    /// </summary>
    /// <param name="password">The password.</param>
    /// <returns>The encrypted text; empty for an empty password.</returns>
    public static string Protect(string password) => password.Length == 0
        ? ""
        : Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(password), _purpose, DataProtectionScope.CurrentUser));

    /// <summary>
    /// Decrypts a password.
    /// </summary>
    /// <param name="text">The encrypted text.</param>
    /// <returns>The password, or <see langword="null"/> when this user cannot read it, for example after a move to another PC.</returns>
    public static string? Read(string text)
    {
        try
        {
            return text.Length == 0
                ? ""
                : Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(text), _purpose, DataProtectionScope.CurrentUser));
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
