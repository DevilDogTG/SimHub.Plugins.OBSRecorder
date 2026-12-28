using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Obs;
using DevDogs.ObsRecorder.Core.Recording;
using DevDogs.ObsRecorder.Core.Settings;
using DevDogs.ObsRecorder.Core.Tests.Obs;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Settings;

public sealed class ConnectionFormTests : IDisposable
{
    private static readonly ObsEndpoint _nothing = new("", 4455, "");

    private readonly FakeObs _obs = new();
    private readonly List<ObsEndpoint> _saves = [];
    private int _checks;

    public void Dispose() => _obs.Dispose();

    private ConnectionForm Form(ObsEndpoint saved) => new(saved, _saves.Add, endpoint =>
    {
        _checks++;
        return ObsConnection.CheckAsync(endpoint, TimeSpan.FromSeconds(1));
    });

    private Task SaveAsync(ConnectionForm form, string password) => form.SaveAsync("127.0.0.1", _obs.Port.ToString(), password);

    [Fact]
    public void Start_NothingSaved_OpensTheFields()
    {
        var form = Form(_nothing);

        form.Stage.Should().Be(FormStage.Editing);
        form.CanCancel.Should().BeFalse("there is nothing to go back to");
        form.Note.Text.Should().Be("Not set up yet.");
    }

    [Fact]
    public void Start_Saved_IsLocked()
    {
        var form = Form(_obs.Endpoint);

        form.Stage.Should().Be(FormStage.Saved);
        form.Note.Text.Should().Be("Saved.", "the link has not said anything yet");
    }

