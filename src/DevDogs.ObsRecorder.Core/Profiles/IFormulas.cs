namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// SimHub's formula engine, as far as profiles need it.
/// </summary>
public interface IFormulas
{
    /// <summary>
    /// Reads a SimHub property.
    /// </summary>
    /// <param name="property">Its name.</param>
    /// <returns>The value; <see langword="null"/> when there is none.</returns>
    object? Read(string property);

    /// <summary>
    /// Works out a formula.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <returns>Its value, and what went wrong when something did.</returns>
    (object? Value, string? Error) Evaluate(Formula formula);
}
