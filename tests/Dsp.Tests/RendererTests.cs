using System;
using System.Linq;
using Notamorph.Dsp;
using Notamorph.Language;
using Xunit;

namespace Notamorph.Dsp.Tests;

[Collection("DSP rendering")]
public class RendererTests
{
    const int Rate = 48000;
    static ScoreRenderer Renderer(string tracks, int frames = Rate, int rate = Rate, int seed = 0, int voices = 64)
        => new ScoreRenderer(ScoreCompiler.Compile("setcpm(60)\n" + tracks), rate, frames, seed, voices);

    static float[] Read(ScoreRenderer renderer, int block = 2048)
    {
        var result = new float[(renderer.TotalFrames - renderer.Position) * 2];
        for (int at = 0; at < result.Length;)
        {
            int n = Math.Min(block * 2, result.Length - at);
            Assert.Equal(n / 2, renderer.Render(result.AsSpan(at, n)));
            at += n;
        }
        return result;
    }

    [Theory]
    [InlineData("a4", 440)]
    [InlineData("69", 440)]
    [InlineData("c4", 261.625565)]
    [InlineData("cs4", 277.18263)]
    [InlineData("db4", 277.18263)]
    public void NoteUsesConcertPitch(string note, double hz)
    {
        var pcm = Read(Renderer($"$: note(\"{note}\").attack(0).pan(0).gain(0.5)"));
        int crossings = 0;
        for (int i = 2; i < pcm.Length; i += 2)
        {
            if (pcm[i - 2] <= 0 && pcm[i] > 0) crossings++;
            Assert.Equal(0f, pcm[i + 1]);
        }
        Assert.InRange((double)crossings, hz - 1, hz + 1);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(48000)]
    public void FractionalBoundariesUseFirstSampleAtOrAfterOnset(int rate)
    {
        var pcm = Read(Renderer("beat: s(\"~ white ~ ~ ~ ~ ~\").attack(0).release(0).pan(1)", rate, rate));
        int start = (rate + 6) / 7, end = (2 * rate + 6) / 7;
        for (int i = 0; i < rate; i++)
        {
            Assert.Equal(0f, pcm[i * 2]);
            Assert.Equal(i >= start && i < end, pcm[i * 2 + 1] != 0);
        }
    }

    [Fact]
    public void GateReleasesFromCurrentLevelDuringAttackDecayAndSustain()
    {
        string score = "tone: s(\"sine ~\").freq(6000).gain(0.5).pan(0)";
        var baseline = Read(Renderer("tone: s(\"sine\").freq(6000).gain(0.5).pan(0).attack(0)"));
        foreach (var (attack, decay, sustain, gateLevel) in new[] {
            (1.0, 0.0, 1.0, 0.5), (0.25, 0.5, 0.25, 0.625), (0.125, 0.125, 0.5, 0.5) })
        {
            var env = FormattableString.Invariant($".attack({attack}).decay({decay}).sustain({sustain}).release(0.25)");
            var samples = Read(Renderer(score + env));
            foreach (int center in new[] { 3000, 9000, 18000, 24000, 30000, 36000 })
            {
                int frame = center + 2; // Oscillator near its peak.
                double t = (double)frame / Rate;
                double expected = t >= 0.5 ? Math.Max(0, gateLevel * (1 - (t - 0.5) / 0.25)) :
                    t < attack ? t / attack : t < attack + decay ? 1 + (sustain - 1) * (t - attack) / decay : sustain;
                Assert.Equal(expected, samples[frame * 2] / baseline[frame * 2], 5);
            }
        }
    }

    [Fact]
    public void IndependentPhasesAndEqualPowerPan()
    {
        var alone = Read(Renderer("a: s(\"sine\").gain(0.2).pan(0)"));
        var second = Read(Renderer("b: s(\"~ sine\").freq(223).gain(0.1).pan(1)"));
        var both = Read(Renderer("a: s(\"sine\").gain(0.2).pan(0)\nb: s(\"~ sine\").freq(223).gain(0.1).pan(1)"));
        var center = Read(Renderer("a: s(\"sine\").gain(0.2)"));
        for (int i = 0; i < both.Length; i += 2)
        {
            Assert.Equal(alone[i], both[i]);
            Assert.Equal(second[i + 1], both[i + 1]);
            Assert.Equal(center[i], center[i + 1]);
            Assert.InRange(Math.Abs(alone[i] / Math.Sqrt(2) - center[i]), 0, 2e-8);
        }
    }

    [Theory]
    [InlineData("white", 0.4, 1.8)]
    [InlineData("pink", 6.0, 40.0)]
    public void NoiseHasExpectedSpectralSlope(string sound, double minimum, double maximum)
    {
        float[] pcm = Read(Renderer($"$: s(\"{sound}\").gain(0.2).attack(0).pan(0)"));
        // Mean power per DFT bin in equal relative bands separated by four octaves.
        double Band(int first)
        {
            double power = 0;
            const int window = 1024;
            for (int begin = 0; begin + window <= Rate; begin += window)
                for (int k = first; k < first * 2; k++)
                {
                    double re = 0, im = 0;
                    for (int i = 0; i < window; i++)
                    {
                        double angle = 2 * Math.PI * k * i / window;
                        double sample = pcm[(begin + i) * 2] * (0.5 - 0.5 * Math.Cos(2 * Math.PI * i / window));
                        re += sample * Math.Cos(angle); im += sample * Math.Sin(angle);
                    }
                    power += re * re + im * im;
                }
            return power / first;
        }
        Assert.InRange(Band(4) / Band(64), minimum, maximum);
    }