    [Fact]
    public void Typed_AnyField_SaysNotSavedAndSavesNothing()
    {
        var form = Form(_nothing);

        form.Typed(true);

        form.Note.Text.Should().Be("Not saved yet.");
        _saves.Should().BeEmpty();
        _checks.Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_RightPassword_SavesAndLocks()
    {
        var form = Form(_nothing);

        await SaveAsync(form, "secret");

        _saves.Should().Equal(_obs.Endpoint);
        form.Stage.Should().Be(FormStage.Saved);
        form.Note.Should().Be(new FormNote("Saved. OBS accepted the password.", NoteTone.Good));
    }

    [Fact]
    public async Task SaveAsync_WrongPassword_SavesNothingAndStaysOpen()
    {
        var form = Form(_obs.Endpoint);
        form.Edit();

        await SaveAsync(form, "secre");

        _saves.Should().BeEmpty();
        form.Saved.Should().Be(_obs.Endpoint);
        form.Stage.Should().Be(FormStage.Editing);
        form.Note.Should().Be(new FormNote("Not saved. OBS did not accept the password.", NoteTone.Bad));
    }

    [Fact]
    public async Task SaveAsync_CorrectedAfterAWrongPassword_Saves()
    {
        var form = Form(_nothing);
        await SaveAsync(form, "secre");
        form.Typed(true);
        var typing = form.Note.Text;

        await SaveAsync(form, "secret");

        typing.Should().Be("Not saved yet.", "the answer was about the old text");
        _saves.Should().Equal(_obs.Endpoint);
    }

    [Fact]
    public async Task SaveAsync_ObsClosed_SavesAndSaysItIsNotChecked()
    {
        _obs.Dispose();
        var form = Form(_nothing);

        await SaveAsync(form, "secret");

        _saves.Should().Equal(_obs.Endpoint);
        form.Stage.Should().Be(FormStage.Saved);
        form.Note.Should().Be(new FormNote("Saved, not checked yet. OBS cannot be reached.", NoteTone.Warning));
    }

    [Fact]
    public async Task SaveAsync_SomethingElseAnswers_SavesNothing()
    {
        var form = new ConnectionForm(
            _nothing,
            _saves.Add,
            _ => Task.FromResult<ObsException?>(new ObsException(ObsFailure.NotObs, "What answers there is not OBS's WebSocket server.")));

        await SaveAsync(form, "secret");

        _saves.Should().BeEmpty();
        form.Note.Text.Should().Be("Not saved. What answers there is not OBS's WebSocket server.");
    }

    [Fact]
    public async Task SaveAsync_PasswordLeftEmpty_KeepsTheSavedOne()
    {
        var form = Form(new ObsEndpoint("old-pc", 4455, "secret"));
        form.Edit();
        form.Typed(false);
        var hint = form.Note.Text;

        await SaveAsync(form, "");

        hint.Should().Be("Not saved yet. Leave the password empty to keep the saved one.");
        _saves.Should().Equal(_obs.Endpoint);
        form.Note.Tone.Should().Be(NoteTone.Good);
    }

    [Fact]
    public void Edit_ObsRefusesTheSavedPassword_DoesNotOfferToKeepIt()
    {
        var form = Form(_obs.Endpoint);
        form.Observe(LinkState.Away, ObsFailure.WrongPassword);

        form.Edit();

        form.Note.Text.Should().BeEmpty();
    }

    [Fact]
    public async Task SaveAsync_ObsWithoutAPassword_SaysSo()
    {
        using var open = new FakeObs { Password = "" };
        var form = Form(_nothing);

        await form.SaveAsync("127.0.0.1", open.Port.ToString(), "");

        form.Note.Should().Be(new FormNote("Saved. OBS asks for no password.", NoteTone.Good));
    }

    [Theory]
    [InlineData("", "4455", "Not saved. Enter the name or address of the PC that runs OBS.")]
    [InlineData("pc", "", "Not saved. The port is a number from 1 to 65535.")]
    [InlineData("pc", "0", "Not saved. The port is a number from 1 to 65535.")]
    [InlineData("pc", "65536", "Not saved. The port is a number from 1 to 65535.")]
    [InlineData("pc", "4455x", "Not saved. The port is a number from 1 to 65535.")]
    [InlineData("ws://pc", "4455", "Not saved. This is not the name or address of a PC. Leave out ws:// and the port.")]
    [InlineData("pc:4455", "4455", "Not saved. This is not the name or address of a PC. Leave out ws:// and the port.")]
    public async Task SaveAsync_CannotBeRight_SaysWhyWithoutAsking(string host, string port, string note)
    {
        var form = Form(_nothing);

        await form.SaveAsync(host, port, "secret");

        form.Note.Should().Be(new FormNote(note, NoteTone.Bad));
        form.Stage.Should().Be(FormStage.Editing);
        _saves.Should().BeEmpty();
        _checks.Should().Be(0);
    }

    [Fact]
    public async Task SaveAsync_SpacesAroundTheAddress_AreLeftOut()
    {
        var form = Form(_nothing);

        await form.SaveAsync(" 127.0.0.1 ", $" {_obs.Port} ", "secret");

        _saves.Should().Equal(_obs.Endpoint);
    }

    [Fact]
    public async Task SaveAsync_PressedTwice_ChecksOnce()
    {
        var answer = new TaskCompletionSource<ObsException?>();
        var form = new ConnectionForm(_nothing, _saves.Add, _ =>
        {
            _checks++;
            return answer.Task;
        });
        var first = SaveAsync(form, "secret");
        var note = form.Note.Text;

        await SaveAsync(form, "secret");
        answer.SetResult(null);
        await first;

        note.Should().Be("Checking with OBS...");
        _checks.Should().Be(1);
        _saves.Should().HaveCount(1);
    }

    [Fact]
    public async Task SaveAsync_SavingFails_SaysSoAndDoesNotThrow()
    {
        var form = new ConnectionForm(_nothing, _ => throw new IOException("disk full"), _ => Task.FromResult<ObsException?>(null));

        await SaveAsync(form, "secret");

        form.Note.Should().Be(new FormNote("Not saved. disk full", NoteTone.Bad));
        form.Saved.Should().Be(_nothing);
        form.Stage.Should().Be(FormStage.Editing);
    }

    [Fact]
    public async Task Cancel_AfterAWrongPassword_GoesBackToTheSavedConnection()
    {
        var form = Form(_obs.Endpoint);
        form.Observe(LinkState.Connected, null);
        form.Edit();
        await SaveAsync(form, "wrong");

        form.Cancel();

        form.Stage.Should().Be(FormStage.Saved);
        form.Saved.Should().Be(_obs.Endpoint);
        form.Note.Text.Should().Be("Saved. OBS accepted the password.");
    }

    [Theory]
    [InlineData(LinkState.Connected, null, "Saved. OBS accepted the password.", NoteTone.Good)]
    [InlineData(LinkState.Off, null, "Saved. Turn the plugin on to connect.", NoteTone.Plain)]
    [InlineData(LinkState.Away, ObsFailure.WrongPassword, "OBS does not accept the saved password. Click Change and enter it again.", NoteTone.Bad)]
    [InlineData(LinkState.Away, ObsFailure.Unreachable, "Saved. There is no link to OBS right now; STATUS says why.", NoteTone.Warning)]
    [InlineData(LinkState.Away, null, "Saved. There is no link to OBS right now; STATUS says why.", NoteTone.Warning)]
    public void Observe_Saved_FollowsTheLink(LinkState link, ObsFailure? failure, string text, NoteTone tone)
    {
        var form = Form(_obs.Endpoint);

        form.Observe(link, failure);

        form.Note.Should().Be(new FormNote(text, tone));
    }

    [Fact]
    public async Task Observe_OldLinkProblemStillStands_DoesNotReplaceTheAnswer()
    {
        var form = Form(_obs.Endpoint with { Password = "old" });
        form.Observe(LinkState.Away, ObsFailure.WrongPassword);
        form.Edit();
        await SaveAsync(form, "secret");

        form.Observe(LinkState.Away, ObsFailure.WrongPassword); // the recorder has not tried the new one yet
        var before = form.Note.Text;
        form.Observe(LinkState.Connected, null);

        before.Should().Be("Saved. OBS accepted the password.");
        form.Note.Text.Should().Be("Saved. OBS accepted the password.");
    }

    [Fact]
    public async Task Observe_ObsComesBackAfterAnUncheckedSave_SaysItIsRight()
    {
        _obs.Dispose();
        var form = Form(_nothing);
        await SaveAsync(form, "secret");
        form.Observe(LinkState.Away, ObsFailure.Unreachable);

        form.Observe(LinkState.Connected, null);

        form.Note.Should().Be(new FormNote("Saved. OBS accepted the password.", NoteTone.Good));
    }

    [Fact]
    public async Task Observe_WhileCorrecting_LeavesTheAnswer()
    {
        var form = Form(_nothing);
        await SaveAsync(form, "wrong");

        form.Observe(LinkState.Away, ObsFailure.Unreachable);

        form.Note.Text.Should().Be("Not saved. OBS did not accept the password.");
    }
}
