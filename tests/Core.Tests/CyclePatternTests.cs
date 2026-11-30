using System;
using System.Linq;
using Notamorph.Core;
using Notamorph.Patterns;
using Xunit;

namespace Notamorph.Tests;

public class CyclePatternTests
{
    private static readonly QueryContext Track = new QueryContext("melody");
    private static CyclePattern Note(string pitch) => CyclePattern.Atom(new ControlValues(note: pitch));
    private static readonly CyclePattern Phrase = CyclePattern.Sequence(Note("c4"), Note("d4"), Note("e4"), Note("f4"));

    [Theory]
    [InlineData(1, 2)]
    [InlineData(3, 8)]
    [InlineData(0, 1)]
    [InlineData(1, 1)]
    public void SplittingACyclePreservesEveryOnset(int numerator, int denominator)
    {
        var split = new MusicalTime(numerator, denominator);
        var whole = Phrase.Query(new TimeRange(0, 1), Track).ToArray();
        var pieces = Phrase.Query(new TimeRange(0, split), Track)
            .Concat(Phrase.Query(new TimeRange(split, 1), Track)).ToArray();
        Assert.Equal(new[] { "c4", "d4", "e4", "f4" }, whole.Select(e => e.Controls.Note));
        Assert.Equal(Enumerable.Range(0, 4).Select(i => new MusicalTime(i, 4)), whole.Select(e => e.Whole.Start));
        Assert.Equal(whole.Select(e => (e.Whole, e.Controls, e.TrackId)),
            pieces.Where(e => e.HasOnset).Select(e => (e.Whole, e.Controls, e.TrackId)));
        foreach (var original in whole)
        {
            var fragments = pieces.Where(e => e.Whole.Equals(original.Whole)).Select(e => e.Part).ToArray();
            Assert.Equal(original.Whole.Start, fragments[0].Start);
            Assert.Equal(original.Whole.End, fragments[fragments.Length - 1].End);
            for (int i = 1; i < fragments.Length; i++) Assert.Equal(fragments[i - 1].End, fragments[i].Start);
        }
    }

    [Fact]
    public void HeldNoteReturnsItsWholeAndClippedPartWithoutRetriggering()
    {
        var controls = new ControlValues("d1", "sine", 0.3);
        var part = new TimeRange(new MusicalTime(2, 7), new MusicalTime(3, 7));
        var e = Assert.Single(CyclePattern.Atom(controls).Query(part, Track));
        Assert.Equal(new TimeRange(0, 1), e.Whole);
        Assert.Equal(part, e.Part);
        Assert.False(e.HasOnset);
        Assert.Equal("melody", e.TrackId);
        Assert.Same(controls, e.Controls);
        Assert.Equal("sine", e.Controls.Sound);
        Assert.Equal(0.3, e.Controls.Gain);
    }

    [Fact]
    public void NegativeAndPositiveCyclesMeetAtZero()
    {
        var events = Phrase.Query(new TimeRange(new MusicalTime(-3, 8), new MusicalTime(1, 4)), Track).ToArray();
        Assert.Equal(new[] { "e4", "f4", "c4" }, events.Select(e => e.Controls.Note));
        Assert.Equal(new MusicalTime(-1, 2), events[0].Whole.Start);
        Assert.False(events[0].HasOnset);
        Assert.True(events[1].HasOnset);
        Assert.True(events[2].HasOnset);
    }

    [Fact]
    public void NestedSequencesPreserveRestsAndOrderSimultaneousNotes()
    {
        var nested = CyclePattern.Sequence(Note("a"), CyclePattern.Sequence(CyclePattern.Silence, Note("b")));
        var stack = CyclePattern.Stack(nested, Note("c"));
        var events = stack.Query(new TimeRange(0, 1), Track).ToArray();
        Assert.Equal(new[] { "a", "c", "b" }, events.Select(e => e.Controls.Note));
        Assert.Equal(new TimeRange(0, new MusicalTime(1, 2)), events[0].Whole);
        Assert.Equal(new TimeRange(new MusicalTime(3, 4), 1), events[2].Whole);
        Assert.Empty(stack.Query(new TimeRange(1, 1), Track));
        Assert.Empty(CyclePattern.Sequence().Query(new TimeRange(-1, 2), Track));
        Assert.Empty(CyclePattern.Stack().Query(new TimeRange(-1, 2), Track));
    }

    [Fact]
    public void TripletsRepeatAtExactThirdsAcrossCycles()
    {
        var phrase = CyclePattern.Sequence(Note("a"), CyclePattern.Silence, Note("b"));
        var start = new MusicalTime(-1, 3);
        var end = new MusicalTime(4, 3);
        var events = phrase.Query(new TimeRange(start, end), Track).ToArray();
        Assert.Equal(new[] { "b", "a", "b", "a" }, events.Select(e => e.Controls.Note));
        Assert.Equal(new MusicalTime[] { start, 0, new MusicalTime(2, 3), 1 },
            events.Select(e => e.Whole.Start));
        Assert.All(events, e => Assert.True(e.HasOnset));
        Assert.Equal(end, events[3].Whole.End);
    }

    [Fact]
    public void EmptyEventPartsAndInvalidControlsAreRejected()
    {
        var full = new TimeRange(0, 1);
        var controls = new ControlValues(sound: "bd");
        Assert.Throws<ArgumentOutOfRangeException>(() => new MusicalEvent(full, default, Track, controls));
        Assert.Throws<ArgumentOutOfRangeException>(() => new MusicalEvent(full, new TimeRange(-1, 1), Track, controls));
        Assert.Throws<ArgumentOutOfRangeException>(() => new ControlValues(gain: double.NaN));
        Assert.Throws<ArgumentException>(() => new QueryContext(" "));
    }
}
