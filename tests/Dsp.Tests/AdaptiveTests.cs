using System;
using System.IO;
using System.Linq;
using Notamorph.Core;
using Notamorph.Dsp;
using Notamorph.Language;
using Notamorph.Runtime;
using Xunit;

namespace Notamorph.Dsp.Tests;

[Collection("DSP rendering")]
public class AdaptiveTests
{
    const int Rate = 48000;
    static string Reference => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "adaptive-the-unseen.nota"));
    static ScoreRenderer Make(string source, int frames = Rate * 8) => new(ScoreCompiler.Compile(source), Rate, frames);

    static void Advance(ScoreRenderer r, int until, int block = 256)
    {
        var pcm = new float[block * 2];
        while (r.Position < until) r.Render(pcm.AsSpan(0, Math.Min(block, until - r.Position) * 2));
    }

    [Theory]
    [InlineData(127, 80000, 100000)]
    [InlineData(2048, 80000, 100000)]
    [InlineData(333, 83200, 110000)] // Danger is exactly 0.7 at the 100000-frame candidate.
    public void ReferenceChangesHeldVoicesAndTestsTheGateOnlyAtOnsets(int block, int step, int chase)
    {
        var music = Make(Reference);
        Advance(music, step, block);
        Assert.Equal(step, music.SetParameter("danger", 1));
        Advance(music, step + 12000, block);
        Assert.True(music.TryGetHeldControls("drone", out double gain, out _));
        Assert.Equal(0.30, gain, 12);
        Assert.True(music.TryGetHeldControls("texture", out _, out double cutoff));
        Assert.Equal(375, cutoff, 12);
        Assert.Equal(1, music.Onsets("drone"));
        Advance(music, chase, block);
        Assert.Equal(0, music.Onsets("chase"));
        Advance(music, chase + 1, block);
        Assert.Equal(chase, music.LastOnset("chase"));
        Advance(music, Math.Max(music.Position, step + 24000), block);
        Assert.True(music.TryGetHeldControls("drone", out gain, out _));
        Assert.Equal(0.45, gain, 12);
    }

    [Fact]
    public void RetargetAndRepeatDuringReleasePreservePhaseAndRamp()
    {
        const string stem = "setcpm(60)\nlet d=param('danger',0).smooth(0.5)\na: s('sine ~').freq(1000).pan(0).attack(0).release(1)";
        var mod = Make(stem + ".gain(d.range(0.2,0.6))");
        var dry = Make(stem + ".gain(0.5)");
        Advance(mod, 24001); Advance(dry, 24001);
        mod.SetParameter("danger", 1);
        Advance(mod, 36001); Advance(dry, 36001);
        mod.SetParameter("danger", 1);
        Advance(mod, 42001); Advance(dry, 42001);
        Assert.True(mod.TryGetHeldControls("a", out double gain, out _));
        Assert.Equal(0.5, gain, 12);
        mod.SetParameter("danger", 0);
        var actual = new float[2048]; var baseline = new float[2048];
        mod.Render(actual); dry.Render(baseline);
        for (int f = 0; f < 1024; f++)
            Assert.InRange(Math.Abs(actual[f*2] - baseline[f*2] * ((0.5 - 0.3*f/24000) / 0.5)), 0, 1e-6);
        Assert.Equal(1, mod.Onsets("a"));
    }

    [Fact]
    public void ComparisonsClampOverridesAndDefaults()
    {
        const string source = "let d=param('x',-1).clamp(0,1).smooth(0)\na: s('hh*4').when(d.eq(0)).when(d.lt(1))\nb: s('bd*4').when(d.gt(0))\nc: s('sine').gain(d).gain(0.25)";
        var score = ScoreCompiler.Compile(source);
        Assert.DoesNotContain(score.Query(new TimeRange(0,1)), e => e.TrackId == "b");
        var r = new ScoreRenderer(score, Rate, 96000);
        Advance(r, 1); r.SetParameter("x", 9); Advance(r, 24001);
        Assert.Equal(1, r.Onsets("a")); Assert.Equal(1, r.Onsets("b"));
        Assert.True(r.TryGetHeldControls("c", out double gain, out _)); Assert.Equal(0.25, gain);
        Assert.Throws<ScoreException>(() => ScoreCompiler.Compile("let d=param('x',0).smooth(-1)"));
    }

    [Theory]
    [InlineData(ApplyMode.Immediate, 1000)]
    [InlineData(ApplyMode.NextBeat, 12000)]
    [InlineData(ApplyMode.NextCycle, 48000)]
    [InlineData(ApplyMode.NextBar, 48000)]
    public void ReloadReportsBoundaryAndFailedEditPreservesPendingScore(ApplyMode mode, int frame)
    {
        var r = Make("setcpm(60)\nold: s('sine').release(1)");
        Advance(r, 1000);
        Assert.Equal(frame, r.Evaluate("setcpm(60)\nfresh: s('hh*48')", mode));
        Assert.Throws<ScoreException>(() => r.Evaluate("oops("));
        Assert.Throws<NotSupportedException>(() => r.Evaluate("s('missing')"));
        Advance(r, frame + 1);
        Assert.Equal(frame, r.LastOnset("fresh"));
    }

    [Fact]
    public void SilentReloadPreservesDelayRoomAndHeldRelease()
    {
        const string effects = "a: s('white ~ ~ ~').attack(0).decay(0.001).sustain(0).release(0).delay(1).delaytime(0.2).room(0.7)";
        var baseline = Make(effects);
        var edited = Make(effects);
        Advance(baseline, 4096); Advance(edited, 4096);
        edited.Evaluate("silence", ApplyMode.Immediate);
        var a = new float[64000]; var b = new float[64000];
        baseline.Render(a); edited.Render(b);
        Assert.Equal(a, b);
        Assert.Contains(b.Skip(10000), x => Math.Abs(x) > 1e-5);

        var held = Make("a: s('sine').freq(6000).attack(0).release(0.1)");
        Advance(held, 1000); held.Evaluate("silence", ApplyMode.Immediate);
        var tail = new float[12000]; held.Render(tail);
        Assert.Contains(tail.Take(9600), x => Math.Abs(x) > 0.1);
        Assert.All(tail.Skip(9600), x => Assert.Equal(0f, x));
    }

    [Fact]
    public void TempoRetimesFutureOnsetsAndThePendingReloadWhileAudibleClockRemainsContinuous()
    {
        var r = Make("setcpm(60)\na: s('sine*4').attack(0)");
        Advance(r, 6000);
        Assert.Equal(48000, r.Evaluate("setcpm(90)\nb: s('hh')"));
        r.SetBpm(120);
        Assert.Equal(new MusicalTime(1,8),r.RenderCycle);
        Assert.Equal(240,r.BpmAt(5999)); Assert.Equal(120,r.BpmAt(6000));
        Assert.Equal(90000, r.PendingFrame);
        Advance(r,18001);
        Assert.Equal(18000, r.LastOnset("a"));
        Advance(r,90001); Assert.Equal(90000,r.LastOnset("b"));
    }

    [Fact]
    public void PreparedModulationAndQuantizedSwapAllocateNothingDuringPull()
    {
        var r = Make(Reference);
        var block = new float[1024];
        Advance(r,Rate);
        r.SetParameter("danger",1);
        Advance(r,Rate + 8000);
        int swap = r.Evaluate(Reference, ApplyMode.NextBeat);
        r.SetParameter("danger",0.3);
        long before = GC.GetAllocatedBytesForCurrentThread();
        while (r.Position < swap + Rate / 2) r.Render(block);
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0,bytes);
    }

    [Fact]
    public void RollingScheduleMatchesFinitePlaybackAcrossFractionalBoundaries()
    {
        var score = ScoreCompiler.Compile("setcpm(71)\na: s('pink*5').room(0.4).delay(0.3)\nb: note('<[d2,e2] a3>/2').release(2)");
        var live = ScoreRenderer.CreateLive(score,44100);
        var finite = new ScoreRenderer(score,44100,44100 * 11);
        var a = new float[2018]; var b = new float[2018];
        while (finite.Position < finite.TotalFrames)
        {
            int n = Math.Min(b.Length / 2,finite.TotalFrames - finite.Position);
            live.PrepareAhead(n);
            live.Render(a.AsSpan(0,n*2)); finite.Render(b.AsSpan(0,n*2));
            Assert.True(a.AsSpan(0,n*2).SequenceEqual(b.AsSpan(0,n*2)));
        }
    }

    [Fact]
    public void SameNamedReplacementKeepsItsPredecessorsEchoTail()
    {
        const string old = "a: s('white ~ ~ ~').attack(0).decay(0.001).sustain(0).release(0).delay(1).delaytime(0.2)";
        var baseline = Make(old); var edited = Make(old);
        Advance(baseline,4000); Advance(edited,4000);
        edited.Evaluate("a: s('sine*48').gain(0)", ApplyMode.Immediate);
        var dry = new float[24000]; var music = new float[24000];
        baseline.Render(dry); edited.Render(music);
        Assert.Contains(music, x => x != 0);
        Assert.Equal(dry,music);
    }

    [Fact]
    public void PauseAndHideRetainTheUnplayedSuffixAndDspState()
    {
        var baseline = Make(Reference);
        var transport = new ScoreTransport(Make(Reference));
        var expected = new float[24000];
        baseline.Render(expected);
        var pcm = new float[24000];
        transport.Render(pcm.AsSpan(0,12000));
        transport.ObserveOutput(517,true);
        Assert.Equal(PlaybackState.Pausing,transport.State);
        Assert.Equal(6000,transport.Pause());
        Assert.Equal(0,transport.Render(new float[32]));
        transport.ObserveOutput(6000,false);
        Assert.Equal(PlaybackState.Paused,transport.State);
        Assert.Equal(transport.CurrentCycle,transport.RenderCycle);
        transport.Resume(); transport.Render(pcm.AsSpan(12000));
        Assert.Equal(expected,pcm);
        transport.Stop(); Assert.Equal(0,transport.RenderFrame); Assert.Equal(0,transport.AudibleFrame);
    }
}
