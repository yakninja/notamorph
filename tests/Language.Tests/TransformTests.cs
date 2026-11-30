using System.Linq;
using Notamorph.Core;
using Notamorph.Language;
using Xunit;

namespace Notamorph.Tests;

public class TransformTests
{
    static MusicalEvent[] Events(string code) => ScoreCompiler.Compile(code).Query(new TimeRange(0,1)).ToArray();

    [Theory]
    [InlineData("major",4)] [InlineData("minor",3)] [InlineData("harmonic minor",3)]
    [InlineData("phrygian",3)] [InlineData("phrygian dominant",4)] [InlineData("dorian",3)]
    [InlineData("locrian",3)] [InlineData("chromatic",2)] [InlineData("major pentatonic",4)] [InlineData("minor pentatonic",5)]
    public void ScaleConsumesIndexAndTransposes(string scale,int interval)
    {
        var e = Assert.Single(Events("n(1).add(3).div(2).scale('d3:"+scale+"').transpose(12)"));
        Assert.Equal((62+interval).ToString(),e.Controls.Note);
        Assert.False(e.Controls.Parameters.ContainsKey("n"));
        Assert.Equal("59",Assert.Single(Events("n(-1).scale('major')")).Controls.Note);
    }

    [Fact]
    public void ScalarArithmeticPreservesHeldDurationAndConsumesStandaloneMidiIndex()
    {
        var score = ScoreCompiler.Compile("n(60).slow(2).transpose(2)");
        var e = Assert.Single(score.Query(new TimeRange(0,2)));
        Assert.Equal(new TimeRange(0,2),e.Whole);
        Assert.Equal("62",e.Controls.Note);
        Assert.False(e.Controls.Parameters.ContainsKey("n"));
        Assert.Throws<ScoreException>(()=>ScoreCompiler.Compile("n(1).div(0)"));
    }

    [Fact]
    public void ShiftReverseAndStructurePreserveExactBoundaries()
    {
        var score = ScoreCompiler.Compile("note('c4 d4').rev().late(1/4).early(1/8)");
        var events = score.Query(new TimeRange(-1,1));
        var e = Assert.Single(events,x=>x.Whole.Start == new MusicalTime(1,8));
        Assert.Equal("d4",e.Controls.Note);
        var clipped = Assert.Single(score.Query(new TimeRange(new MusicalTime(1,4),new MusicalTime(1,2))));
        Assert.Equal(e.Whole,clipped.Whole);
        var structured = Events("note('c4 d4').struct('t f f t')");
        Assert.Equal(new[]{"c4","d4"},structured.Select(x=>x.Controls.Note));
        Assert.Equal(new MusicalTime(3,4),structured[1].Whole.Start);
        Assert.Equal(Events("s('bd(3,8,1)')").Select(x=>x.Whole),Events("s('bd').euclid(3,8,1)").Select(x=>x.Whole));
    }

    [Theory]
    [InlineData("cosine",1,0)] [InlineData("triangle",0,1)]
    [InlineData("square",1,0)] [InlineData("saw",0,0.5)]
    public void PeriodicSignalsAndArithmetic(string signal,double first,double half)
    {
        var events = Events("s('hh*2').gain("+signal+".mul(2).sub(0).div(2).add(0))");
        Assert.Equal(first,events[0].Controls.Gain,12);
        Assert.Equal(half,events[1].Controls.Gain,12);
    }

    [Fact]
    public void DegradationUsesSeedAndIsIndependentOfQueryWindows()
    {
        var score = ScoreCompiler.Compile("s('hh*32').degrade()");
        var whole = new TimeRange(0,2);
        var starts = score.Query(whole,713).Select(x=>x.Whole.Start).ToArray();
        Assert.InRange(starts.Length,1,63);
        Assert.False(starts.SequenceEqual(score.Query(whole,714).Select(x=>x.Whole.Start)));
        Assert.Equal(starts.Where(x=>x>=1),score.Query(new TimeRange(1,2),713).Select(x=>x.Whole.Start));
        Assert.Empty(Events("s('hh').degradeBy(1)"));
    }
}
