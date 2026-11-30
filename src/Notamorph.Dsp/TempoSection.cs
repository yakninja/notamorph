using System;
using System.Numerics;
using Notamorph.Core;

namespace Notamorph.Dsp;

public enum ApplyMode { Immediate, NextBeat, NextCycle, NextBar }

internal readonly struct TempoSection
{
    public readonly int Frame, Rate;
    public readonly MusicalTime Cycle, Cpm;
    public TempoSection(int frame, MusicalTime cycle, MusicalTime cpm, int rate)
    { Frame = frame; Cycle = cycle; Cpm = cpm; Rate = rate; }
    public MusicalTime CycleAt(int frame) => Cycle + new MusicalTime(frame - Frame, Rate * 60L) * Cpm;
    public int FrameAt(MusicalTime cycle, int limit)
    {
        var delta = cycle - Cycle;
        BigInteger n = (BigInteger)delta.Numerator * Rate * 60 * Cpm.Denominator;
        BigInteger d = (BigInteger)delta.Denominator * Cpm.Numerator;
        var frames = n.Sign <= 0 ? n / d : (n + d - 1) / d;
        return (int)BigInteger.Max(0, BigInteger.Min(limit, Frame + frames));
    }
}
