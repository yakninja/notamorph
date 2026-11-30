using System;
using System.Globalization;
using System.Numerics;

namespace Notamorph.Core;

/// <summary>An exact position or duration in cycles, stored as a reduced fraction.</summary>
public readonly struct MusicalTime : IEquatable<MusicalTime>, IComparable<MusicalTime>
{
    // This encoding gives default(MusicalTime) its canonical value of 0/1.
    private readonly long denominatorMinusOne;
    public long Numerator { get; }
    public long Denominator => denominatorMinusOne + 1;

    public MusicalTime(long numerator, long denominator = 1)
        : this((BigInteger)numerator, (BigInteger)denominator) { }

    private MusicalTime(BigInteger numerator, BigInteger denominator)
    {
        if (denominator.IsZero)
            throw new DivideByZeroException("Musical time requires a nonzero denominator.");
        var divisor = BigInteger.GreatestCommonDivisor(numerator, denominator) * denominator.Sign;
        Numerator = (long)(numerator / divisor);
        denominatorMinusOne = (long)(denominator / divisor) - 1;
    }

    public long Floor()
    {
        long quotient = Numerator / Denominator;
        return Numerator % Denominator < 0 ? quotient - 1 : quotient;
    }

    public static implicit operator MusicalTime(long value) => new MusicalTime(value);

    public static MusicalTime operator +(MusicalTime a, MusicalTime b) =>
        new MusicalTime((BigInteger)a.Numerator * b.Denominator + (BigInteger)b.Numerator * a.Denominator,
                        (BigInteger)a.Denominator * b.Denominator);
    public static MusicalTime operator -(MusicalTime a, MusicalTime b) =>
        new MusicalTime((BigInteger)a.Numerator * b.Denominator - (BigInteger)b.Numerator * a.Denominator,
                        (BigInteger)a.Denominator * b.Denominator);
    public static MusicalTime operator *(MusicalTime a, MusicalTime b) =>
        new MusicalTime((BigInteger)a.Numerator * b.Numerator, (BigInteger)a.Denominator * b.Denominator);
    public static MusicalTime operator /(MusicalTime a, MusicalTime b) =>
        new MusicalTime((BigInteger)a.Numerator * b.Denominator, (BigInteger)a.Denominator * b.Numerator);

    public int CompareTo(MusicalTime other) =>
        ((BigInteger)Numerator * other.Denominator).CompareTo((BigInteger)other.Numerator * Denominator);

    public bool Equals(MusicalTime other) => Numerator == other.Numerator && Denominator == other.Denominator;
    public override bool Equals(object? other) => other is MusicalTime time && Equals(time);
    public override int GetHashCode() => HashCode.Combine(Numerator, Denominator);
    public static bool operator ==(MusicalTime a, MusicalTime b) => a.Equals(b);
    public static bool operator !=(MusicalTime a, MusicalTime b) => !a.Equals(b);
    public static bool operator <(MusicalTime a, MusicalTime b) => a.CompareTo(b) < 0;
    public static bool operator >(MusicalTime a, MusicalTime b) => a.CompareTo(b) > 0;
    public static bool operator <=(MusicalTime a, MusicalTime b) => a.CompareTo(b) <= 0;
    public static bool operator >=(MusicalTime a, MusicalTime b) => a.CompareTo(b) >= 0;

    public override string ToString() => Denominator == 1
        ? Numerator.ToString(CultureInfo.InvariantCulture)
        : FormattableString.Invariant($"{Numerator}/{Denominator}");
}
