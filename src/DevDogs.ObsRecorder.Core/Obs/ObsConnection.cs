using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DevDogs.ObsRecorder.Core.Recording;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DevDogs.ObsRecorder.Core.Obs;

/// <summary>
/// A change of OBS's recording, as OBS reports it.
/// </summary>
/// <param name="Mode">What the recording does now.</param>
/// <param name="File">The file OBS wrote, once a recording has stopped.</param>
public sealed record RecordingChange(
    RecordingMode Mode,
    string? File);

/// <summary>
/// The state of OBS's recording.
/// </summary>
/// <param name="Mode">What the recording does.</param>
/// <param name="Length">Its length so far.</param>
/// <param name="SaysPaused">OBS's paused flag as it is; set while nothing is recorded, it is stuck.</param>
public sealed record RecordingStatus(
    RecordingMode Mode,
    TimeSpan Length,
    bool SaysPaused);

/// <summary>
/// One connection to OBS's WebSocket server (obs-websocket 5, docs/adr/ADR-0002). Every wait has a time limit, and when
/// the connection ends every open request fails at once: nothing can be left waiting.
/// </summary>
public sealed class ObsConnection : IDisposable
{
    /// <summary>The close code OBS uses for a wrong password.</summary>
    private const int AuthenticationFailedCode = 4009;

    /// <summary>The largest message the plugin takes, in bytes.</summary>
    private const int MaxMessageSize = 4 * 1024 * 1024;

    /// <summary>Subscribes to events of OBS's outputs, the recording among them.</summary>
    private const int OutputEvents = 1 << 6;

    private readonly ClientWebSocket _socket = new();
    private readonly CancellationTokenSource _closing = new();
    private readonly SemaphoreSlim _sending = new(1, 1);
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JObject>> _open = new();
    private readonly TaskCompletionSource<ObsException> _closed = new(TaskCreationOptions.RunContinuationsAsynchronously);
    private readonly TimeSpan _limit;
    private int _lastId;

    /// <summary>Initializes a new instance of the <see cref="ObsConnection"/> class.</summary>
    /// <param name="limit">How long a connect or a request may take.</param>
    private ObsConnection(TimeSpan limit)
    {
        _limit = limit;
        _socket.Options.Proxy = null; // OBS is on this network; a proxy lookup only costs time
        _socket.Options.AddSubProtocol("obswebsocket.json");
    }

    /// <summary>Raised when OBS's recording changes, on any thread.</summary>
    public event Action<RecordingChange>? RecordingChanged;

    /// <summary>Gets a task that ends, with the reason, when the connection does.</summary>
    public Task<ObsException> Closed => _closed.Task;

    /// <summary>
    /// Connects and signs in.
    /// </summary>
    /// <param name="endpoint">Where OBS is.</param>
    /// <param name="limit">How long connecting, and later each request, may take.</param>
    /// <param name="cancellationToken">Cancels connecting.</param>
    /// <returns>The connection.</returns>
    /// <exception cref="ObsException">OBS cannot be reached or did not let the plugin in.</exception>
    public static async Task<ObsConnection> OpenAsync(
        ObsEndpoint endpoint,
        TimeSpan limit,
        CancellationToken cancellationToken)
    {
        var uri = endpoint.ToUri() ?? throw new ObsException(ObsFailure.Unreachable, "The address of OBS is not valid.");
        var connection = new ObsConnection(limit);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        try
        {
            await connection.SignInAsync(uri, endpoint.Password, timeout.Token).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            connection.Dispose();
            cancellationToken.ThrowIfCancellationRequested();
            throw ex as ObsException ?? (ex is JsonException or FormatException or InvalidCastException
                ? new ObsException(ObsFailure.NotObs, "What answers there is not OBS's WebSocket server.", 0, ex)
                : new ObsException(ObsFailure.Unreachable, "OBS cannot be reached. Is it running, with its WebSocket server on?", 0, ex));
        }

        _ = connection.ReadAsync(); // never fails; its end shows in Closed
        return connection;
    }

    /// <summary>
    /// Tries whether OBS lets the plugin in, and leaves again. For the page: it never blocks the caller, since
    /// .NET Framework looks up names on the thread that connects.
    /// </summary>
    /// <param name="endpoint">Where OBS is.</param>
    /// <param name="limit">How long it may take.</param>
    /// <returns>The failure, or <see langword="null"/> when OBS let the plugin in.</returns>
    public static Task<ObsException?> CheckAsync(ObsEndpoint endpoint, TimeSpan limit) => Task.Run(async () =>
    {
        try
        {
            var connection = await OpenAsync(endpoint, limit, CancellationToken.None).ConfigureAwait(false);
            await connection.CloseAsync().ConfigureAwait(false);
            return (ObsException?)null;
        }
        catch (ObsException ex)
        {
            return ex;
        }
    });

