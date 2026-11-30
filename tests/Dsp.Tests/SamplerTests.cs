using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Notamorph.Dsp;
using Notamorph.Language;
using Notamorph.Samples;
using Xunit;

namespace Notamorph.Dsp.Tests;

public class SamplerTests
{
    static WaveSample Wave(int bits)
    {
        using var stream = new MemoryStream();
        using var w = new BinaryWriter(stream,Encoding.ASCII,true);
        int width = bits/8;
        w.Write("RIFF".ToCharArray()); w.Write(36+4*width); w.Write("WAVEfmt ".ToCharArray());
        w.Write(16); w.Write((ushort)1); w.Write((ushort)1); w.Write(48000);
        w.Write(48000*width); w.Write((ushort)width); w.Write((ushort)bits);
        w.Write("data".ToCharArray()); w.Write(4*width);
        foreach (int value in new[]{-128,-64,32,64})
        {
            if (bits==8) w.Write((byte)(value+128));
            else for (int i=0;i<width;i++) w.Write((byte)((value<<(bits-8))>>(8*i)));
        }
        return WaveSample.Decode(stream.ToArray());
    }

    [Theory]
    [InlineData(8)] [InlineData(16)] [InlineData(24)] [InlineData(32)]
    public void IntegerPcmWrapsAndInterpolatesAtTrimmedSeam(int bits)
    {
        var wave = Wave(bits);
        wave.Read(0,out double first,out _);
        Assert.Equal(-1,first);
        wave.ReadSegment(0.5,1,3,true,out double l,out double r);
        Assert.Equal(-0.125,l);
        Assert.Equal(l,r);
        wave.ReadSegment(3,1,3,false,out l,out _);
        Assert.Equal(0,l);
    }

    [Fact]
    public void BankIndexReverseSpeedAndVelocityReachRenderedOutput()
    {
        var bank = new Dictionary<string,WaveSample>{{"kit/tap:2",Wave(24)}};
        const string s = "n(2).s('tap').bank('kit').begin(0.25).end(0.75).speed(-0.5).loop(true).attack(0).pan(0).velocity(0.5)";
        var renderer = new ScoreRenderer(ScoreCompiler.Compile(s),48000,12,bank);
        var pcm = new float[24];
        renderer.Render(pcm);
        Assert.Equal(new[]{0.125f,-0.0625f,-0.25f,-0.0625f},pcm.Where((_,i)=>i%2==0).Take(4));
        Assert.True(pcm.Take(8).SequenceEqual(pcm.Skip(8).Take(8)));
        Assert.All(pcm.Where((_,i)=>i%2!=0),x=>Assert.Equal(0,x));
        Assert.Throws<ArgumentException>(()=>new ScoreRenderer(ScoreCompiler.Compile(s+".begin(0.74).end(0.73)"),48000,12,bank));
    }

    [Fact]
    public void NativeRateOneShotStopsAtTheExclusiveTrimmedEnd()
    {
        var bank = new Dictionary<string, WaveSample> { ["tap"] = Wave(16) };
        const string source = "s('tap').begin(0.25).end(0.75).attack(0).pan(0)";
        var renderer = new ScoreRenderer(ScoreCompiler.Compile(source), 48000, 4, bank);
        var stereo = new float[8];
        renderer.Render(stereo);
        Assert.Equal(new[] { -0.5f, 0, 0.25f, 0, 0, 0, 0, 0 }, stereo);
    }

    [Theory]
    [InlineData("sd")] [InlineData("oh")] [InlineData("cp")] [InlineData("perc")]
    public void ProceduralPercussionProducesFiniteAudio(string name)
    {
        var renderer = new ScoreRenderer(ScoreCompiler.Compile("s('"+name+"')"),48000,4096);
        var pcm = new float[8192]; renderer.Render(pcm);
        Assert.Contains(pcm,x=>Math.Abs(x)>0.01);
        Assert.All(pcm,x=>Assert.True(float.IsFinite(x)));
    }
}
