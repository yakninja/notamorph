using System;
using System.Collections.Generic;
using System.Linq;
using Notamorph.Core;

namespace Notamorph.Patterns;

/// <summary>A repeating cycle of events. Composition computes the cycle once, before querying.</summary>
public sealed class CyclePattern : Pattern
{
    private readonly struct Step
    {
        public TimeRange Range { get; }
        public ControlValues Controls { get; }

        public Step(TimeRange range, ControlValues controls) => (Range, Controls) = (range, controls);
    }

    private readonly Step[] steps;
    private CyclePattern(Step[] steps) => this.steps = steps;

    public static CyclePattern Silence { get; } = new CyclePattern(Array.Empty<Step>());

    public static CyclePattern Atom(ControlValues controls) =>
        new CyclePattern(new[] { new Step(new TimeRange(0, 1), controls ?? throw new ArgumentNullException(nameof(controls))) });

    public static CyclePattern Sequence(params CyclePattern[] patterns)
    {
        if (patterns == null) throw new ArgumentNullException(nameof(patterns));
        var result = new List<Step>();
        for (int slot = 0; slot < patterns.Length; slot++)
        {
            var pattern = patterns[slot] ?? throw new ArgumentException("Empty pattern element.", nameof(patterns));
            foreach (var step in pattern.steps)
            {
                var range = new TimeRange((slot + step.Range.Start) / patterns.Length,
                                          (slot + step.Range.End) / patterns.Length);
                result.Add(new Step(range, step.Controls));
            }
        }
        return new CyclePattern(result.ToArray());
    }

    public static CyclePattern Stack(params CyclePattern[] patterns)
    {
        if (patterns == null) throw new ArgumentNullException(nameof(patterns));
        var result = new List<Step>();
        foreach (var pattern in patterns)
        {
            if (pattern == null) throw new ArgumentException("Empty pattern element.", nameof(patterns));
            result.AddRange(pattern.steps);
        }
        // Stable ordering preserves the order of simultaneous voices in the stack.
        return new CyclePattern(result.OrderBy(step => step.Range.Start).ToArray());
    }

    public override IEnumerable<MusicalEvent> Query(TimeRange range, QueryContext context)
    {
        if (context == null) throw new ArgumentNullException(nameof(context));
        if (range.IsEmpty || steps.Length == 0) yield break;
        for (long cycle = range.Start.Floor(); (MusicalTime)cycle < range.End; cycle++)
        {
            foreach (var step in steps)
            {
                var whole = new TimeRange(cycle + step.Range.Start, cycle + step.Range.End);
                if (whole.TryIntersect(range, out var part))
                    yield return new MusicalEvent(whole, part, context, step.Controls);
            }
        }
    }
}
