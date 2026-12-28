using System;
using System.Globalization;
using System.Threading.Tasks;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Settings;

/// <summary>
/// What the connection form shows.
/// </summary>
public enum FormStage
{
    /// <summary>The saved connection, locked.</summary>
    Saved,

    /// <summary>Fields to type in; nothing typed is saved yet.</summary>
    Editing,

    /// <summary>What was typed is being tried on OBS.</summary>
    Checking,
}

/// <summary>
/// How a line of the form is meant.
/// </summary>
public enum NoteTone
{
    /// <summary>Neither good nor bad.</summary>
    Plain,

    /// <summary>It works.</summary>
    Good,

    /// <summary>It may still work.</summary>
    Warning,

    /// <summary>It does not work.</summary>
    Bad,
}

/// <summary>
/// The line under the form: whether the connection is saved, and whether it is right.
/// </summary>
/// <param name="Text">The line.</param>
/// <param name="Tone">How it is meant.</param>
public sealed record FormNote(
    string Text,
    NoteTone Tone);

/// <summary>
/// The page's form for OBS's address, port and password. OBS can only judge the three together, so they are saved
/// together, by one button that asks OBS first. Not thread-safe: it belongs to the page.
/// </summary>
/// <param name="saved">The connection in the settings; its password is empty when there is none.</param>
/// <param name="save">Saves a connection and puts it into effect.</param>
/// <param name="check">Tries a connection: the failure, or <see langword="null"/> when OBS lets the plugin in.</param>
public sealed class ConnectionForm(
    ObsEndpoint saved,
    Action<ObsEndpoint> save,
    Func<ObsEndpoint, Task<ObsException?>> check)
{
    private (LinkState Link, ObsFailure? Failure) _link;
    private FormNote? _answer;
    private bool _typed;
    private bool _typedPassword;

    /// <summary>Gets the saved connection.</summary>
    public ObsEndpoint Saved { get; private set; } = saved;

    /// <summary>Gets what the form shows.</summary>
    public FormStage Stage { get; private set; } = IsSetUp(saved) ? FormStage.Saved : FormStage.Editing;

    /// <summary>Gets a value indicating whether there is a saved connection to go back to.</summary>
    public bool CanCancel => Stage == FormStage.Editing && IsSetUp(Saved);

    /// <summary>Gets the line under the form.</summary>
    public FormNote Note => Stage switch
    {
        FormStage.Checking => new FormNote("Checking with OBS...", NoteTone.Plain),
        _ when _answer is not null => _answer,
        FormStage.Editing => new FormNote(EditingText(), NoteTone.Plain),
        _ => LinkNote(),
    };

    /// <summary>Opens the fields.</summary>
    public void Edit() => Show(FormStage.Editing);

    /// <summary>Goes back to the saved connection.</summary>
    public void Cancel()
    {
        if (CanCancel)
        {
            Show(FormStage.Saved);
        }
    }

    /// <summary>
    /// Notes that a field was changed: an earlier answer is not about what stands there now.
    /// </summary>
    /// <param name="hasPassword">Whether a password stands in its field.</param>
    public void Typed(bool hasPassword)
    {
        _answer = null;
        _typed = true;
        _typedPassword = hasPassword;
    }

    /// <summary>
    /// Takes how the recorder's own link stands. The answer to the last save stays until that link has moved on.
    /// </summary>
    /// <param name="link">The link.</param>
    /// <param name="failure">Why there is none.</param>
    public void Observe(LinkState link, ObsFailure? failure)
    {
        if (_link != (link, failure))
        {
            _link = (link, failure);
            if (Stage == FormStage.Saved)
            {
                _answer = null;
            }
        }
    }

    /// <summary>
    /// Tries what was typed and saves it, unless it cannot be right. An OBS that is closed cannot tell, so then it is
    /// saved too. Continues on the caller's thread, which is the page's.
    /// </summary>
    /// <param name="host">The PC's name or address.</param>
    /// <param name="port">The port.</param>
    /// <param name="password">The password; empty keeps the saved one.</param>
    /// <returns>A task that completes when it is saved or refused.</returns>
    public async Task SaveAsync(
        string host,
        string port,
        string password)
    {
        if (Stage != FormStage.Editing)
        {
            return;
        }

        if (host.Trim().Length == 0)
        {
            _answer = NotSaved("Enter the name or address of the PC that runs OBS.");
            return;
        }

        if (!int.TryParse(port.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var number) || number is < 1 or > 65535)
        {
            _answer = NotSaved("The port is a number from 1 to 65535.");
            return;
        }

        var endpoint = new ObsEndpoint(host.Trim(), number, password.Length == 0 ? Saved.Password : password);
        if (endpoint.ToUri() is null)
        {
            _answer = NotSaved("This is not the name or address of a PC. Leave out ws:// and the port.");
            return;
        }

        Stage = FormStage.Checking;
        try
        {
            var failure = await check(endpoint);
            if (failure is not null && failure.Failure != ObsFailure.Unreachable)
            {
                Stage = FormStage.Editing;
                _answer = NotSaved(failure.Message);
                return;
            }

            save(endpoint);
            Saved = endpoint;
            Show(FormStage.Saved);
            _answer = failure is null
                ? Accepted()
                : new FormNote("Saved, not checked yet. OBS cannot be reached.", NoteTone.Warning);
        }
        catch (Exception ex)
        {
            // Called from a click: anything thrown there would end SimHub.
            Stage = FormStage.Editing;
            _answer = NotSaved(ex.Message);
        }
    }

    /// <summary>Whether a connection was entered.</summary>
    /// <param name="endpoint">The connection.</param>
    /// <returns><see langword="true"/> when it has an address.</returns>
    private static bool IsSetUp(ObsEndpoint endpoint) => endpoint.Host.Trim().Length > 0;

    /// <summary>The line for something that was refused.</summary>
    /// <param name="reason">Why.</param>
    /// <returns>The line.</returns>
    private static FormNote NotSaved(string reason) => new("Not saved. " + reason, NoteTone.Bad);

    /// <summary>Changes the stage and forgets what belonged to the last one.</summary>
    /// <param name="stage">The new stage.</param>
    private void Show(FormStage stage)
    {
        Stage = stage;
        _answer = null;
        _typed = false;
        _typedPassword = false;
    }

    /// <summary>The line while typing.</summary>
    /// <returns>The text.</returns>
    private string EditingText()
    {
        var state = _typed ? "Not saved yet." : IsSetUp(Saved) ? "" : "Not set up yet.";
        var keeps = Saved.Password.Length > 0 && !_typedPassword && _link.Failure != ObsFailure.WrongPassword;
        var hint = keeps ? "Leave the password empty to keep the saved one." : "";
        return $"{state} {hint}".Trim();
    }

    /// <summary>The line for a connection that works.</summary>
    /// <returns>The line.</returns>
    private FormNote Accepted() => new(
        Saved.Password.Length > 0 ? "Saved. OBS accepted the password." : "Saved. OBS asks for no password.",
        NoteTone.Good);

    /// <summary>The line for a saved connection, from the recorder's own link.</summary>
    /// <returns>The line.</returns>
    private FormNote LinkNote() => _link switch
    {
        (LinkState.Connected, _) => Accepted(),
        (LinkState.Away, ObsFailure.WrongPassword) => new FormNote("OBS does not accept the saved password. Click Change and enter it again.", NoteTone.Bad),
        (LinkState.Away, _) => new FormNote("Saved. There is no link to OBS right now; STATUS says why.", NoteTone.Warning),
        (LinkState.Off, _) => new FormNote("Saved. Turn the plugin on to connect.", NoteTone.Plain),
        _ => new FormNote("Saved.", NoteTone.Plain),
    };
}
