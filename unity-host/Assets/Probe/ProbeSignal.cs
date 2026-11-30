using System;

namespace Notamorph.Probe
{
    public static class ProbeSignal
    {
        public const int BlockFrames = 2048;

        // Each block starts with a stereo sync word and its 16-bit sequence number.
        // Pulse spacing leaves room for resampling in the capture path.
        public static void Fill(float[] stereo, long firstFrame, int rate, float gain)
        {
            for (int sample = 0; sample < stereo.Length; sample += 2)
            {
                long frame = firstFrame + sample / 2;
                int offset = (int)(frame % BlockFrames);
                int block = (int)(frame / BlockFrames);
                float tone = 0.08f * (float)Math.Sin(2 * Math.PI * 233 * frame / rate);
                float left = tone;
                float right = tone;
                if (offset >= 32 && offset < 40) left += 0.65f;
                if (offset >= 64 && offset < 72) right -= 0.48f;
                if (offset >= 96 && offset < 352 && (offset - 96) % 16 < 8)
                {
                    int bit = (offset - 96) / 16;
                    left += ((block >> bit) & 1) == 1 ? 0.28f : -0.28f;
                }
                stereo[sample] = gain * left;
                stereo[sample + 1] = gain * right;
            }
        }
    }
}
