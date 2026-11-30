using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Notamorph.Core;
using Notamorph.Dsp;
using Notamorph.Language;
using Notamorph.Samples;
using Xunit;

namespace Notamorph.Dsp.Tests;

[Collection("DSP rendering")]
public class SuspenseTests
{
    const int Rate = 48000;

    static byte[] Wav(int rate, int channels, params short[] data)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII, true);
        writer.Write("RIFF".ToCharArray()); writer.Write(36 + data.Length * 2); writer.Write("WAVEfmt ".ToCharArray());
        writer.Write(16); writer.Write((ushort)1); writer.Write((ushort)channels); writer.Write(rate);
        writer.Write(rate * channels * 2); writer.Write((ushort)(channels * 2)); writer.Write((ushort)16);
        writer.Write("data".ToCharArray()); writer.Write(data.Length * 2);
        foreach (var value in data) writer.Write(value);
        return stream.ToArray();
    }

    static ScoreRenderer Renderer(string tracks, int frames, WaveSample? sample = null)
    {
        var samples = new Dictionary<string, WaveSample> { ["tap"] = sample ?? WaveSample.Decode(Wav(Rate, 1, 16384)) };
        return new ScoreRenderer(ScoreCompiler.Compile("setcpm(30)\n" + tracks), Rate, frames, samples);
    }

    static float[] Pull(ScoreRenderer renderer, int block = 1024)
    {
        var result = new float[renderer.TotalFrames * 2];
        for (int at = 0; at < result.Length; at += block * 2)
            renderer.Render(result.AsSpan(at, Math.Min(block * 2, result.Length - at)));
        return result;
    }

    [Theory]
    [InlineData(0, 20160)] // Tension, 0.42 s.
    [InlineData(1, 12000)] // Piano, default 0.25 s.
    [InlineData(2, 28800)] // Metallic echo, 0.60 s.
    [InlineData(3, 14592)] // Astral Temple, 0.304 s.
    [InlineData(-1, 0)]
    public void ReferenceDelaysHaveIndependentTapIntervalsAndFeedback(int solo, int distance)
    {
        string[] tracks = {
            "tension: s('tap').delaytime(0.42)", "piano: s('tap')", "metal: s('tap').delaytime(0.6)", "acid: s('tap').delaytime(0.304)"
        };
        string score = string.Join("\n", tracks.Select(t => t + ".pan(0).attack(0).delay(0.5).delayfeedback(0.5).gain(0.25)"));
        var renderer = Renderer(score, Rate * 2);
        if (solo >= 0) renderer.Solo(tracks[solo].Split(':')[0]);
        var pcm = Pull(renderer, 127);
        var expected = new double[Rate * 2];
        foreach (int interval in solo < 0 ? new[] { 20160, 12000, 28800, 14592 } : new[] { distance })
        {
            expected[0] += 0.125;
            double echo = 0.0625;
            for (int n = interval; n < expected.Length; n += interval) { expected[n] += echo; echo *= 0.5; }
        }
        for (int i = 0; i < expected.Length; i++)
        {
            Assert.Equal((float)expected[i], pcm[i * 2]);
            Assert.Equal(0f, pcm[i * 2 + 1]);
        }
    }

    [Fact]
    public void FeedbackClampsAndRoomReceivesWetEcho()
    {
        const string track = "a: s('tap').pan(0).gain(0.1).attack(0).delaytime(0.25)";
        var dryRoom = Pull(Renderer(track + ".room(1)", Rate));
        var wetRoom = Pull(Renderer(track + ".delay(1).room(1)", Rate));
        var echo = Pull(Renderer(track + ".delay(1).delayfeedback(4)", Rate));
        Assert.Equal(0.05 * 0.95, echo[Rate], 6);
        int delay = Rate / 4;
        for (int i = delay * 2; i < Rate * 2; i++)
            Assert.InRange(Math.Abs(wetRoom[i] - dryRoom[i] - dryRoom[i - delay * 2]), 0, 2e-8);
        Assert.Contains(dryRoom.Skip(2), x => x != 0);
        Assert.Contains(dryRoom.Where((_, i) => i % 2 == 1), x => x != 0);
    }

    [Fact]
    public void RoomTailDecaysAndSurvivesSilenceAndBlockBoundaries()
    {
        const string score = "a: s('tap ~').pan(0).gain(0.3).attack(0).room(0.9).orbit(3)";
        var result = Pull(Renderer(score, Rate * 2), 511);
        Assert.Equal(result, Pull(Renderer(score, Rate * 2), 37));
        double early = result.Skip(4000).Take(Rate / 2).Sum(x => (double)x * x);
        double tail = result.Skip(Rate * 3).Sum(x => (double)x * x);
        Assert.InRange(tail, 1e-16, early * 0.01);
        Assert.Throws<ArgumentOutOfRangeException>(() => Renderer("a: s('tap').orbit(4)", 4));
    }

    [Fact]
    public void StereoWavePreservesChannelsInterpolatesAndStops()
    {
        var wave = WaveSample.Decode(Wav(24000, 2, 0, 16384, 8192, -16384, 16384, 0));
        var pcm = Pull(Renderer("s('tap').pan(0.5).attack(0)", 8, wave));
        double[] left = { 0, 0.125, 0.25, 0.375, 0.5, 0.5, 0, 0 };
        double[] right = { 0.5, 0, -0.5, -0.25, 0, 0, 0, 0 };
        for (int i = 0; i < left.Length; i++)
        {
            Assert.InRange(Math.Abs(left[i] / Math.Sqrt(2) - pcm[i * 2]), 0, 1e-7);
            Assert.InRange(Math.Abs(right[i] / Math.Sqrt(2) - pcm[i * 2 + 1]), 0, 1e-7);
        }
        Assert.Throws<InvalidDataException>(() => WaveSample.Decode(Wav(Rate, 1, 100).AsSpan(0, 43)));
    }

    [Fact]
    public void SawCorrectionReducesFoldedFourthHarmonic()
    {
        var pcm = Pull(Renderer("s('sawtooth').pan(0).freq(7000).attack(0).gain(0.4)", 4800));
        double Magnitude(int hz)
        {
            double re = 0, im = 0;
            for (int i = 0; i < pcm.Length / 2; i++)
            {
                double phase = 2 * Math.PI * hz * i / Rate;
                re += pcm[i * 2] * Math.Cos(phase);
                im += pcm[i * 2] * Math.Sin(phase);
            }
            return Math.Sqrt(re * re + im * im);
        }
        double fundamental = Magnitude(7000);
        Assert.True(fundamental > 100);
        Assert.InRange(Magnitude(20000) / fundamental, 0, 0.10);
    }

    [Theory]
    [InlineData("bd", 0.04)]
    [InlineData("hh", 0.001)]
    [InlineData("piano", 0.78)]
    public void PercussiveSourcesDecayWhileTheGateIsHeld(string sound, double upper)
    {
        var pcm = Pull(Renderer($"s('{sound}').pan(0).gain(0.5)", Rate));
        double energyEarly = pcm.Take(Rate / 5).Sum(x => (double)x * x);
        double energyLate = pcm.Skip(Rate).Take(Rate / 5).Sum(x => (double)x * x);
        Assert.True(energyEarly > 1);
        Assert.InRange(energyLate / energyEarly, 0, upper);
    }

    [Fact]
    public void PianoRollMarksOnlySelectedEventsAndPreservesAudio()
    {
        const string score = "a: note('d2')._pianoroll().s('sawtooth').gain(0.2)\nb: s('white')";
        var events = ScoreCompiler.Compile(score).Query(new TimeRange(0, 1));
        Assert.True(events.Single(e => e.TrackId == "a").Controls.ShowInPianoRoll);
        Assert.False(events.Single(e => e.TrackId == "b").Controls.ShowInPianoRoll);
        Assert.Equal(Pull(Renderer(score, 4096)), Pull(Renderer(score.Replace("._pianoroll()", ""), 4096)));
    }

    [Fact]
    public void EachReferenceTrackProducesAudioAndTheMixRendersWithoutAllocations()
    {
        var score = ScoreCompiler.Compile(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "the-unseen.nota")));
        Assert.Equal(9, score.Tracks.Count);
        foreach (var track in score.Tracks)
        {
            var solo = new ScoreRenderer(score, Rate, Rate);
            solo.Solo(track.Id);
            var pcm = Pull(solo);
            Assert.True(pcm.Any(x => Math.Abs(x) > 1e-5), track.Id);
        }
        var renderer = new ScoreRenderer(score, Rate, Rate * 7);
        var block = new float[1024];
        // Warm the complete signal path, including the first delay returns and room feedback.
        while (renderer.Position < Rate) renderer.Render(block);
        long before = GC.GetAllocatedBytesForCurrentThread();
        while (renderer.Render(block) != 0) { }
        long allocated = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, allocated);
        Assert.Equal(0, renderer.StolenVoices);
    }
}