    /// <summary>
    /// OBS's version.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>For example <c>32.0.1</c>.</returns>
    public async Task<string> GetVersionAsync(CancellationToken cancellationToken)
    {
        var data = await RequestAsync("GetVersion", null, cancellationToken).ConfigureAwait(false);
        return (string?)data["obsVersion"] ?? "?";
    }

    /// <summary>
    /// How many frames OBS has rendered since it started: a lower number than before means that it was restarted.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The number, or <see langword="null"/> when OBS does not say.</returns>
    public async Task<double?> GetFramesAsync(CancellationToken cancellationToken)
    {
        var data = await RequestAsync("GetStats", null, cancellationToken).ConfigureAwait(false);
        return (double?)data["renderTotalFrames"];
    }

    /// <summary>
    /// The names of the scenes in OBS's open scene collection.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The names, in OBS's order from top to bottom.</returns>
    public async Task<IReadOnlyList<string>> GetScenesAsync(CancellationToken cancellationToken)
    {
        var data = await RequestAsync("GetSceneList", null, cancellationToken).ConfigureAwait(false);
        return (data["scenes"] as JArray ?? [])
            .Select(s => (string?)s["sceneName"])
            .OfType<string>()
            .Reverse() // OBS lists them from the bottom up
            .ToList();
    }

    /// <summary>
    /// The scene OBS shows.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>Its name.</returns>
    public async Task<string> GetSceneAsync(CancellationToken cancellationToken)
    {
        var data = await RequestAsync("GetCurrentProgramScene", null, cancellationToken).ConfigureAwait(false);
        return (string?)data["sceneName"] ?? (string?)data["currentProgramSceneName"] ?? "";
    }

    /// <summary>
    /// Switches the scene.
    /// </summary>
    /// <param name="name">The scene's name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when OBS has accepted it.</returns>
    public Task SetSceneAsync(string name, CancellationToken cancellationToken) =>
        RequestAsync("SetCurrentProgramScene", new JObject { ["sceneName"] = name }, cancellationToken);

    /// <summary>
    /// The names of OBS's sources that have sound. OBS says for none of them whether it does, but refuses to say whether one
    /// without is muted.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The names in alphabetical order.</returns>
    public async Task<IReadOnlyList<string>> GetSoundSourcesAsync(CancellationToken cancellationToken)
    {
        var data = await RequestAsync("GetInputList", null, cancellationToken).ConfigureAwait(false);
        var names = new List<string>();
        foreach (var name in (data["inputs"] as JArray ?? []).Select(i => (string?)i["inputName"]).OfType<string>())
        {
            try
            {
                await GetSoundAsync(SoundKind.Mute, name, cancellationToken).ConfigureAwait(false);
                names.Add(name);
            }
            catch (ObsException ex) when (ex.Failure == ObsFailure.Refused)
            {
                // A camera or a picture, for example.
            }
        }

        names.Sort(StringComparer.CurrentCultureIgnoreCase);
        return names;
    }

    /// <summary>
    /// How a sound source is set.
    /// </summary>
    /// <param name="kind">What of it.</param>
    /// <param name="source">The source's name.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The value; see <see cref="SoundKind"/>.</returns>
    public async Task<double> GetSoundAsync(
        SoundKind kind,
        string source,
        CancellationToken cancellationToken)
    {
        var name = new JObject { ["inputName"] = source };
        if (kind == SoundKind.Mute)
        {
            var mute = await RequestAsync("GetInputMute", name, cancellationToken).ConfigureAwait(false);
            return (bool?)mute["inputMuted"] == true ? 1 : 0;
        }

        var volume = await RequestAsync("GetInputVolume", name, cancellationToken).ConfigureAwait(false);
        return (double?)volume["inputVolumeDb"] ?? SoundSetting.Silent;
    }

    /// <summary>
    /// Sets a sound source.
    /// </summary>
    /// <param name="setting">What to set.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when OBS has accepted it.</returns>
    public Task SetSoundAsync(SoundSetting setting, CancellationToken cancellationToken) => setting.Kind == SoundKind.Mute
        ? RequestAsync("SetInputMute", new JObject { ["inputName"] = setting.Source, ["inputMuted"] = setting.Value > 0 }, cancellationToken)
        : RequestAsync("SetInputVolume", new JObject { ["inputName"] = setting.Source, ["inputVolumeDb"] = setting.Value }, cancellationToken);

