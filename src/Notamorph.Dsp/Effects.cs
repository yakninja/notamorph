using System;

namespace Notamorph.Dsp;

internal sealed class TrackMix
{
    public double Left, Right;
    public double Room { get; private set; }
    public int Orbit { get; private set; }
    public readonly string Id;
    internal sealed class Fader { public double Gain = 1; public bool Muted; }
    public readonly Fader Controls;
    public int Onsets, LastOnset = -1;
    private double[] delay = Array.Empty<double>();
    private int nonzero;
    public bool HasTail => nonzero != 0;
    private int write, distance = 1;
    private double wet, feedback;

    public TrackMix(string id, TrackMix? previous = null) { Id = id; Controls = previous?.Controls ?? new Fader(); }

    public void Reserve(int frames)
    {
        if (frames * 2 <= delay.Length) return;
        var larger = new double[frames * 2];
        int end = delay.Length - write;
        Array.Copy(delay, write, larger, larger.Length - delay.Length, end);
        Array.Copy(delay, 0, larger, larger.Length - write, write);
        delay = larger;
        write = 0;
    }

    public void Configure(VoiceSettings note)
    {
        Onsets++; LastOnset = note.Start;
        wet = note.DelayWet;
        distance = Math.Min(note.DelayFrames, Math.Max(1, delay.Length / 2));
        feedback = note.Feedback;
        Room = note.Room;
        Orbit = note.Orbit;
    }

    public void Pull(out double left, out double right)
    {
        left = Left; right = Right;
        Left = Right = 0;
        if (delay.Length == 0) return;
        int read = write - distance * 2;
        if (read < 0) read += delay.Length;
        double echoL = delay[read], echoR = delay[read + 1];
        if (delay[write] != 0 || delay[write + 1] != 0) nonzero--;
        double l = left + feedback * echoL, r = right + feedback * echoR;
        if (Math.Abs(l) < 1e-15 && Math.Abs(r) < 1e-15) l = r = 0;
        else nonzero++;
        delay[write] = l; delay[write + 1] = r;
        left += wet * echoL; right += wet * echoR;
        write += 2;
        if (write == delay.Length) write = 0;
    }
}

// Four unequal delay lines, a normalized Hadamard feedback matrix and damping in each loop.
internal sealed class RoomReverb
{
    private sealed class Line
    {
        private readonly double[] buffer;
        private int cursor;
        private double damped;
        public Line(int frames) => buffer = new double[frames];
        public double Read() => buffer[cursor];
        public void Write(double input, double feedback, double decay)
        {
            damped += 0.58 * (feedback - damped);
            buffer[cursor++] = input + decay * damped;
            if (cursor == buffer.Length) cursor = 0;
        }
    }

    private readonly Line a, b, c, d;
    public double SendL, SendR;
    public double Size = 0.5;

    public RoomReverb(int rate)
    {
        a = new Line((int)Math.Round(rate * 0.0311));
        b = new Line((int)Math.Round(rate * 0.0379));
        c = new Line((int)Math.Round(rate * 0.0437));
        d = new Line((int)Math.Round(rate * 0.0533));
    }

    public void Mix(ref double left, ref double right)
    {
        double w = a.Read(), x = b.Read(), y = c.Read(), z = d.Read();
        double decay = 0.76 + (Size-0.5)*0.4;
        a.Write(SendL, (w + x + y + z) * 0.5, decay);
        b.Write(SendR, (w - x + y - z) * 0.5, decay);
        c.Write(SendR, (w + x - y - z) * 0.5, decay);
        d.Write(-SendL, (w - x - y + z) * 0.5, decay);
        left += 0.24 * (w + y - z);
        right += 0.24 * (x + z + y);
        SendL = SendR = 0;
    }
}
