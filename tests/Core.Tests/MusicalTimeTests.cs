using System;
using Notamorph.Core;
using Xunit;

namespace Notamorph.Tests;

public class MusicalTimeTests
{
    [Fact]
    public void FractionsHaveOneRepresentationIncludingDefaultZero()
    {
        var half = new MusicalTime(-6, -12);
        Assert.Equal(new MusicalTime(1, 2), half);
        Assert.Equal(new MusicalTime(1, 2).GetHashCode(), half.GetHashCode());
        Assert.Equal("1/2", half.ToString());
        Assert.Equal(new MusicalTime(0, long.MinValue), default(MusicalTime));
        Assert.Equal(1, default(MusicalTime).Denominator);
        Assert.Equal(new MusicalTime(1), new MusicalTime(long.MinValue, long.MinValue));
    }

    [Theory]
    [InlineData(-5, 4, -2)]
    [InlineData(-4, 4, -1)]
    [InlineData(-1, 4, -1)]
    [InlineData(3, 4, 0)]
    [InlineData(long.MinValue, 1, long.MinValue)]
    public void FloorSelectsTheContainingCycle(long n, long d, long cycle) =>
        Assert.Equal(cycle, new MusicalTime(n, d).Floor());

    [Fact]
    public void ArithmeticAndComparisonPreserveExactValues()
    {
        var third = new MusicalTime(1, 3);
        Assert.Equal(new MusicalTime(5, 6), third + new MusicalTime(1, 2));
        Assert.Equal(new MusicalTime(-1, 6), third - new MusicalTime(1, 2));
        var large = new MusicalTime(long.MaxValue, long.MaxValue - 1);
        Assert.True(large > new MusicalTime(long.MaxValue - 1, long.MaxValue));
        Assert.Equal(new MusicalTime(1), large / large);
        Assert.Equal(new MusicalTime(1), large * new MusicalTime(long.MaxValue - 1, long.MaxValue));
        Assert.Equal(new MusicalTime(2, long.MaxValue), new MusicalTime(1, long.MaxValue) + new MusicalTime(1, long.MaxValue));
    }

    [Fact]
    public void UnrepresentableResultsAndZeroDivisorsAreRejected()
    {
        Assert.Throws<OverflowException>(() => new MusicalTime(long.MinValue, -1));
        Assert.Throws<OverflowException>(() => new MusicalTime(1, long.MinValue));
        Assert.Throws<OverflowException>(() => new MusicalTime(long.MaxValue) + 1);
        Assert.Throws<DivideByZeroException>(() => new MusicalTime(1, 0));
        Assert.Throws<DivideByZeroException>(() => new MusicalTime(1) / 0);
    }

    [Fact]
    public void HalfOpenRangesPreserveExactIntersections()
    {
        Assert.Throws<ArgumentOutOfRangeException>(() => new TimeRange(1, 0));
        var range = new TimeRange(-1, 1);
        Assert.False(range.TryIntersect(new TimeRange(1, 2), out _));
        Assert.False(range.TryIntersect(new TimeRange(0, 0), out _));
        Assert.True(range.TryIntersect(new TimeRange(0, 2), out var part));
        Assert.Equal(new TimeRange(0, 1), part);
    }
}
