using System;
using System.Threading;

namespace Notamorph.Runtime;

/// <summary>One audio consumer. Control and schedule preparation borrow the renderer between pulls.</summary>
public sealed class NativePcmStream
{
    private readonly ScoreTransport transport;
    private readonly float[] pcm;
    private readonly int capacity, sourceRate;
    private int owner, consumed, committed, underruns, playing = 1;
    private double fraction;
    private int pendingAdvance;
    public int Consumed => Volatile.Read(ref consumed);
    public int Committed => Volatile.Read(ref committed);
    public int Underruns => Volatile.Read(ref underruns);

    public NativePcmStream(ScoreTransport transport, int reserveFrames)
    {
        var renderer = transport.Renderer;
        if (reserveFrames < 2 || reserveFrames > renderer.SampleRate) throw new ArgumentOutOfRangeException(nameof(reserveFrames));
        this.transport = transport;
        sourceRate = renderer.SampleRate;
        capacity = reserveFrames;
        pcm = new float[capacity * 2];
    }

    // Called on the control thread only. The audio thread never waits for an edit or query.
    public T Control<T>(Func<ScoreTransport,T> action)
    {
        var spin = new SpinWait();
        while (Interlocked.CompareExchange(ref owner,2,0) != 0) spin.SpinOnce();
        try { transport.ObserveOutput(Consumed,false); return action(transport); }
        finally { Volatile.Write(ref playing,transport.State == PlaybackState.Playing ? 1 : 0); Volatile.Write(ref owner,0); }
    }

    private void Fill(int read)
    {
        Volatile.Write(ref consumed,read);
        if (Interlocked.CompareExchange(ref owner,1,0) != 0) return;
        try
        {
            transport.ObserveOutput(read,false);
            if (transport.State != PlaybackState.Playing) return;
            var renderer = transport.Renderer;
            int count = Math.Min(capacity-(committed-read),renderer.PreparedThrough-committed);
            while (count > 0)
            {
                int slot = committed % capacity;
                int n = Math.Min(count,capacity-slot);
                renderer.Render(pcm.AsSpan(slot*2,n*2));
                Volatile.Write(ref committed,committed+n);
                count -= n;
            }
        }
        finally { Volatile.Write(ref playing,transport.State == PlaybackState.Playing ? 1 : 0); Volatile.Write(ref owner,0); }
    }

    /// <summary>Fill a device buffer. Changes to output rate preserve the source cursor and unplayed suffix.</summary>
    public void Read(float[] destination, int channels, int deviceRate)
    {
        Array.Clear(destination,0,destination.Length);
        if (channels < 1 || deviceRate < 1) return;
        int frames = destination.Length / channels;
        int read = consumed;
        double step = (double)sourceRate / deviceRate;
        Fill(read);
        for (int i = 0; i < frames; i++)
        {
            while (pendingAdvance > 0)
            {
                if (read == committed) Fill(read);
                int available = Math.Min(pendingAdvance,committed-read);
                if (available == 0) break;
                read += available;
                pendingAdvance -= available;
            }
            if (committed-read < 2 && committed < transport.TotalFrames) Fill(read);
            if (read >= committed)
            {
                if (Volatile.Read(ref playing) != 0 && read < transport.TotalFrames) Interlocked.Increment(ref underruns);
                break;
            }
            int a = 2*(read % capacity), b = read+1 < committed ? 2*((read+1)%capacity) : a;
            float left = (float)(pcm[a]+((double)pcm[b]-pcm[a])*fraction);
            float right = (float)(pcm[a+1]+((double)pcm[b+1]-pcm[a+1])*fraction);
            destination[i*channels] = channels == 1 ? (left+right)*0.5f : left;
            if (channels > 1) destination[i*channels+1] = right;
            fraction += step;
            int advance = (int)fraction;
            int availableAdvance = Math.Min(committed-read,advance);
            read += availableAdvance;
            pendingAdvance = advance-availableAdvance;
            fraction -= advance;
        }
        Volatile.Write(ref consumed,read);
    }
}
