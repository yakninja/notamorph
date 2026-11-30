using System;
using System.IO;
using System.Linq;
using Notamorph.Core;
using Notamorph.Language;
using Xunit;

namespace Notamorph.Tests;

public class LanguageTests
{
    private static MusicalEvent[] Events(string source, int end = 1, int seed = 0) =>
        ScoreCompiler.Compile(source).Query(new TimeRange(0, end), seed).ToArray();

    [Fact]
    public void BindingsCommentsTempoAndDisabledTracks()
    {
        var score = ScoreCompiler.Compile("/* lead */ setcpm((72+8*2)/4); let v = -(-0.5)\n" +
            "// mute the drum\n _$: s('bd')\n bass: note(60).sound('sine').gain(v)\n$: s('hh')");
        Assert.Equal(new MusicalTime(22), score.CyclesPerMinute);
        Assert.Equal(new[] { "bass", "#1" }, score.Tracks.Select(t => t.Id));
        var bass = score.Query(new TimeRange(0, 1))[0];
        Assert.Equal("60", bass.Controls.Note);
        Assert.Equal("sine", bass.Controls.Sound);
        Assert.Equal(0.5, bass.Controls.Gain);
    }

    [Fact]
    public void SampleNumbersRestsWeightsAndReplication()
    {
        var row = Events("s('bd:2!2 ~ hh@2')");
        Assert.Equal(new[] { "bd", "bd", "hh" }, row.Select(e => e.Controls.Sound));
        Assert.Equal(2, row[0].Controls.Parameters["n"]);
        Assert.Equal(new MusicalTime(1, 5), row[1].Whole.Start);
        Assert.Equal(new TimeRange(new MusicalTime(3, 5), 1), row[2].Whole);
    }

    [Fact]
    public void NestedAlternationAdvancesOnEachVisitIncludingNegativeCycles()
    {
        var p = ScoreCompiler.Compile("note('<<a4 b4> c5>')");
        var values = p.Query(new TimeRange(-2, 4));
        Assert.Equal(new[] { "b4", "c5", "a4", "c5", "b4", "c5" }, values.Select(e => e.Controls.Note));
    }

    [Fact]
    public void PolyphonyEuclidAndRotation()
    {
        var p = Events("stack(note('[c4,e4]'), s('bd(3,8,1)'))");
        Assert.Equal(new[] { "c4", "e4" }, p.Take(2).Select(e => e.Controls.Note));
        Assert.Equal(new[] { new MusicalTime(1,8), new MusicalTime(1,2), new MusicalTime(7,8) },
            p.Skip(2).Select(e => e.Whole.Start));
    }

    [Fact]
    public void RestrictedLambdaCanTransformEveryOtherCycle()
    {
        var values = Events("let p = s('sd'); beat: p.every(2,p => p.fast(2)); other: p.when(false)", 3);
        Assert.Equal(new MusicalTime[] { 0, new MusicalTime(1,2), 1, 2, new MusicalTime(5,2) },
            values.Select(e => e.Whole.Start));
        Assert.All(values, e => Assert.Equal("beat", e.TrackId));
    }

    [Fact]
    public void SignalsAreSampledAtOriginalOnsetsWhenAQueryCutsANote()
    {
        var score = ScoreCompiler.Compile("note('d4*2').gain(sine.slow(2).range(0,1)).hpf(150)._pianoroll()");
        var note = Assert.Single(score.Query(new TimeRange(new MusicalTime(3,4), 1)));
        Assert.False(note.HasOnset);
        Assert.Equal(1, note.Controls.Gain, 12);
        Assert.Equal(150, note.Controls.Parameters["hpf"]);
    }

    [Fact]
    public void RandomOmissionIsSeededAndPartitionIndependent()
    {
        var p = ScoreCompiler.Compile("s('hh?0.35').fast(32)");
        var split = new MusicalTime(7, 13);
        var full = p.Query(new TimeRange(0, 4), seed: 42).Select(e => e.Whole.Start).ToArray();
        var pieces = p.Query(new TimeRange(0, split), 42).Concat(p.Query(new TimeRange(split, 4), 42))
            .Where(e => e.HasOnset).Select(e => e.Whole.Start);
        Assert.Equal(full, pieces);
        Assert.InRange(full.Length, 1, 127);
        Assert.False(full.SequenceEqual(p.Query(new TimeRange(0, 4), seed: 43).Select(e => e.Whole.Start)));
    }

    [Fact]
    public void GatesSampleTheOriginalOnsetAndNeverResurrectHeldNotes()
    {
        var kept = ScoreCompiler.Compile("s('bd').when('1 0')");
        var dropped = ScoreCompiler.Compile("s('bd').mask('0 1')");
        var tail = new TimeRange(new MusicalTime(1,2), 1);
        Assert.False(Assert.Single(kept.Query(tail)).HasOnset);
        Assert.Empty(dropped.Query(tail));
    }

    [Fact]
    public void AlternatingWeightChangesDurationWhileReplicationAddsOnsets()
    {
        var held = Events("note('<a4@3 c5>')", 4);
        Assert.Equal(new TimeRange(0,3), held[0].Whole);
        Assert.Equal(new TimeRange(3,4), held[1].Whole);
        Assert.Equal(4, Events("note('<a4!3 c5>')", 4).Length);
    }

