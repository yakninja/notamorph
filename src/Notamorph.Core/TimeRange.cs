using System;

namespace Notamorph.Core;

/// <summary>A half-open interval in cycles. Equal endpoints describe an empty query.</summary>
public readonly struct TimeRange : IEquatable<TimeRange>
{
    public MusicalTime Start { get; }
    public MusicalTime End { get; }
    public bool IsEmpty => Start == End;

    public TimeRange(MusicalTime start, MusicalTime end)
    {
        if (end < start) throw new ArgumentOutOfRangeException(nameof(end), "End precedes start.");
        Start = start;
        End = end;
    }

    public bool TryIntersect(TimeRange other, out TimeRange intersection)
    {
        var start = Start >= other.Start ? Start : other.Start;
        var end = End <= other.End ? End : other.End;
        if (start < end)
        {
            intersection = new TimeRange(start, end);
            return true;
        }
        intersection = default;
        return false;
    }

    public bool Equals(TimeRange other) => Start == other.Start && End == other.End;
    public override bool Equals(object? obj) => obj is TimeRange range && Equals(range);
    public override int GetHashCode() => HashCode.Combine(Start, End);
    public override string ToString() => $"[{Start}, {End})";
}