    /// <summary>
    /// What OBS's recording does.
    /// </summary>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The status.</returns>
    public async Task<RecordingStatus> GetRecordingAsync(CancellationToken cancellationToken)
    {
        var data = await RequestAsync("GetRecordStatus", null, cancellationToken).ConfigureAwait(false);
        var paused = (bool?)data["outputPaused"] == true;
        var mode = (bool?)data["outputActive"] != true ? RecordingMode.Off
            : paused ? RecordingMode.Paused
            : RecordingMode.Recording;
        return new RecordingStatus(mode, TimeSpan.FromMilliseconds((double?)data["outputDuration"] ?? 0), paused);
    }

    /// <summary>
    /// Sends one recording command. OBS answers before it is done; <see cref="RecordingChanged"/> says when it is.
    /// </summary>
    /// <param name="step">The command.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>A task that completes when OBS has accepted it.</returns>
    public Task SendAsync(RecordingStep step, CancellationToken cancellationToken) => step switch
    {
        RecordingStep.Start => RequestAsync("StartRecord", null, cancellationToken),
        RecordingStep.Stop => RequestAsync("StopRecord", null, cancellationToken),
        RecordingStep.Pause => RequestAsync("PauseRecord", null, cancellationToken),
        RecordingStep.Resume => RequestAsync("ResumeRecord", null, cancellationToken),
        _ => Task.CompletedTask,
    };

