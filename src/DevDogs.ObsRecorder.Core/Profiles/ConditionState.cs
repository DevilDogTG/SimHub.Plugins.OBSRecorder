using System;
using System.Collections.Generic;
using System.Linq;
using DevDogs.ObsRecorder.Core.Recording;

namespace DevDogs.ObsRecorder.Core.Profiles;

/// <summary>
/// How a condition of a profile stands, from one look to the next. Not thread-safe; one caller updates it.
/// </summary>
internal sealed class ConditionState
{
    private readonly bool _always;
    private readonly string _clockName;
    private readonly TimeSpan _seconds;
    private readonly Condition _when;
    private double? _clock;
    private DateTime? _clockMovedAt;
    private DateTime? _endedAt;
    private DateTime? _activeUntil;
    private bool? _saidBefore;

    /// <summary>
    /// Initializes a new instance of the <see cref="ConditionState"/> class.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <param name="before">
    /// The states of the profile before. One with the same formula or clock hands on what it knows: a value may be gone just now.
    /// </param>
    /// <param name="goesOnSince">Since when nothing pauses the recording; <see langword="null"/> while something does.</param>
    /// <param name="clockMovedAt">When a clock that is new counts as having moved; <see langword="null"/> for not yet.</param>
    public ConditionState(
        ProfileCondition condition,
        IReadOnlyCollection<ConditionState> before,
        DateTime? goesOnSince,
        DateTime? clockMovedAt)
    {
        _always = condition.Always;
        _clockName = condition.StandsStill.Trim();
        _seconds = Span(condition);
        var sameFormula = before.FirstOrDefault(s => s._when.Formula == condition.When);
        _when = sameFormula?._when ?? new Condition(condition.When);
        IsNewFormula = sameFormula is null;
        var sameClock = _clockName.Length > 0 ? before.FirstOrDefault(s => s._clockName == _clockName) : null;
        (_clock, _clockMovedAt) = sameClock is null ? (null, clockMovedAt) : (sameClock._clock, sameClock._clockMovedAt);
        _endedAt = goesOnSince;
    }

    /// <summary>Gets a value indicating whether no condition of the profile before had this formula.</summary>
    public bool IsNewFormula { get; }

    /// <summary>Gets a value indicating whether the condition holds.</summary>
    public bool Holds { get; private set; }

    /// <summary>Gets a value indicating whether it holds, or did an instant ago: menus and loading let a paused game run for a moment.</summary>
    public bool HoldsOrJustDid { get; private set; }

    /// <summary>Gets a value indicating whether its clock moved at the last look.</summary>
    public bool ClockMoved { get; private set; }

    /// <summary>Gets the clock's value, as SimHub has it.</summary>
    public object? Clock { get; private set; }

    /// <summary>Gets why its formula has no answer.</summary>
    public string? Problem => _when.Problem;

    /// <summary>
    /// Whether it is the state of a condition, whatever that is called and does.
    /// </summary>
    /// <param name="condition">The condition.</param>
    /// <returns><see langword="true"/> when both ask the same.</returns>
    public bool IsOf(ProfileCondition condition) => _always == condition.Always
        && _when.Formula == condition.When
        && _clockName == condition.StandsStill.Trim()
        && _seconds == Span(condition);

    /// <summary>
    /// Lets the formula say something until it has an answer of its own.
    /// </summary>
    /// <param name="yes">What it says.</param>
    /// <param name="now">The current time.</param>
    public void StartFrom(bool yes, DateTime now)
    {
        if (_seconds == TimeSpan.Zero)
        {
            _when.StartFrom(yes, now);
        }
    }

    /// <summary>
    /// Takes one look.
    /// </summary>
    /// <param name="formulas">SimHub's formula engine.</param>
    /// <param name="now">The time of the look.</param>
    public void Look(IFormulas formulas, DateTime now)
    {
        Clock = _clockName.Length > 0 ? formulas.Read(_clockName) : null;
        var standsStill = _clockName.Length > 0 && StandsStill(SimHubValue.Number(Clock), now);
        var says = _when.Ask(formulas, now);
        Holds = _always || standsStill || (_seconds > TimeSpan.Zero ? HasJustBegun(says, now) : says);
        _endedAt = Holds ? null : _endedAt ?? now;
        HoldsOrJustDid = _endedAt is not { } ended || now - ended < ProfileTracker.ResumeAfter;
    }

    /// <summary>For how long a condition is active each time.</summary>
    /// <param name="condition">The condition.</param>
    /// <returns>The time; zero for as long as its formula says yes.</returns>
    private static TimeSpan Span(ProfileCondition condition) => TimeSpan.FromSeconds(Math.Min(Math.Max(condition.Seconds, 0), 86400));

    /// <summary>
    /// Whether the formula began to say yes no longer ago than the condition's seconds. The first answer is no beginning: a value
    /// that was there before SimHub started is not news.
    /// </summary>
    /// <param name="says">What the formula says.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> while the condition is active.</returns>
    private bool HasJustBegun(bool says, DateTime now)
    {
        if (says && _saidBefore == false)
        {
            _activeUntil = now + _seconds;
        }

        _saidBefore = _when.Known ? says : _saidBefore;
        return now < _activeUntil;
    }

    /// <summary>
    /// Whether the clock stands still. Until it was seen to move it does; any change counts as a move, a lower value after a
    /// game switch too.
    /// </summary>
    /// <param name="clock">The clock.</param>
    /// <param name="now">The current time.</param>
    /// <returns><see langword="true"/> when it stands still.</returns>
    private bool StandsStill(double? clock, DateTime now)
    {
        ClockMoved = clock is > 0 && _clock is not null && clock != _clock;
        _clock = clock is > 0 ? clock : _clock;
        _clockMovedAt = ClockMoved ? now : _clockMovedAt;
        return _clockMovedAt is not { } at || now - at > ProfileTracker.PauseAfter;
    }
}
