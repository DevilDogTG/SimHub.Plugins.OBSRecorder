using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Recording;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace DevDogs.ObsRecorder.Core.Tests.Obs;

/// <summary>
/// Plays OBS's WebSocket server on this PC only: password, scenes, and a recording that takes a moment to start.
/// </summary>
public sealed class FakeObs : IDisposable
{
    private readonly object _gate = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly ConcurrentDictionary<WebSocket, SemaphoreSlim> _clients = new();
    private readonly List<string> _commands = [];
    private readonly TcpListener _listener;
    private DateTime _startedAt;
    private DateTime _stoppedAt;
    private DateTime _resumedAt;
    private Task _window = Task.CompletedTask;

    public FakeObs(int port = 0)
    {
        _listener = new TcpListener(IPAddress.Loopback, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _ = AcceptAsync();
    }

    public int Port { get; }

    public string Password { get; init; } = "secret";

    public List<string> Scenes { get; init; } = ["Stop", "Pause", "Drive"];

    /// <summary>Gets the sources with sound: whether each is muted, and its volume in dB. There is a camera without sound too.</summary>
    public ConcurrentDictionary<string, (bool Muted, double Volume)> Sounds { get; } = new(
        new Dictionary<string, (bool, double)> { ["Mic"] = (false, 0), ["Game"] = (false, -6.5) });

    public TimeSpan StartTime { get; init; } = TimeSpan.FromMilliseconds(60);

    /// <summary>Gets or sets a value indicating whether it takes requests without answering, like an OBS that hangs.</summary>
    public bool Hangs { get; set; }

    /// <summary>Gets or sets the request that is refused.</summary>
    public string? Refuses { get; set; }

    /// <summary>Gets or sets a value indicating whether a start is accepted and then fails, like on a full disk.</summary>
    public bool StartFails { get; set; }

    /// <summary>
    /// Gets or sets a value indicating whether the pause is stuck: OBS says paused, recording or not, though it is not.
    /// </summary>
    public bool PauseStuck { get; set; }

    /// <summary>
    /// Gets how long OBS still finishes after it reported a stop: its status says recording, and a start is accepted and dropped.
    /// </summary>
    public TimeSpan StopLag { get; init; }

    /// <summary>
    /// Gets how long after a resume OBS accepts a pause and drops it: its sound has not caught up with the resume yet.
    /// </summary>
    public TimeSpan DropsPauseFor { get; init; }

    /// <summary>
    /// Gets or sets a value indicating whether OBS's window hangs: requests are answered as ever, but a pause or resume is
    /// done only when it goes on, in the order they came.
    /// </summary>
    public bool WindowHangs { get; set; }

    /// <summary>Gets or sets a value indicating whether a stop is accepted and not done, and everything else is refused after it.</summary>
    public bool StopHangs { get; set; }

    /// <summary>Gets or sets how many frames it has rendered since it started.</summary>
    public int Frames { get; set; } = 5000;

    private bool Finishing => Mode == RecordingMode.Off && DateTime.UtcNow - _stoppedAt < StopLag;

    public string Scene { get; set; } = "Stop";

    public RecordingMode Mode { get; private set; }

    public int Recordings { get; private set; }

    public int Connections { get; private set; }

    public ObsEndpoint Endpoint => new("127.0.0.1", Port, Password);

    /// <summary>Gets every command that changes something, in the order they came.</summary>
    public string Commands
    {
        get
        {
            lock (_gate)
            {
                return string.Join(", ", _commands);
            }
        }
    }

    public Task ByHandAsync(RecordingMode mode) => ChangeAsync(mode, mode switch
    {
        RecordingMode.Off => "STOPPED",
        RecordingMode.Paused => "PAUSED",
        _ => "STARTED",
    });

    /// <summary>Ends the recording and tells nobody.</summary>
    public void EndSilently() => Mode = RecordingMode.Off;

    /// <summary>Takes over the scene and recording of an OBS whose link broke.</summary>
    /// <param name="other">The OBS.</param>
    public void ContinueFrom(FakeObs other)
    {
        Scene = other.Scene;
        Mode = other.Mode;
        Recordings = other.Recordings;
        _startedAt = other._startedAt;
    }

    public void Dispose()
    {
        _stop.Cancel();
        _listener.Stop();
        foreach (var client in _clients.Keys)
        {
            client.Abort();
        }
    }

    private async Task AcceptAsync()
    {
        while (true)
        {
            TcpClient client;
            try
            {
                client = await _listener.AcceptTcpClientAsync(_stop.Token);
            }
            catch (Exception)
            {
                return;
            }

            _ = ServeAsync(client);
        }
    }

    private async Task ServeAsync(TcpClient client)
    {
        try
        {
            var stream = client.GetStream();
            var head = new StringBuilder();
            var one = new byte[1];
            while (!head.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
            {
                await stream.ReadExactlyAsync(one, _stop.Token);
                head.Append((char)one[0]);
            }

            var key = head.ToString().Split("\r\n").Single(l => l.StartsWith("Sec-WebSocket-Key:", StringComparison.OrdinalIgnoreCase)).Split(':')[1].Trim();
            var accept = Convert.ToBase64String(SHA1.HashData(Encoding.ASCII.GetBytes(key + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
            await stream.WriteAsync(Encoding.ASCII.GetBytes(
                "HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\n" +
                $"Sec-WebSocket-Accept: {accept}\r\nSec-WebSocket-Protocol: obswebsocket.json\r\n\r\n"), _stop.Token);
            using var socket = WebSocket.CreateFromStream(stream, true, "obswebsocket.json", TimeSpan.FromSeconds(30));
            await TalkAsync(socket);
        }
        catch (Exception)
        {
            // The client left or the fake was stopped.
        }
        finally
        {
            client.Dispose();
        }
    }

    private async Task TalkAsync(WebSocket socket)
    {
        var sending = new SemaphoreSlim(1, 1);
        var hello = new JObject { ["obsWebSocketVersion"] = "5.6.3", ["rpcVersion"] = 1 };
        if (Password.Length > 0)
        {
            hello["authentication"] = new JObject { ["challenge"] = "challenge", ["salt"] = "salt" };
        }

        await SendAsync(socket, sending, 0, hello);
        var identify = await ReceiveAsync(socket);
        if (Password.Length > 0 && (string?)identify["d"]!["authentication"] != ObsEndpoint.Answer(Password, "salt", "challenge"))
        {
            await socket.CloseAsync((WebSocketCloseStatus)4009, "Authentication failed.", _stop.Token);
            return;
        }

        await SendAsync(socket, sending, 2, new JObject { ["negotiatedRpcVersion"] = 1 });
        _clients[socket] = sending;
        Connections++;
        try
        {
            while (true)
            {
                var request = (JObject)(await ReceiveAsync(socket))["d"]!;
                if (!Hangs)
                {
                    await AnswerAsync(socket, sending, request);
                }
            }
        }
        finally
        {
            _clients.TryRemove(socket, out _);
        }
    }

    private async Task AnswerAsync(WebSocket socket, SemaphoreSlim sending, JObject request)
    {
        var type = (string)request["requestType"]!;
        var data = new JObject();
        var code = 100;
        Func<Task>? then = null;
        if (!type.StartsWith("Get", StringComparison.Ordinal))
        {
            lock (_gate)
            {
                var details = request["requestData"];
                _commands.Add(type switch
                {
                    "SetCurrentProgramScene" => (string)details!["sceneName"]!,
                    "SetInputMute" => ((bool)details!["inputMuted"]! ? "Mute " : "Unmute ") + details["inputName"],
                    "SetInputVolume" => FormattableString.Invariant($"{details!["inputName"]} {(double)details["inputVolumeDb"]!:0.#} dB"),
                    _ => type.Replace("Record", ""),
                });
            }
        }

        switch (type)
        {
            case var _ when type == Refuses:
                code = 702;
                break;
            case "GetVersion":
                data["obsVersion"] = "32.0.1";
                break;
            case "GetStats":
                data["renderTotalFrames"] = Frames;
                break;
            case "GetSceneList":
                data["scenes"] = new JArray(Scenes.Select(s => new JObject { ["sceneName"] = s }));
                break;
            case "GetCurrentProgramScene":
                data["currentProgramSceneName"] = Scene;
                break;
            case "GetRecordStatus":
                data["outputActive"] = Mode != RecordingMode.Off || Finishing;
                data["outputPaused"] = Mode == RecordingMode.Paused || PauseStuck;
                data["outputDuration"] = Mode == RecordingMode.Off ? 0 : (DateTime.UtcNow - _startedAt).TotalMilliseconds;
                break;
            case "SetCurrentProgramScene" when Scenes.Contains((string)request["requestData"]!["sceneName"]!):
                Scene = (string)request["requestData"]!["sceneName"]!;
                break;
            case "SetCurrentProgramScene":
                code = 600;
                break;
            case "GetInputList":
                data["inputs"] = new JArray(Sounds.Keys.Append("Camera").Select(s => new JObject { ["inputName"] = s }));
                break;
            case "GetInputMute" or "SetInputMute" or "GetInputVolume" or "SetInputVolume":
                code = Sound(type, (JObject)request["requestData"]!, data);
                break;
            case "StartRecord" when Finishing:
                break;
            case "StartRecord" when Mode == RecordingMode.Off:
                then = async () =>
                {
                    await Task.Delay(StartTime);
                    await ChangeAsync(StartFails ? RecordingMode.Off : RecordingMode.Recording, StartFails ? "STOPPED" : "STARTED");
                };
                break;
            case "StopRecord" when StopHangs:
                break;
            case "StopRecord" when Mode != RecordingMode.Off:
                then = () => ChangeAsync(RecordingMode.Off, "STOPPED");
                break;
            case "PauseRecord" when Mode == RecordingMode.Recording:
                then = () => InWindowAsync(RecordingMode.Recording, RecordingMode.Paused, "PAUSED");
                break;
            case "ResumeRecord" when Mode == RecordingMode.Paused:
                then = () => InWindowAsync(RecordingMode.Paused, RecordingMode.Recording, "RESUMED");
                break;
            case "PauseRecord" when Mode == RecordingMode.Paused:
                code = 502;
                break;
            case "ResumeRecord":
                code = 503;
                break;
            default:
                code = 501;
                break;
        }

        await SendAsync(socket, sending, 7, new JObject
        {
            ["requestType"] = type,
            ["requestId"] = request["requestId"],
            ["requestStatus"] = new JObject { ["result"] = code == 100, ["code"] = code, ["comment"] = code == 100 ? null : "no" },
            ["responseData"] = data,
        });
        if (then is not null)
        {
            _ = then();
        }
    }

    /// <summary>Answers for a sound source. OBS keeps a volume as a factor, so in dB it comes back a little different.</summary>
    private int Sound(string type, JObject request, JObject data)
    {
        var name = (string)request["inputName"]!;
        if (!Sounds.TryGetValue(name, out var sound))
        {
            return name == "Camera" ? 604 : 600;
        }

        Sounds[name] = sound = type switch
        {
            "SetInputMute" => ((bool)request["inputMuted"]!, sound.Volume),
            "SetInputVolume" => (sound.Muted, (double)request["inputVolumeDb"]! + 0.00001),
            _ => sound,
        };
        if (type == "GetInputMute")
        {
            data["inputMuted"] = sound.Muted;
        }
        else if (type == "GetInputVolume")
        {
            data["inputVolumeDb"] = sound.Volume;
        }

        return 100;
    }

    /// <summary>Pauses or resumes as OBS's window does: one after the other, and only when that still makes sense.</summary>
    private Task InWindowAsync(RecordingMode from, RecordingMode to, string state)
    {
        lock (_gate)
        {
            return _window = DoAsync(_window);
        }

        async Task DoAsync(Task before)
        {
            await before;
            while (WindowHangs)
            {
                await Task.Delay(5, _stop.Token);
            }

            if (Mode == from && !(to == RecordingMode.Paused && DateTime.UtcNow - _resumedAt < DropsPauseFor))
            {
                await ChangeAsync(to, state);
            }
        }
    }

    private async Task ChangeAsync(RecordingMode mode, string state)
    {
        if (state == "STARTED")
        {
            _startedAt = DateTime.UtcNow;
            Recordings++;
        }
        else if (state == "STOPPED")
        {
            _stoppedAt = DateTime.UtcNow;
        }
        else if (state == "RESUMED")
        {
            _resumedAt = DateTime.UtcNow;
        }

        Mode = mode;
        foreach (var (socket, sending) in _clients)
        {
            await SendAsync(socket, sending, 5, new JObject
            {
                ["eventType"] = "RecordStateChanged",
                ["eventIntent"] = 64,
                ["eventData"] = new JObject
                {
                    ["outputActive"] = mode != RecordingMode.Off,
                    ["outputState"] = "OBS_WEBSOCKET_OUTPUT_" + state,
                    ["outputPath"] = mode == RecordingMode.Off ? "D:/Videos/one.mp4" : null,
                },
            });
        }
    }

    private async Task SendAsync(WebSocket socket, SemaphoreSlim sending, int op, JObject data)
    {
        var bytes = Encoding.UTF8.GetBytes(new JObject { ["op"] = op, ["d"] = data }.ToString(Formatting.None));
        await sending.WaitAsync(_stop.Token);
        try
        {
            await socket.SendAsync(bytes, WebSocketMessageType.Text, true, _stop.Token);
        }
        finally
        {
            sending.Release();
        }
    }

    private async Task<JObject> ReceiveAsync(WebSocket socket)
    {
        var buffer = new byte[65536];
        var part = await socket.ReceiveAsync(buffer.AsMemory(), _stop.Token);
        return part.MessageType == WebSocketMessageType.Close
            ? throw new WebSocketException("closed")
            : JObject.Parse(Encoding.UTF8.GetString(buffer, 0, part.Count));
    }
}