    /// <summary>
    /// Says goodbye to OBS, so its log shows a normal end, and closes.
    /// </summary>
    /// <returns>A task that completes when the connection is closed.</returns>
    public async Task CloseAsync()
    {
        try
        {
            if (_socket.State == WebSocketState.Open)
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMilliseconds(500));
                await _socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, "", timeout.Token).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is WebSocketException or OperationCanceledException or InvalidOperationException)
        {
            // Already gone: nothing to say goodbye to.
        }

        Dispose();
    }

    /// <summary>
    /// Ends the connection. Open requests fail with <see cref="ObsFailure.Closed"/>.
    /// </summary>
    public void Dispose()
    {
        End(new ObsException(ObsFailure.Closed, "The connection to OBS was closed."));
        _closing.Cancel();
        _socket.Abort();
        _socket.Dispose();
    }

    /// <summary>Connects, answers OBS's greeting and waits until OBS lets the plugin in.</summary>
    /// <param name="uri">The address.</param>
    /// <param name="password">The password.</param>
    /// <param name="cancellationToken">Ends the attempt.</param>
    /// <returns>A task that completes when signed in.</returns>
    private async Task SignInAsync(
        Uri uri,
        string password,
        CancellationToken cancellationToken)
    {
        await _socket.ConnectAsync(uri, cancellationToken).ConfigureAwait(false);
        var hello = await ReceiveAsync(cancellationToken).ConfigureAwait(false);
        if ((int?)hello["op"] != 0 || hello["d"] is not JObject greeting)
        {
            throw new ObsException(ObsFailure.NotObs, "What answers there is not OBS's WebSocket server.");
        }

        var identify = new JObject { ["rpcVersion"] = 1, ["eventSubscriptions"] = OutputEvents };
        if (greeting["authentication"] is JObject question)
        {
            identify["authentication"] = ObsEndpoint.Answer(password, (string?)question["salt"] ?? "", (string?)question["challenge"] ?? "");
        }

        await TransmitAsync(1, identify, cancellationToken).ConfigureAwait(false);
        var identified = await ReceiveAsync(cancellationToken).ConfigureAwait(false);
        if ((int?)identified["op"] != 2)
        {
            throw new ObsException(ObsFailure.NotObs, "OBS did not accept the plugin's greeting.");
        }
    }

    /// <summary>Sends a request and waits for its answer.</summary>
    /// <param name="type">The request's name in the protocol.</param>
    /// <param name="data">Its fields, if any.</param>
    /// <param name="cancellationToken">Cancels the request.</param>
    /// <returns>The answer's fields.</returns>
    /// <exception cref="ObsException">OBS refused it, did not answer in time, or the connection ended.</exception>
    private async Task<JObject> RequestAsync(
        string type,
        JObject? data,
        CancellationToken cancellationToken)
    {
        var id = Interlocked.Increment(ref _lastId).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var answer = new TaskCompletionSource<JObject>(TaskCreationOptions.RunContinuationsAsynchronously);
        _open[id] = answer;
        try
        {
            if (_closed.Task.IsCompleted)
            {
                throw await _closed.Task.ConfigureAwait(false);
            }

            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, _closing.Token);
            timeout.CancelAfter(_limit);
            using var registration = timeout.Token.Register(() => answer.TrySetCanceled());
            var request = new JObject { ["requestType"] = type, ["requestId"] = id };
            if (data is not null)
            {
                request["requestData"] = data;
            }

            await TransmitAsync(6, request, timeout.Token).ConfigureAwait(false);
            var response = await answer.Task.ConfigureAwait(false);
            var status = response["requestStatus"];
            if ((bool?)status?["result"] != true)
            {
                var code = (int?)status?["code"] ?? 0;
                var comment = (string?)status?["comment"];
                throw new ObsException(ObsFailure.Refused, $"OBS refused {type} ({code}{(comment is null ? "" : ": " + comment)}).", code);
            }

            return response["responseData"] as JObject ?? [];
        }
        catch (Exception ex) when (ex is OperationCanceledException or WebSocketException or ObjectDisposedException or InvalidOperationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (_closed.Task.IsCompleted)
            {
                throw await _closed.Task.ConfigureAwait(false);
            }

            throw ex is OperationCanceledException
                ? new ObsException(ObsFailure.TimedOut, "OBS does not answer.", 0, ex)
                : new ObsException(ObsFailure.Closed, "The connection to OBS broke.", 0, ex);
        }
        finally
        {
            _open.TryRemove(id, out _);
        }
    }

    /// <summary>Reads messages until the connection ends.</summary>
    /// <returns>A task that completes when it has.</returns>
    private async Task ReadAsync()
    {
        try
        {
            while (true)
            {
                Take(await ReceiveAsync(_closing.Token).ConfigureAwait(false));
            }
        }
        catch (Exception ex)
        {
            // Whatever ends the reading ends the connection: requests must not wait for answers nobody reads.
            End(ex as ObsException ?? new ObsException(ObsFailure.Closed, "The connection to OBS was lost.", 0, ex));
        }
    }

    /// <summary>Hands an answer to its request, or raises an event.</summary>
    /// <param name="message">The message.</param>
    private void Take(JObject message)
    {
        if (message["d"] is not JObject data)
        {
            return;
        }

        switch ((int?)message["op"])
        {
            case 7 when (string?)data["requestId"] is { } id && _open.TryRemove(id, out var answer):
                answer.TrySetResult(data);
                break;
            case 5 when (string?)data["eventType"] == "RecordStateChanged" && data["eventData"] is JObject change:
                RecordingMode? mode = (string?)change["outputState"] switch
                {
                    "OBS_WEBSOCKET_OUTPUT_STARTED" or "OBS_WEBSOCKET_OUTPUT_RESUMED" => RecordingMode.Recording,
                    "OBS_WEBSOCKET_OUTPUT_PAUSED" => RecordingMode.Paused,
                    "OBS_WEBSOCKET_OUTPUT_STOPPED" => RecordingMode.Off,
                    _ => null, // starting, stopping: not there yet
                };
                if (mode is { } reached)
                {
                    RecordingChanged?.Invoke(new RecordingChange(reached, (string?)change["outputPath"]));
                }

                break;
        }
    }

    /// <summary>Marks the connection as ended and fails every open request; the first reason counts.</summary>
    /// <param name="reason">Why it ended.</param>
    private void End(ObsException reason)
    {
        _closed.TrySetResult(reason);
        foreach (var id in _open.Keys)
        {
            if (_open.TryRemove(id, out var answer))
            {
                answer.TrySetException(_closed.Task.Result);
            }
        }
    }

    /// <summary>Sends one message.</summary>
    /// <param name="op">The message's operation code.</param>
    /// <param name="data">Its content.</param>
    /// <param name="cancellationToken">Cancels sending.</param>
    /// <returns>A task that completes when it is sent.</returns>
    private async Task TransmitAsync(
        int op,
        JObject data,
        CancellationToken cancellationToken)
    {
        var bytes = Encoding.UTF8.GetBytes(new JObject { ["op"] = op, ["d"] = data }.ToString(Formatting.None));
        await _sending.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await _socket.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, cancellationToken).ConfigureAwait(false);
        }
        finally
        {
            _sending.Release();
        }
    }

    /// <summary>Receives one message.</summary>
    /// <param name="cancellationToken">Cancels receiving.</param>
    /// <returns>The message.</returns>
    /// <exception cref="ObsException">OBS closed the connection.</exception>
    private async Task<JObject> ReceiveAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[8192];
        using var content = new MemoryStream();
        WebSocketReceiveResult part;
        do
        {
            part = await _socket.ReceiveAsync(new ArraySegment<byte>(buffer), cancellationToken).ConfigureAwait(false);
            if (part.MessageType == WebSocketMessageType.Close)
            {
                throw (int?)part.CloseStatus == AuthenticationFailedCode
                    ? new ObsException(ObsFailure.WrongPassword, "OBS did not accept the password.")
                    : new ObsException(ObsFailure.Closed, "OBS closed the connection.");
            }

            content.Write(buffer, 0, part.Count);
            if (content.Length > MaxMessageSize)
            {
                throw new ObsException(ObsFailure.NotObs, "OBS sent a message that is too large.");
            }
        }
        while (!part.EndOfMessage);

        return JObject.Parse(Encoding.UTF8.GetString(content.ToArray()));
    }
}
