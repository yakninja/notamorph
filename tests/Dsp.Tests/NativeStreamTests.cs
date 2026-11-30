using System;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;
using Notamorph.Dsp;
using Notamorph.Language;
using Notamorph.Runtime;
using Xunit;

namespace Notamorph.Dsp.Tests;

[Collection("DSP rendering")]
public class NativeStreamTests
{
    const int Rate = 48000, Frames = 24000;
    const string Score = "note('d3 e4').s('square').legato(0.7).hpf(60).hpq(1.5).bpf(2200).bpq(0.6)" +
        ".lpf(1800).lpenv(2).lpa(0.1).lpd(0.02).lps(0.3).lpr(0.04).phaser(0.3).distort(0.2).roomsize(0.2).room(0.1)";
    static ScoreRenderer Renderer() => new(ScoreCompiler.Compile(Score),Rate,Frames);

    [Fact]
    public void NativePullMatchesOfflineAndAllocatesNothingAfterWarmup()
    {
        var pcm = new float[Frames*2];
        Renderer().Render(pcm);
        Assert.Contains(pcm,x=>Math.Abs(x)>0.01);
        var stream = new NativePcmStream(new ScoreTransport(Renderer()),173);
        float[] block = new float[191*2], result = new float[Frames*2];
        stream.Read(block,2,Rate);
        block.CopyTo(result,0);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int at=block.Length; at<result.Length; at+=block.Length)
        {
            stream.Read(block,2,Rate);
            Array.Copy(block,0,result,at,Math.Min(block.Length,result.Length-at));
        }
        long allocated = GC.GetAllocatedBytesForCurrentThread()-before;
        Assert.Equal(0,allocated);
        Assert.Equal(pcm,result);
        Assert.Equal(0,stream.Underruns);
        Assert.Equal(PlaybackState.Finished,stream.Control(t=>t.State));
    }

    [Fact]
    public async Task CallbackDrainsReserveDuringAnEditAndResumesAtFirstUnplayedFrame()
    {
        var reference = new float[Frames*2];
        Renderer().Render(reference);
        var stream = new NativePcmStream(new ScoreTransport(Renderer()),64);
        stream.Read(new float[32],2,Rate);
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var control = Task.Run(() => stream.Control(t =>
        {
            entered.Set();
            if (!release.Wait(TimeSpan.FromSeconds(5))) throw new TimeoutException();
            return t.Pause();
        }));
        var during = new float[128];
        try
        {
            Assert.True(entered.Wait(TimeSpan.FromSeconds(5)));
            stream.Read(during,2,Rate);
        }
        finally { release.Set(); }
        Assert.Equal(64,await control);
        Assert.Equal(reference.Skip(32).Take(96),during.Take(96));
        Assert.All(during.Skip(96),x=>Assert.Equal(0,x));
        Assert.Equal(1,stream.Underruns);
        Assert.Equal(PlaybackState.Paused,stream.Control(t=>t.State));
        stream.Control(t=>{ t.Resume(); return 0; });
        stream.Read(during,2,Rate);
        Assert.Equal(reference.Skip(128).Take(128),during);
    }

    [Fact]
    public void RateChangeKeepsFractionAndCanSkipAcrossSmallReserve()
    {
        var reference = new float[Frames*2]; Renderer().Render(reference);
        var stream = new NativePcmStream(new ScoreTransport(Renderer()),2);
        stream.Read(new float[3*2],2,96000); // next source position is 1.5
        var mono = new float[37];
        stream.Read(mono,1,8000);
        for (int i=0;i<mono.Length;i++)
        {
            int at=(1+i*6)*2;
            Assert.Equal(reference.Skip(at).Take(4).Average(),mono[i],6);
        }
    }
}
