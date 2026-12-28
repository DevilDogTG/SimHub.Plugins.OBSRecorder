using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using DevDogs.ObsRecorder.Core.Profiles;
using SimHub.Plugins.OutputPlugins.Dash.GLCDTemplating;
using SimHub.Plugins.OutputPlugins.Dash.TemplatingCommon;

namespace DevDogs.ObsRecorder;

/// <summary>
/// Asks SimHub's formula engine (docs/adr/ADR-0005). The engine is no documented plugin API, so one that has changed is
/// reported as a formula that does not work and does not take the plugin down. Used from SimHub's update only.
/// </summary>
internal sealed class SimHubFormulas : IFormulas
{
    /// <summary>What to say when the engine gives no reason.</summary>
    private const string NoReason = "SimHub's engine reports an error.";

    /// <summary>How long a formula that failed is left alone: each failure costs an exception.</summary>
    private static readonly TimeSpan _retryAfter = TimeSpan.FromSeconds(1);

    private readonly Dictionary<Formula, Entry> _entries = [];
    private NCalcEngineBase? _engine;
    private string? _error;

    /// <inheritdoc />
    public object? Read(string property) => Evaluate(new Formula($"[{property}]")).Value; // the engine knows short names too

    /// <inheritdoc />
    public (object? Value, string? Error) Evaluate(Formula formula)
    {
        if (!_entries.TryGetValue(formula, out var entry))
        {
            if (_entries.Count > 200)
            {
                _entries.Clear(); // the page asks a half-typed formula at each key
            }

            _entries[formula] = entry = new Entry();
        }

        if (entry.Error is not null && DateTime.UtcNow < entry.RetryAt)
        {
            return (null, entry.Error);
        }

        try
        {
            _error = null;
            var value = Ask(formula, entry);
            if (_error is null)
            {
                entry.Error = null;
                return (value, null);
            }
        }
        catch (Exception ex)
        {
            _error = ex.Message;
        }

        entry.Error = _error is NoReason ? entry.Error ?? _error : _error;
        entry.Compiled = null; // SimHub leaves a formula object that failed alone for 30 seconds; a new one it does not
        entry.RetryAt = DateTime.UtcNow + _retryAfter;
        return (null, entry.Error);
    }

    /// <summary>
    /// Asks SimHub's engine. In its own method, so that an engine without a member used here fails when this is compiled, inside
    /// the caller's <see langword="try"/>.
    /// </summary>
    /// <param name="formula">The formula.</param>
    /// <param name="entry">What is kept of it.</param>
    /// <returns>Its value.</returns>
    [MethodImpl(MethodImplOptions.NoInlining)]
    private object? Ask(Formula formula, Entry entry)
    {
        _engine ??= CreateEngine();
        var compiled = entry.Compiled as ExpressionValue ?? new ExpressionValue(formula.Text, formula.JavaScript ? Interpreter.Javascript : Interpreter.NCalc)
        {
            PreExpression = formula.Setup,
        };
        entry.Compiled = compiled;
        var failures = compiled.ErrorCounter;
        _engine.AllowLogging = entry.Error is null; // it gives the reason only when it logs: once, not at every try
        var value = _engine.ParseValue(compiled, null);
        if (compiled.ErrorCounter > failures)
        {
            _error ??= NoReason;
        }

        return value;
    }

    /// <summary>
    /// Makes an engine that asks for fresh values every time, and in which a formula cannot read files or the network: a
    /// profile may come from someone else, and SimHub allows it unless told otherwise.
    /// </summary>
    /// <returns>The engine.</returns>
    private NCalcEngineBase CreateEngine()
    {
        var engine = new NCalcEngineBase { UseCache = false, AllowFileAndNetworkFunctions = false };
        engine.OnError += (_, e) => _error = Describe(e.Message);
        return engine;
    }

    /// <summary>What the engine says went wrong, short enough for the page.</summary>
    /// <param name="message">Its message: the formula, the reason, and that it waits 30 seconds, which is not so here.</param>
    /// <returns>The reason on one line.</returns>
    private static string Describe(string message)
    {
        const string before = "has generated an error (";
        const string after = "and wont be run again";
        var from = message.IndexOf(before, StringComparison.Ordinal);
        var reason = from < 0 ? message : message.Substring(from + before.Length);
        var to = reason.IndexOf(after, StringComparison.Ordinal);
        reason = string.Join(" ", (to < 0 ? reason : reason.Substring(0, to)).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        reason = to >= 0 && reason.EndsWith(")", StringComparison.Ordinal) ? reason.Substring(0, reason.Length - 1) : reason;
        return reason.Length <= 200 ? reason : reason.Substring(0, 200) + "...";
    }

    /// <summary>
    /// What is kept of a formula between two times.
    /// </summary>
    private sealed class Entry
    {
        /// <summary>Gets or sets SimHub's own object for it.</summary>
        public object? Compiled { get; set; }

        /// <summary>Gets or sets what went wrong the last time.</summary>
        public string? Error { get; set; }

        /// <summary>Gets or sets when it is asked again after that.</summary>
        public DateTime RetryAt { get; set; }
    }
}
