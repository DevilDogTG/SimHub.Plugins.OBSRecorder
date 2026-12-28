using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using DevDogs.ObsRecorder.Core.Profiles;
using SimHub.Plugins.OutputPlugins.Dash.GLCDTemplating;
using SimHub.Plugins.OutputPlugins.Dash.TemplatingCommon;
using SimHub.Plugins.OutputPlugins.Dash.WPFUI;

namespace DevDogs.ObsRecorder.UI;

/// <summary>
/// Edits a formula, as text or in SimHub's own formula editor, and shows its answer.
/// </summary>
public partial class FormulaField : UserControl
{
    private static NCalcEngineBase? _engine;
    private Formula _formula = Formula.None;
    private object? _expression;
    private bool _filling;
    private bool _isCompact;

    /// <summary>
    /// Initializes a new instance of the <see cref="FormulaField"/> class.
    /// </summary>
    public FormulaField()
    {
        InitializeComponent();
        try
        {
            AddPicker();
        }
        catch (Exception ex) when (ex is MissingMemberException or TypeLoadException or InvalidOperationException or NullReferenceException)
        {
            // SimHub's editor is no documented plugin API; without it the text field still works.
            SimHub.Logging.Current.Warn(PluginLog.Prefix + "SimHub's formula editor cannot be used: " + ex.Message);
        }
    }

    /// <summary>Raised when the user has changed the formula.</summary>
    public event EventHandler? Edited;

    /// <summary>Gets or sets the formula. Setting it raises nothing.</summary>
    public Formula Formula
    {
        get => _formula;
        set
        {
            _formula = value;
            Fill();
        }
    }

    /// <summary>
    /// Makes it one line high, for a row of a table, which says elsewhere what the formula says. It does not grow while one types:
    /// the buttons would move away under the mouse. The whole formula is in its tooltip and in SimHub's editor.
    /// </summary>
    internal void MakeCompact()
    {
        Place.Margin = default;
        Field.TextWrapping = TextWrapping.NoWrap;
        Field.Height = 28;
        Field.Padding = new Thickness(4, 0, 4, 0);
        Field.VerticalScrollBarVisibility = ScrollBarVisibility.Hidden;
        NowText.Visibility = Visibility.Collapsed;
        PickerPlace.VerticalAlignment = VerticalAlignment.Center;
        _isCompact = true;
        Fill();
    }

    /// <summary>
    /// Shows what the formula says.
    /// </summary>
    /// <param name="answer">The answer; <see langword="null"/> while it is not known.</param>
    internal void ShowAnswer(FormulaAnswer? answer)
    {
        NowText.Text = _formula.IsEmpty || answer is null
            ? ""
            : answer.Problem ?? "Now: " + Say(answer);
        NowText.Opacity = answer?.Problem is null ? 0.7 : 1;
        if (answer?.Problem is null)
        {
            NowText.ClearValue(ForegroundProperty);
        }
        else
        {
            NowText.Foreground = PageColors.Warning;
        }
    }

    /// <summary>
    /// An answer in words.
    /// </summary>
    /// <param name="answer">The answer, of a formula without a problem.</param>
    /// <returns>Yes or no, and the value it comes from when that is another one.</returns>
    internal static string Say(FormulaAnswer answer) =>
        (answer.Yes == true ? "yes" : "no") + (answer.Value is bool or null ? "" : $" ({answer.Value})");

    /// <summary>Puts SimHub's editor button beside the text.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void AddPicker()
    {
        _engine ??= new NCalcEngineBase { AllowFileAndNetworkFunctions = false };
        var picker = new FormulaPickerButton { NCalcEngine = _engine, ToolTip = "Open SimHub's formula editor" };
        var expression = new ExpressionValue();
        picker.Expression = expression;
        expression.PropertyChanged += (_, _) => Picked(picker);
        DependencyPropertyDescriptor.FromProperty(FormulaPickerBase.ExpressionProperty, typeof(FormulaPickerButton))
            .AddValueChanged(picker, (_, _) => Picked(picker));
        _expression = expression;
        PickerPlace.Content = picker;
    }

    /// <summary>Takes what SimHub's editor has changed.</summary>
    /// <param name="picker">The editor's button.</param>
    private void Picked(FormulaPickerButton picker)
    {
        if (_filling)
        {
            return;
        }

        if (picker.Expression is { } value && !ReferenceEquals(value, _expression))
        {
            value.PropertyChanged += (_, _) => Picked(picker); // the editor may put a new one in place
            _expression = value;
        }

        Take(_expression is ExpressionValue now
            ? new Formula(
                now.Expression ?? "",
                now.Interpreter == Interpreter.Javascript,
                string.IsNullOrWhiteSpace(now.PreExpression) ? null : now.PreExpression)
            : Formula.None);
    }

    /// <summary>Shows the formula in the text field and hands it to SimHub's editor.</summary>
    private void Fill()
    {
        _filling = true;
        try
        {
            Field.Text = _formula.Text;
            Field.ToolTip = _isCompact && !_formula.IsEmpty ? _formula.Text : _formula.JavaScript ? "JavaScript" : null;
            if (_expression is not null)
            {
                FillExpression();
            }
        }
        finally
        {
            _filling = false;
        }
    }

    /// <summary>Hands the formula to SimHub's editor.</summary>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private void FillExpression()
    {
        if (_expression is ExpressionValue value)
        {
            value.Interpreter = _formula.JavaScript ? Interpreter.Javascript : Interpreter.NCalc;
            value.PreExpression = _formula.Setup;
            value.Expression = _formula.Text;
        }
    }

    /// <summary>Takes a new formula and tells, when it differs.</summary>
    /// <param name="formula">The formula.</param>
    private void Take(Formula formula)
    {
        if (formula == _formula)
        {
            return;
        }

        Formula = formula;
        ShowAnswer(null);
        Edited?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Takes the text as typed.</summary>
    private void TakeText() => Take(_formula with { Text = Field.Text.Trim() });

    /// <summary>Takes the text when the field is left.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">Not used.</param>
    private void Field_LostFocus(object sender, RoutedEventArgs e) => TakeText();

    /// <summary>Takes the text on Enter; Shift and Enter goes to the next line.</summary>
    /// <param name="sender">The field.</param>
    /// <param name="e">The key.</param>
    private void Field_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter)
        {
            return;
        }

        e.Handled = true;
        if (Keyboard.Modifiers.HasFlag(ModifierKeys.Shift))
        {
            Field.SelectedText = Environment.NewLine;
            Field.CaretIndex += Environment.NewLine.Length;
            Field.SelectionLength = 0;
        }
        else
        {
            TakeText();
        }
    }
}
