using System;
using System.IO;
using System.Linq;
using Notamorph.Core;
using Notamorph.Dsp;
using Notamorph.Language;
using Xunit;

namespace Notamorph.Dsp.Tests;

[Collection("DSP rendering")]
public class AstralTempleTests
{
    private static string Source => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "astral-temple.nota"));

    [Fact]
    public void AllTenLayersKeepTheirRationalOnsetsAcross64Cycles()
    {
        var score = ScoreCompiler.Compile(Source);
        Assert.Equal(10, score.Tracks.Count);
        Assert.Equal((MusicalTime)37, score.CyclesPerMinute);
        var all = score.Query(new TimeRange(0, 64), seed: 17);
        string Identity(MusicalEvent e) =>
            $"{e.TrackId}|{e.Whole.Start}|{e.Whole.End}|{e.Controls.Note}|{e.Controls.Sound}|{e.Controls.Gain}|{string.Join(",", e.Controls.Parameters)}";
        var split = Enumerable.Range(0, 128).SelectMany(half =>
            score.Query(new TimeRange(new MusicalTime(half, 2), new MusicalTime(half + 1, 2)), seed: 17));
        Assert.Equal(all.Where(e => e.HasOnset).Select(Identity), split.Where(e => e.HasOnset).Select(Identity));
        var onsets = all.Where(e => e.HasOnset).ToLookup(e => (e.Whole.Start.Floor(), e.TrackId));
        int[] sixteenths = Enumerable.Range(0, 16).ToArray();
        string[][] lead = {
            "e5 ~ f5 gs5 ~ b5 a5 gs5".Split(), "f5 e5 ~ d5 e5 ~ gs5 b5".Split(),
            "e6 ~ d6 c6 b5 gs5 ~ a5".Split(), "gs5 f5 e5 ~ b4 d5 f5 e5".Split()
        };
        for (int cycle = 0; cycle < 64; cycle++)
        {
            void Check(int track, params int[] steps) =>
                Assert.Equal(steps.Select(k => cycle + new MusicalTime(k, 16)),
                    onsets[(cycle, "#" + track)].Select(e => e.Whole.Start));
            Check(1, 0, 4, 8, 12);
            Check(2, sixteenths.Where(k => k % 4 != 0).ToArray());
            Check(3, sixteenths);
            Check(4, 2, 6, 10, 14);
            Check(5, 4, 12);
            Check(6, sixteenths);
            Check(7, sixteenths);
            Check(8, sixteenths.Where(k => cycle % 32 >= 16 && k % 2 == 0 && lead[cycle % 4][k / 2] != "~").ToArray());
            Check(9, cycle % 4 == 0 ? new[] { 0, 0, 0 } : Array.Empty<int>());
            Check(10, cycle % 8 >= 4 ? new[] { 0, 6, 12 } : Array.Empty<int>());
            Assert.Equal("e3 f3 e3 gs3 e3 b3 a3 f3 e3 b3 e4 d4 b3 gs3 f3 e3".Split(),
                onsets[(cycle,"#6")].Select(e => e.Controls.Note));
            var hats = onsets[(cycle,"#3")].ToArray();
            for (int i = 0; i < hats.Length; i++)
            {
                Assert.Equal(new[] { 0.12, 0.25, 0.15, 0.35 }[i / 4], hats[i].Controls.Gain);
                Assert.InRange(hats[i].Controls.Parameters["pan"], 0, 1);
            }
            foreach (var pad in onsets[(cycle,"#9")]) Assert.Equal((MusicalTime)(cycle + 4), pad.Whole.End);
        }
    }

    private static float[] Render(string score, int frames, int block = 2048, int rate = 48000)
    {
        var renderer = new ScoreRenderer(ScoreCompiler.Compile(score), rate, frames);
        var pcm = new float[frames * 2];
        for (int i = 0; i < pcm.Length; i += block * 2)
            renderer.Render(pcm.AsSpan(i, Math.Min(block * 2, pcm.Length - i)));
        Assert.Equal(0, renderer.StolenVoices);
        Assert.True(pcm.All(x => float.IsFinite(x) && Math.Abs(x) <= 1));
        return pcm;
    }

    [Theory]
    [InlineData("Techno909")]
    [InlineData("Uzu")]
    public void BanksPlayFourDistinctHitsAndRejectMissingEntries(string bank)
    {
        var hits = new[] { "bd", "cp", "hh", "oh" }
            .Select(name => Render($"s('{name}').bank('{bank}')", 16000)).ToArray();
        for (int i = 0; i < hits.Length; i++)
        {
            Assert.Contains(hits[i], x => Math.Abs(x) > 0.01f);
            foreach (var other in hits.Take(i)) Assert.False(hits[i].SequenceEqual(other));
        }
        Assert.False(hits[0].SequenceEqual(Render("s('bd')", 16000)));
        foreach (string selector in new[] { $"s('sd').bank('{bank}')", $"s('bd:1').bank('{bank}')", "s('bd').bank('Missing')" })
            Assert.Throws<NotSupportedException>(() => Render(selector, 100));
    }

    [Theory]
    [InlineData(44100, 148)]
    [InlineData(48000, 180)]
    public void AbsoluteOnsetsAndFullMixAreIndependentOfPullSize(int rate, int bpm)
    {
        var source = Source + $"\nsetbpm({bpm})";
        var frames = rate * 2;
        Assert.True(Render(source, frames, 127, rate).SequenceEqual(Render(source, frames, 2048, rate)));
        var renderer = new ScoreRenderer(ScoreCompiler.Compile(source), rate, frames);
        var buffer = new float[2 * rate];
        for (int beat = 1; beat <= 4; beat++)
        {
            int frame = (int)Math.Ceiling((decimal)beat * rate * 60 / bpm);
            renderer.Render(buffer.AsSpan(0, (frame - renderer.Position) * 2));
            Assert.Equal(beat, renderer.Onsets("#1"));
            renderer.Render(buffer.AsSpan(0, 2));
            Assert.Equal(frame, renderer.LastOnset("#1"));
        }
    }

    [Fact]
    public void FilterEnvelopeTracksItsOwnGateReleaseAndRetriggers()
    {
        const int rate = 48000;
        var score = ScoreCompiler.Compile("setbpm(120)\na: note('e2*4').s('sawtooth').attack(0.8)" +
            ".lpf(320).lpq(3).lpenv(2).lpa(0).lpd(0.08).lpr(0.02).legato(0.08).release(0.04)");
        var renderer = new ScoreRenderer(score, rate, rate);
        var buffer = new float[rate * 2];
        void At(int frame, double expected)
        {
            renderer.Render(buffer.AsSpan(0, (frame + 1 - renderer.Position) * 2));
            Assert.True(renderer.TryGetHeldControls("a", out _, out double cutoff));
            Assert.Equal(expected, cutoff, 6);
        }
        At(0, 1280);
        At(1920, 640);
        At(2400, 320 * Math.Sqrt(2));
        At(2880, 320);
        At(24000, 1280);
    }

    [Theory]
    [InlineData("e2", 82.4069)]
    [InlineData("e3", 164.8138)]
    [InlineData("e6", 1318.5102)]
    public void OscillatorsHoldConcertPitch(string note, double expectedHz)
    {
        var pcm = Render($"note('{note}').s('sawtooth').gain(0.1)", 48000);
        var crossings = Enumerable.Range(1024, 46976)
            .Where(i => pcm[2*i] > 0 && pcm[2*i-2] <= 0).ToArray();
        double measuredHz = 48000.0 * (crossings.Length - 1) / (crossings.Last() - crossings.First());
        Assert.InRange(measuredHz, expectedHz * 0.999, expectedHz * 1.001);
    }

    [Fact]
    public void AcidSweepAndPhaserChangeTheSignalWithoutChangingItsGate()
    {
        const string acid = "setbpm(148)\nnote('e3*16').s('sawtooth').lpf(320).lpq(9).attack(0.002).decay(0.09).sustain(0).gain(0.2)";
        var dry = Render(acid, 48000);
        var swept = Render(acid + ".lpenv(3).lpd(0.12)", 48000);
        var phased = Render(acid + ".phaser(0.5)", 48000);
        Assert.True(dry.SequenceEqual(Render(acid + ".phaser(0)", 48000)));
        foreach (var wet in new[] { swept, phased })
            Assert.True(dry.Zip(wet, (a,b) => (a-b)*(a-b)).Average() > 1e-5);
    }
}
