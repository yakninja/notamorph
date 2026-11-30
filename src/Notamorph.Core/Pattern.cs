using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;

namespace Notamorph.Core;

public sealed class ControlValues
{
    public string? Note { get; }
    public string? Sound { get; }
    public string? Bank { get; private set; }
    public ControlValues WithBank(string bank) { var copy = Copy(); copy.Bank = bank; return copy; }
    public double Gain { get; }
    public bool ShowInPianoRoll { get; }

    private static readonly IReadOnlyDictionary<string, double> Empty =
        new ReadOnlyDictionary<string, double>(new Dictionary<string, double>());
    private static readonly IReadOnlyDictionary<string, ParameterSignal> NoSignals =
        new ReadOnlyDictionary<string, ParameterSignal>(new Dictionary<string, ParameterSignal>());
    public IReadOnlyDictionary<string, double> Parameters { get; }
    public IReadOnlyDictionary<string, ParameterSignal> LiveControls { get; }
    public IReadOnlyList<ParameterSignal> Conditions { get; }

    public ControlValues WithPianoRoll() => Copy(pianoRoll: true);
    public ControlValues WithNote(string note) => Copy(note: note);
    public ControlValues WithSound(string sound) => WithoutIndex().Copy(sound: sound);
    public ControlValues WithoutIndex()
    {
        if (!Parameters.ContainsKey("n")) return this;
        var values = new Dictionary<string, double>(Parameters);
        values.Remove("n");
        return Copy(parameters: new ReadOnlyDictionary<string, double>(values));
    }

    public ControlValues When(ParameterSignal signal)
    {
        var conditions = new List<ParameterSignal>(Conditions) { signal };
        return Copy(conditions: conditions.AsReadOnly());
    }

    public ControlValues WithLiveControl(string name, ParameterSignal signal)
    {
        var values = new Dictionary<string, ParameterSignal>(LiveControls) { [name] = signal };
        return WithNumber(name, signal.Default).Copy(live: new ReadOnlyDictionary<string, ParameterSignal>(values));
    }

    public ControlValues WithNumber(string name, double value)
    {
        if (!double.IsFinite(value)) throw new ArgumentOutOfRangeException(nameof(value));
        var live = LiveControls;
        if (live.ContainsKey(name))
        {
            var remaining = new Dictionary<string, ParameterSignal>(live);
            remaining.Remove(name);
            live = new ReadOnlyDictionary<string, ParameterSignal>(remaining);
        }
        if (name == "gain") return Copy(gain: value, live: live);
        var values = new Dictionary<string, double>(Parameters) { [name] = value };
        return Copy(parameters: new ReadOnlyDictionary<string, double>(values), live: live);
    }

    public ControlValues(string? note = null, string? sound = null, double gain = 1)
        : this(note, sound, gain, Empty, false, NoSignals, Array.Empty<ParameterSignal>()) { }

    private ControlValues Copy(string? note = null, string? sound = null, double? gain = null,
        IReadOnlyDictionary<string, double>? parameters = null, bool? pianoRoll = null,
        IReadOnlyDictionary<string, ParameterSignal>? live = null, IReadOnlyList<ParameterSignal>? conditions = null) =>
        new ControlValues(note ?? Note, sound ?? Sound, gain ?? Gain, parameters ?? Parameters, pianoRoll ?? ShowInPianoRoll,
            live ?? LiveControls, conditions ?? Conditions) { Bank = Bank };

    private ControlValues(string? note, string? sound, double gain, IReadOnlyDictionary<string, double> parameters,
        bool pianoRoll, IReadOnlyDictionary<string, ParameterSignal> live, IReadOnlyList<ParameterSignal> conditions)
    {
        if (!double.IsFinite(gain) || gain < 0) throw new ArgumentOutOfRangeException(nameof(gain));
        Note = note; Sound = sound; Gain = gain; Parameters = parameters;
        ShowInPianoRoll = pianoRoll; LiveControls = live; Conditions = conditions;
    }
}

public sealed class QueryContext
{
    public string TrackId { get; }

    public QueryContext(string trackId)
    {
        if (string.IsNullOrWhiteSpace(trackId)) throw new ArgumentException("A track ID is required.", nameof(trackId));
        TrackId = trackId;
    }
}

public readonly struct MusicalEvent
{
    public TimeRange Whole { get; }
    public TimeRange Part { get; }
    public string TrackId { get; }
    public ControlValues Controls { get; }
    public bool HasOnset => !Part.IsEmpty && Part.Start == Whole.Start;

    public MusicalEvent(TimeRange whole, TimeRange part, QueryContext context, ControlValues controls)
    {
        if (part.IsEmpty || part.Start < whole.Start || part.End > whole.End)
            throw new ArgumentOutOfRangeException(nameof(part), "The event part must lie inside its full interval.");
        Whole = whole;
        Part = part;
        TrackId = (context ?? throw new ArgumentNullException(nameof(context))).TrackId;
        Controls = controls ?? throw new ArgumentNullException(nameof(controls));
    }
}

public abstract class Pattern
{
    /// <summary>Return events overlapping the query, including notes already sounding at its start.</summary>
    public abstract IEnumerable<MusicalEvent> Query(TimeRange range, QueryContext context);
}
