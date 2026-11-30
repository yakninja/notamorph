using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Notamorph.Core;
using Notamorph.Patterns;

namespace Notamorph.Language;

public sealed class ScoreTrack
{
    public string Id { get; }
    internal readonly EventStream<ControlValues> Events;
    internal readonly int Offset;
    internal ScoreTrack(string id, EventStream<ControlValues> events, int offset)
    {
        Id = id; Events = events; Offset = offset;
    }
}

public sealed class Composition
{
    private readonly string source;
    public MusicalTime CyclesPerMinute { get; }
    public IReadOnlyList<ScoreTrack> Tracks { get; }

    internal Composition(string source, MusicalTime tempo, List<ScoreTrack> tracks)
    {
        this.source = source;
        CyclesPerMinute = tempo;
        Tracks = new ReadOnlyCollection<ScoreTrack>(tracks);
    }

    /// <summary>Query overlapping fragments. Only events with HasOnset should trigger a voice.</summary>
    public IReadOnlyList<MusicalEvent> Query(TimeRange range, int seed = 0, int maxEvents = 65536)
        => QueryCandidates(range, seed, maxEvents).Where(e => e.Controls.Conditions.All(c => c.Default != 0)).ToArray();

    /// <summary>Include parameter-gated candidates for the live scheduler to evaluate at their actual onsets.</summary>
    public IReadOnlyList<MusicalEvent> QueryCandidates(TimeRange range, int seed = 0, int maxEvents = 65536)
    {
        if (maxEvents < 1 || maxEvents > 1000000) throw new ArgumentOutOfRangeException(nameof(maxEvents));
        var events = new List<MusicalEvent>();
        var budget = new QueryBudget(Math.Max(4096, maxEvents * 32), seed);
        foreach (var track in Tracks)
        {
            var context = new QueryContext(track.Id);
            try
            {
                track.Events.Query(range, budget, (whole, part, value) =>
                {
                    if (events.Count >= maxEvents) throw new PatternLimitException();
                    events.Add(new MusicalEvent(whole, part, context, value));
                });
            }
            catch (PatternLimitException e) { throw new ScoreException(source, track.Offset, DiagnosticCategory.Limit, e.Message); }
            catch (FormatException e) { throw new ScoreException(source, track.Offset, DiagnosticCategory.Argument, e.Message); }
            catch (ArithmeticException e) { throw new ScoreException(source, track.Offset, DiagnosticCategory.Argument, e.Message); }
            catch (ArgumentOutOfRangeException e) { throw new ScoreException(source, track.Offset, DiagnosticCategory.Argument, e.Message); }
        }
        return events.OrderBy(e => e.Part.Start).ToArray();
    }
}
