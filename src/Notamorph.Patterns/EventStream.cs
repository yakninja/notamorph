using System;
using System.Collections.Generic;
using System.Linq;
using Notamorph.Core;

namespace Notamorph.Patterns;

public sealed class PatternLimitException : Exception
{
    public PatternLimitException() : base("Pattern query exceeds its work or nesting limit.") { }
}

public sealed class QueryBudget
{
    private int remaining;
    private int depth;
    public int Seed { get; }
    public QueryBudget(int work, int seed)
    {
        if (work < 1) throw new ArgumentOutOfRangeException(nameof(work));
        remaining = work;
        Seed = seed;
    }
    internal void Step()
    {
        if (--remaining < 0) throw new PatternLimitException();
    }
    internal void Enter()
    {
        Step();
        if (++depth > 128) throw new PatternLimitException();
    }
    internal void Leave() => depth--;
}

public delegate void Emit<T>(TimeRange whole, TimeRange part, T value);

/// <summary>Pure range queries. A single budget is shared by nested streams and all their outputs.</summary>
public sealed class EventStream<T>
{
    private readonly Action<TimeRange, QueryBudget, Emit<T>> render;
    private EventStream(Action<TimeRange, QueryBudget, Emit<T>> render) => this.render = render;

    public void Query(TimeRange range, QueryBudget budget, Emit<T> emit)
    {
        if (range.IsEmpty) return;
        budget.Enter();
        try { render(range, budget, emit); }
        finally { budget.Leave(); }
    }

    public static EventStream<T> Silence { get; } = new EventStream<T>((q, b, emit) => { });

    private static void Cycles(TimeRange query, QueryBudget budget, Action<long, TimeRange> visit)
    {
        for (long cycle = query.Start.Floor(); (MusicalTime)cycle < query.End; cycle++)
        {
            budget.Step();
            var whole = new TimeRange(cycle, checked(cycle + 1));
            if (whole.TryIntersect(query, out var part)) visit(cycle, part);
        }
    }

    public static EventStream<T> Atom(T value) => new EventStream<T>((q, b, emit) =>
        Cycles(q, b, (cycle, part) => emit(new TimeRange(cycle, checked(cycle + 1)), part, value)));

    public EventStream<U> Map<U>(Func<T, MusicalTime, int, U> map) =>
        new EventStream<U>((q, b, emit) => Query(q, b, (w, p, v) => emit(w, p, map(v, w.Start, b.Seed))));

    public EventStream<T> Where(Func<T, MusicalTime, int, bool> predicate) =>
        new EventStream<T>((q, b, emit) => Query(q, b, (w, p, v) =>
        {
            if (predicate(v, w.Start, b.Seed)) emit(w, p, v);
        }));

    public EventStream<T> Bind<U>(EventStream<U> control, Func<T, U, T> combine) =>
        new EventStream<T>((q, b, emit) => Query(q, b, (w, p, v) =>
            control.Query(p, b, (_, intersection, value) => emit(w, intersection, combine(v, value)))));

    public EventStream<T> GateAtOnset(EventStream<double> condition) =>
        new EventStream<T>((q, b, emit) => Query(q, b, (w, p, v) =>
        {
            // Sample the whole event's original onset even when this query only sees its tail.
            MusicalTime nextCycle = checked(w.Start.Floor() + 1);
            var window = new TimeRange(w.Start, w.End < nextCycle ? w.End : nextCycle);
            bool enabled = false;
            condition.Query(window, b, (_, sample, value) =>
            {
                if (sample.Start == w.Start && value != 0) enabled = true;
            });
            if (enabled) emit(w, p, v);
        }));

    // Transform both the queried interval and the returned full and partial intervals.
    private static TimeRange Affine(TimeRange r, MusicalTime scale, MusicalTime offset) =>
        new TimeRange(r.Start * scale + offset, r.End * scale + offset);

    public EventStream<T> Fast(MusicalTime factor)
    {
        if (factor <= 0) throw new ArgumentOutOfRangeException(nameof(factor));
        var inverse = 1 / factor;
        return new EventStream<T>((q, b, emit) =>
            Query(Affine(q, factor, 0), b, (w, p, v) => emit(Affine(w, inverse, 0), Affine(p, inverse, 0), v)));
    }

    public EventStream<T> Late(MusicalTime offset) => new((q, b, emit) =>
        Query(Affine(q, 1, 0-offset), b, (w,p,v) => emit(Affine(w,1,offset), Affine(p,1,offset), v)));

    public EventStream<T> Reverse() => new((q,b,emit) => Cycles(q,b,(cycle,piece) =>
    {
        var window = new TimeRange(cycle, checked(cycle+1));
        TimeRange Mirror(TimeRange r) => new(cycle + (window.End-r.End), cycle + (window.End-r.Start));
        Query(Mirror(piece), b, (whole,part,value) =>
        {
            if (whole.TryIntersect(window, out var clipped)) emit(Mirror(clipped), Mirror(part), value);
        });
    }));