    [Theory]
    [InlineData("lpf(500)", 60, 8000)]
    [InlineData("hpf(2000)", 8000, 60)]
    public void FiltersAttenuateStopBand(string filter, int pass, int stop)
    {
        double Rms(int hz)
        {
            var pcm = Read(Renderer($"$: s(\"sine\").freq({hz}).{filter}.gain(0.25)"));
            return Math.Sqrt(pcm.Skip(2048).Average(v => (double)v * v));
        }
        Assert.InRange(Rms(pass), 0.115, 0.13);
        Assert.True(Rms(stop) < Rms(pass) * 0.01);
    }

    [Fact]
    public void ExtremeCutoffsResonanceAndLoudChordsStayFiniteAndLimited()
    {
        var loud = Read(Renderer("$: note(\"[a4,c5,e5]\").gain(900).lpf(99000).lpq(10000).hpf(-5)"));
        Assert.All(loud, x => Assert.InRange(x, -1f, 1f));
        Assert.True(loud.Max() > 0.99f);
        var quiet = Read(Renderer("$: s(\"sine\").pan(0).gain(0.9).attack(0).freq(6000)"));
        Assert.InRange(quiet[4], 0.86f, 0.89f);
    }

    [Fact]
    public void PoolOverflowStealsOldestInScoreOrder()
    {
        var renderer = Renderer("$: note(\"[c4,e4,g4]\").pan(0).gain(0.2)", voices: 2);
        var reduced = Read(Renderer("$: note(\"[e4,g4]\").pan(0).gain(0.2)"));
        Assert.Equal(reduced, Read(renderer));
        Assert.Equal(1, renderer.StolenVoices);
    }

    [Fact]
    public void TrackAndMasterControlsAffectHeldVoices()
    {
        var render = Renderer("a: s(\"sine\").freq(6000).pan(0).gain(0.2).attack(0)\nb: s(\"sine\").freq(6000).pan(1).gain(0.2).attack(0)");
        var block = new float[16];
        render.Mute("a"); render.Render(block);
        Assert.Equal(0, block[4]); Assert.Equal(0.2, block[5], 6);
        render.Mute("a", false); render.Solo("a"); render.SetTrackGain("a", 0.5); render.SetMasterGain(0.5);
        render.Render(block);
        Assert.Equal(0.05, block[4], 6); Assert.Equal(0, block[5]);
        render.Solo(null); render.Render(block);
        Assert.Equal(0.1, block[5], 6);
    }

    [Fact]
    public void BlockSizeIsBitExactAndSeedControlsNoise()
    {
        const string score = "$: s(\"pink white\").lpf(1200).hpf(90).release(0.17)\nb: note(\"[c2,e2] a3\")";
        var a = Read(Renderer(score, frames: 55555), 13);
        Assert.Equal(a, Read(Renderer(score, frames: 55555), 4096));
        Assert.False(a.SequenceEqual(Read(Renderer(score, frames: 55555, seed: 1))));
    }

    [Fact]
    public void RenderAllocatesZeroManagedBytesAfterWarmupIncludingRetriggers()
    {
        var render = Renderer("$: s(\"[pink,white,sine]*64\").lpf(720).release(0.1)");
        var block = new float[254];
        render.Render(block);
        long before = GC.GetAllocatedBytesForCurrentThread();
        while (render.Render(block) != 0) { }
        long bytes = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, bytes);
        Assert.All(block, sample => Assert.Equal(0, sample));
    }

    [Fact]
    public void DefaultPoolPlaysSixtyFourVoicesOnSixteenTracks()
    {
        string tracks = string.Join("\n", Enumerable.Range(0, 16)
            .Select(i => $"t{i}: note(\"[a4,a4,a4,a4]\").pan(0).gain(0.005).attack(0)"));
        var render = Renderer(tracks);
        var pcm = new float[128];
        render.Render(pcm);
        Assert.Equal(0, render.StolenVoices);
        double expected = 64 * 0.005 * Math.Sin(2 * Math.PI * 440 * 17 / Rate);
        Assert.InRange(Math.Abs(pcm[34] - expected), 0, 1e-7);
    }

    [Fact]
    public void PartialPullClearsUnusedSamples()
    {
        var render = Renderer("$: s(\"white\").attack(0)", frames: 9);
        var buffer = new float[16];
        Assert.Equal(8, render.Render(buffer));
        Assert.Equal(1, render.Render(buffer));
        Assert.NotEqual(0, buffer[0]);
        Assert.All(buffer.Skip(2), x => Assert.Equal(0, x));
        Assert.Equal(0, render.Render(buffer));
        Assert.All(buffer, x => Assert.Equal(0, x));
    }

    [Fact]
    public void RejectsUnsupportedSourcesControlsAndTrackOverflowBeforePlayback()
    {
        Assert.Throws<NotSupportedException>(() => Renderer("$: s(\"unknown\")"));
        Assert.Throws<NotSupportedException>(() => Renderer("$: s(\"sine:2\")"));
        var score = ScoreCompiler.Compile("a: s(\"sine\")\nb: s(\"white\")");
        Assert.Throws<ArgumentOutOfRangeException>(() => new ScoreRenderer(score, Rate, Rate, trackLimit: 1));
    }
}
