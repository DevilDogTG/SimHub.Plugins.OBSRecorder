using System;
using AwesomeAssertions;
using DevDogs.ObsRecorder.Core.Profiles;
using Xunit;

namespace DevDogs.ObsRecorder.Core.Tests.Profiles;

public class FormulaTests
{
    private static readonly DateTime _start = new(2026, 1, 1, 12, 0, 0, DateTimeKind.Utc);
    private readonly FakeFormulas _formulas = new();

    [Theory]
    [InlineData("[A.B] > 3 && [C]", false, "A.B,C")]
    [InlineData("[A] || [A]", false, "A")]
    [InlineData("[A] = '[B]'", false, "A")]
    [InlineData("[A] = 'it\\'s [B]' && [C]", false, "A,C")]
    [InlineData("isnull([A], false) && [B]", false, "B")]
    [InlineData("ISNULL( [A] , [B])", false, "B")]
    [InlineData("return $prop('A') && $prop(\"B\") > 3", true, "A,B")]
    [InlineData("return isnull($prop('A'), false) || $prop('B')", true, "B")]
    [InlineData("return [1, 2][0] == 1", true, "")]
    [InlineData("true", false, "")]
    [InlineData("", false, "")]
    public void Needs_Formula_NamesWhatItCannotDoWithout(string text, bool script, string names)
    {
        string.Join(",", new Formula(text, script).Needs()).Should().Be(names);
    }

    [Theory]
    [InlineData(true, true)]
    [InlineData(false, false)]
    [InlineData(1, true)]
    [InlineData(0, false)]
    [InlineData(0.5, true)]
    [InlineData("True", true)]
    [InlineData("Bus", null)]
    [InlineData("", null)]
    [InlineData(double.NaN, null)]
    [InlineData(null, null)]
    public void Ask_Value_IsYesNoOrNeither(object? value, bool? yes)
    {
        _formulas.Others["x"] = () => value;

        var answer = FormulaAnswer.Ask(new Formula("x"), _formulas);

        answer.Yes.Should().Be(yes);
        (answer.Problem is null).Should().Be(yes is not null);
    }

    [Theory]
    [InlineData("[Gone]")]
    [InlineData("![Gone]")]
    public void Ask_MissingValue_IsNeitherYesNorNo(string text)
    {
        var answer = FormulaAnswer.Ask(new Formula(text), _formulas);

        answer.Yes.Should().BeNull();
        answer.Problem.Should().Contain("no value for Gone");
    }

    [Fact]
    public void Ask_FormulaFails_SaysWhy()
    {
        _formulas.Others["x"] = () => throw new InvalidOperationException("bad thing");

        FormulaAnswer.Ask(new Formula("x"), _formulas).Problem.Should().Contain("bad thing");
    }

    [Fact]
    public void Condition_ValueGoneForAWhile_KeepsTheAnswerForTenSeconds()
    {
        var condition = new Condition(new Formula("![Off]"));
        _formulas.Values["Off"] = false;
        condition.Ask(_formulas, _start).Should().BeTrue();
        _formulas.Values["Off"] = null;

        condition.Ask(_formulas, _start.AddSeconds(10)).Should().BeTrue();
        condition.Known.Should().BeTrue();
        condition.Ask(_formulas, _start.AddSeconds(10.1)).Should().BeFalse();
        condition.Known.Should().BeFalse();
        condition.Problem.Should().Contain("Off");
    }

    [Fact]
    public void Condition_NothingEntered_IsNoWithoutAProblem()
    {
        var condition = new Condition(Formula.None);

        condition.Ask(_formulas, _start).Should().BeFalse();

        condition.Problem.Should().BeNull();
    }
}