    public EventStream<T> Structure(EventStream<double> rhythm) => new((q,b,emit) =>
        rhythm.Query(q,b,(whole,part,enabled) =>
        {
            if (enabled == 0) return;
            var next = (MusicalTime)checked(whole.Start.Floor()+1);
            Query(new TimeRange(whole.Start, whole.End < next ? whole.End : next), b, (_,p,v) =>
            {
                if (p.Start == whole.Start) emit(whole,part,v);
            });
        }));

    public EventStream<T> Euclid(int pulses, int steps, int rotation)
    {
        if (steps < 1 || steps > 4096 || pulses < 0 || pulses > steps) throw new ArgumentOutOfRangeException(nameof(steps));
        var slots = new (EventStream<T>, int)[steps];
        for (int i = 0; i < steps; i++)
        {
            int shifted = (i + steps - rotation % steps) % steps;
            slots[i] = (shifted * pulses % steps < pulses ? this : Silence, 1);
        }
        return Sequence(slots);
    }

    public static EventStream<T> Stack(IEnumerable<EventStream<T>> children)
    {
        var streams = children.ToArray();
        return new EventStream<T>((q, b, emit) =>
        {
            foreach (var child in streams) child.Query(q, b, emit);
        });
    }

    public static EventStream<T> Sequence(IReadOnlyList<(EventStream<T> Stream, int Weight)> children)
    {
        if (children.Count == 0) return Silence;
        int total = children.Sum(x => x.Weight);
        var slots = new List<(EventStream<T> Stream, MusicalTime Offset, MusicalTime Width)>();
        int offset = 0;
        foreach (var child in children)
        {
            if (child.Weight < 1) throw new ArgumentOutOfRangeException(nameof(children));
            slots.Add((child.Stream, new MusicalTime(offset, total), new MusicalTime(child.Weight, total)));
            offset += child.Weight;
        }
        return new EventStream<T>((q, b, emit) => Cycles(q, b, (cycle, piece) =>
        {
            foreach (var slot in slots)
            {
                b.Step();
                var start = cycle + slot.Offset;
                var window = new TimeRange(start, start + slot.Width);
                if (!window.TryIntersect(piece, out var part)) continue;
                // A nested child gets one full local cycle inside its slot.
                var local = new TimeRange(cycle + (part.Start - start) / slot.Width,
                                          cycle + (part.End - start) / slot.Width);
                var shift = start - cycle * slot.Width;
                slot.Stream.Query(local, b, (w, p, v) =>
                {
                    if (Affine(w, slot.Width, shift).TryIntersect(window, out var whole))
                        emit(whole, Affine(p, slot.Width, shift), v);
                });
            }
        }));
    }

    public static EventStream<T> Alternate(IEnumerable<EventStream<T>> patterns)
    {
        var children = patterns.ToArray();
        if (children.Length == 0) return Silence;
        return new EventStream<T>((q, b, emit) => Cycles(q, b, (cycle, p) =>
        {
            int index = (int)(cycle % children.Length);
            if (index < 0) index += children.Length;
            long localCycle = new MusicalTime(cycle, children.Length).Floor();
            MusicalTime shift = (MusicalTime)cycle - localCycle;
            children[index].Query(Affine(p, 1, 0 - shift), b, (w, part, v) =>
            {
                if (Affine(w, 1, shift).TryIntersect(new TimeRange(cycle, checked(cycle + 1)), out var whole))
                    emit(whole, Affine(part, 1, shift), v);
            });
        }));
    }

    public EventStream<T> Every(int period, EventStream<T> transformed)
    {
        if (period <= 0) throw new ArgumentOutOfRangeException(nameof(period));
        if (transformed == null) throw new ArgumentNullException(nameof(transformed));
        return new EventStream<T>((q, b, emit) => Cycles(q, b, (cycle, part) =>
            (cycle % period == 0 ? transformed : this).Query(part, b, emit)));
    }

    public static double RandomAt(MusicalTime time, int seed, int salt)
    {
        unchecked
        {
            ulong x = (ulong)time.Numerator * 0x9e3779b97f4a7c15UL ^ (ulong)time.Denominator;
            x ^= ((ulong)(uint)seed << 32) | (uint)salt;
            x = (x ^ (x >> 30)) * 0xbf58476d1ce4e5b9UL;
            x = (x ^ (x >> 27)) * 0x94d049bb133111ebUL;
            ulong bits = (x ^ (x >> 31)) >> 11;
            return bits * (1.0 / 9007199254740992.0);
        }
    }
}