    [Fact]
    public void ChainedSelectorsReplacePitchSoundAndSampleIndex()
    {
        var e = Assert.Single(Events("s('bd:2').s('hh').note(60)"));
        Assert.Equal("60", e.Controls.Note);
        Assert.Equal("hh", e.Controls.Sound);
        Assert.False(e.Controls.Parameters.ContainsKey("n"));
        Assert.Throws<ScoreException>(() => ScoreCompiler.Compile("note('c99')"));
        Assert.Throws<ScoreException>(() => ScoreCompiler.Compile("note(128)"));
    }

    [Fact]
    public void UnseenCompilesVerbatimAndQueriesAllNineTracks()
    {
        var score = ScoreCompiler.Compile(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "the-unseen.nota")));
        Assert.Equal(new MusicalTime(18), score.CyclesPerMinute);
        Assert.Equal(9, score.Tracks.Count);
        var events = score.Query(new TimeRange(0, 8));
        Assert.Equal(9, events.Select(e => e.TrackId).Distinct().Count());
        Assert.Contains(events, e => e.Controls.Sound == "pink" && e.Controls.Parameters["hpf"] == 150);
        Assert.Contains(events, e => e.Controls.Sound == "triangle" && e.Controls.Parameters["delaytime"] == 0.42);
    }

    [Theory]
    [InlineData("beat: s('bd')\r\n  .missing()", DiagnosticCategory.Name, 2, 4)]
    [InlineData("a: s('a')\na: s('b')", DiagnosticCategory.Name, 2, 1)]
    [InlineData("s('bd').gain(true)", DiagnosticCategory.Type, 1, 9)]
    [InlineData("s('bd').gain()", DiagnosticCategory.Argument, 1, 9)]
    [InlineData("setcpm(1/0)", DiagnosticCategory.Argument, 1, 9)]
    [InlineData("note('c4 wrong')", DiagnosticCategory.MiniNotation, 1, 10)]
    [InlineData("s('bd(4,2)')", DiagnosticCategory.MiniNotation, 1, 11)]
    [InlineData("/* no end", DiagnosticCategory.Syntax, 1, 1)]
    [InlineData("let gain = 1\n$", DiagnosticCategory.Name, 2, 1)]
    public void DiagnosticsIdentifySourcePosition(string source, DiagnosticCategory category, int line, int column)
    {
        var error = Assert.Throws<ScoreException>(() => ScoreCompiler.Compile(source));
        Assert.Equal((category, line, column), (error.Category, error.Line, error.Column));
    }

    [Fact]
    public void InvalidEditsPreserveLastSuccessfullyCompiledScore()
    {
        var score = ScoreCompiler.Compile("s('hh')");
        Assert.Throws<ScoreException>(() => score = ScoreCompiler.Compile("s('broken'"));
        Assert.Equal("hh", Assert.Single(score.Query(new TimeRange(0,1))).Controls.Sound);
    }

    [Theory]
    [InlineData("setbpm(148)", 37)]
    [InlineData("setcps(0.5)", 30)]
    [InlineData("setcpm(12) setbpm(80)", 20)]
    public void TempoUnitsProduceExactCyclesPerMinute(string program, int expected) =>
        Assert.Equal(new MusicalTime(expected), ScoreCompiler.Compile(program).CyclesPerMinute);

    [Fact]
    public void CompositionFunctionsPlaceEventsInTheCorrectCycles()
    {
        var slow = Events("cat(s('bd'),silence(),s('hh'))", 4);
        Assert.Equal(new MusicalTime[] { 0, 2, 3 }, slow.Select(e => e.Whole.Start));
        var fast = Events("fastcat(s('bd'),silence,s('hh'))");
        Assert.Equal(new MusicalTime[] { 0, new MusicalTime(2,3) }, fast.Select(e => e.Whole.Start));
    }

    [Fact]
    public void RegistryChecksPlacementAndArgumentCountBeforeEvaluation()
    {
        Assert.Equal(1, FunctionRegistry.Find(FunctionTarget.Pattern, "release")!.Arity);
        Assert.Null(FunctionRegistry.Find(FunctionTarget.Standalone, "release"));
        var misplaced = Assert.Throws<ScoreException>(() => ScoreCompiler.Compile("let speed = setcpm(30)"));
        Assert.Contains("setcpm", misplaced.Message);
        var wrong = Assert.Throws<ScoreException>(() => ScoreCompiler.Compile("s('bd').delaytime(1,2)"));
        Assert.Equal(DiagnosticCategory.Argument, wrong.Category);
    }

    [Fact]
    public void ExhaustionIsBoundedEvenForAnEmptyResult()
    {
        Assert.Equal(DiagnosticCategory.Limit, Assert.Throws<ScoreException>(
            () => ScoreCompiler.Compile(new string(' ', 65537))).Category);
        Assert.Equal(DiagnosticCategory.Limit, Assert.Throws<ScoreException>(
            () => ScoreCompiler.Compile(new string('(', 100) + "1" + new string(')', 100))).Category);
        Assert.Equal(DiagnosticCategory.Limit, Assert.Throws<ScoreException>(
            () => ScoreCompiler.Compile("s('hh*128')").Query(new TimeRange(0,1), maxEvents: 3)).Category);
        Assert.Equal(DiagnosticCategory.Limit, Assert.Throws<ScoreException>(
            () => ScoreCompiler.Compile("s('hh?1')").Query(new TimeRange(0,10000), maxEvents: 3)).Category);
    }
}
