using System;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Recording;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Obs;

public class ObsConnectionTests
{
    private static readonly TimeSpan _limit = TimeSpan.FromMilliseconds(500);

    private static Task<ObsConnection> OpenAsync(ObsEndpoint endpoint) => ObsConnection.OpenAsync(endpoint, _limit, CancellationToken.None);

    [Theory]
    [InlineData("secret")]
    [InlineData("")]
    public async Task OpenAsync_RightPassword_ReadsObs(string password)
    {
        using var obs = new FakeObs { Password = password };

        using var connection = await OpenAsync(obs.Endpoint);

        (await connection.GetVersionAsync(CancellationToken.None)).Should().Be("32.0.1");
        (await connection.GetSceneAsync(CancellationToken.None)).Should().Be("Stop");
        (await connection.GetScenesAsync(CancellationToken.None)).Should().Equal("Drive", "Pause", "Stop");
        (await connection.GetRecordingAsync(CancellationToken.None)).Mode.Should().Be(RecordingMode.Off);
    }

    [Fact]
    public async Task OpenAsync_WrongPassword_SaysSo()
    {
        using var obs = new FakeObs();

        var open = () => OpenAsync(obs.Endpoint with { Password = "wrong" });

        (await open.Should().ThrowAsync<ObsException>()).Which.Failure.Should().Be(ObsFailure.WrongPassword);
    }

    [Fact]
    public async Task OpenAsync_NobodyThere_IsUnreachable()
    {
        ObsEndpoint endpoint;
        using (var obs = new FakeObs())
        {
            endpoint = obs.Endpoint;
        }

        var open = () => OpenAsync(endpoint);

        (await open.Should().ThrowAsync<ObsException>()).Which.Failure.Should().Be(ObsFailure.Unreachable);
    }

    [Theory]
    [InlineData("", 4455)]
    [InlineData("not a host", 4455)]
    [InlineData("pc", 0)]
    [InlineData("pc", 70000)]
    public async Task OpenAsync_BadAddress_IsUnreachable(string host, int port)
    {
        var open = () => OpenAsync(new ObsEndpoint(host, port, ""));

        (await open.Should().ThrowAsync<ObsException>()).WithMessage("The address of OBS is not valid.");
    }

    [Fact]
    public async Task Request_ObsHangs_TimesOut()
    {
        using var obs = new FakeObs();
        using var connection = await OpenAsync(obs.Endpoint);
        obs.Hangs = true;

        var ask = () => connection.GetVersionAsync(CancellationToken.None);

        (await ask.Should().ThrowAsync<ObsException>()).Which.Failure.Should().Be(ObsFailure.TimedOut);
    }

    [Fact]
    public async Task Request_LinkBreaksWhileWaiting_FailsAtOnce()
    {
        using var obs = new FakeObs();
        using var connection = await ObsConnection.OpenAsync(obs.Endpoint, TimeSpan.FromSeconds(30), CancellationToken.None);
        obs.Hangs = true;
        var waiting = connection.GetVersionAsync(CancellationToken.None);

        obs.Dispose();
        var ask = () => waiting.WaitAsync(TimeSpan.FromSeconds(5));

        (await ask.Should().ThrowAsync<ObsException>()).Which.Failure.Should().Be(ObsFailure.Closed);
        connection.Closed.IsCompleted.Should().BeTrue();
    }

    [Fact]
    public async Task Request_AfterClose_FailsAtOnce()
    {
        using var obs = new FakeObs();
        var connection = await OpenAsync(obs.Endpoint);
        await connection.CloseAsync();

        var ask = () => connection.GetVersionAsync(CancellationToken.None);

        (await ask.Should().ThrowAsync<ObsException>()).Which.Failure.Should().Be(ObsFailure.Closed);
    }

    [Fact]
    public async Task SetSceneAsync_UnknownScene_IsRefusedWithCode()
    {
        using var obs = new FakeObs();
        using var connection = await OpenAsync(obs.Endpoint);

        var set = () => connection.SetSceneAsync("Nope", CancellationToken.None);

        var refused = (await set.Should().ThrowAsync<ObsException>()).Which;
        refused.Failure.Should().Be(ObsFailure.Refused);
        refused.Code.Should().Be(ObsException.NotFoundCode);
    }

    [Fact]
    public void Answer_ProtocolExample_MatchesAnIndependentHash()
    {
        // Worked out with Python's hashlib from the example values on OBS's protocol page.
        ObsEndpoint.Answer("supersecretpassword", "lM1GncleQOaCu9lT1yeUZhFYnqhsLLP1G5lAGo3ixaI=", "+IxH4CnCiqpX1rM9scsNynZzbOe4KhDeYcTNS3PDaeY=")
            .Should().Be("1Ct943GAT+6YQUUX47Ia/ncufilbe6+oD6lY+5kaCu4=");
    }

    [Fact]
    public void ToString_Endpoint_LeavesThePasswordOut()
    {
        var options = new RecorderOptions(new ObsEndpoint("pc", 4455, "secret"), new SceneSet(["a", "b", "c"]), false);

        options.ToString().Should().NotContain("secret");
    }
}
