using System;
using System.Buffers.Binary;
using System.IO;

namespace Notamorph.Samples;

/// <summary>Predecoded, immutable mono or stereo PCM. Share the sample across renderers and onsets.</summary>
public sealed class WaveSample
{
    private readonly float[] pcm;
    public int Rate { get; }
    public int Channels { get; }
    public int Frames => pcm.Length / Channels;

    internal WaveSample(float[] pcm, int rate, int channels)
    {
        this.pcm = pcm; Rate = rate; Channels = channels;
    }

    /// <summary>Read a little-endian RIFF WAVE containing 8/16/24/32-bit PCM or 32-bit IEEE float.</summary>
    public static WaveSample Decode(ReadOnlySpan<byte> wav)
    {
        if (wav.Length < 12 || Tag(wav) != "RIFF" || Tag(wav.Slice(8)) != "WAVE")
            throw new InvalidDataException("Expected a RIFF WAVE file.");
        long limit = 8L + BinaryPrimitives.ReadUInt32LittleEndian(wav.Slice(4));
        if (limit > wav.Length || limit < 12) throw new InvalidDataException("Invalid RIFF length.");
        ReadOnlySpan<byte> format = default, data = default;
        for (long at = 12; at < limit;)
        {
            if (limit - at < 8) throw new InvalidDataException("Incomplete WAV chunk header.");
            var header = wav.Slice((int)at, 8);
            uint length = BinaryPrimitives.ReadUInt32LittleEndian(header.Slice(4));
            long next = at + 8 + length + (length & 1);
            if (next > limit) throw new InvalidDataException("Incomplete WAV chunk.");
            var chunk = wav.Slice((int)at + 8, (int)length);
            switch (Tag(header))
            {
                case "fmt ": format = chunk; break;
                case "data": data = chunk; break;
            }
            at = next;
        }
        if (format.Length < 16 || data.IsEmpty) throw new InvalidDataException("Missing WAV format or audio.");
        int kind = BinaryPrimitives.ReadUInt16LittleEndian(format);
        int channels = BinaryPrimitives.ReadUInt16LittleEndian(format.Slice(2));
        int rate = BinaryPrimitives.ReadInt32LittleEndian(format.Slice(4));
        int align = BinaryPrimitives.ReadUInt16LittleEndian(format.Slice(12));
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(format.Slice(14));
        if ((channels != 1 && channels != 2) || !(kind == 1 && bits is 8 or 16 or 24 or 32 || kind == 3 && bits == 32))
            throw new NotSupportedException("Use mono or stereo integer PCM or Float32 WAV.");
        if (rate < 1 || align != channels * bits / 8 || data.Length % align != 0)
            throw new InvalidDataException("Invalid WAV rate or frame alignment.");
        int width = bits / 8;
        var pcm = new float[data.Length / width];
        for (int i = 0; i < pcm.Length; i++)
        {
            var word = data.Slice(i * width);
            pcm[i] = width switch
            {
                1 => (word[0] - 128) / 128f,
                2 => BinaryPrimitives.ReadInt16LittleEndian(word) / 32768f,
                3 => ((word[0] << 8 | word[1] << 16 | word[2] << 24) >> 8) / 8388608f,
                _ => kind == 1 ? BinaryPrimitives.ReadInt32LittleEndian(word) / 2147483648f :
                    BitConverter.Int32BitsToSingle(BinaryPrimitives.ReadInt32LittleEndian(word))
            };
            if (!float.IsFinite(pcm[i])) throw new InvalidDataException("WAV contains a nonfinite sample.");
        }
        return new WaveSample(pcm, rate, channels);
    }

    private static string Tag(ReadOnlySpan<byte> data) =>
        System.Text.Encoding.ASCII.GetString(data.Slice(0, 4));

    /// <summary>Read one source frame with no interpolation. Out-of-range frames are silent.</summary>
    public void ReadFrame(int frame, out double left, out double right)
    {
        if ((uint)frame >= (uint)Frames) { left = right = 0; return; }
        int index = frame * Channels;
        left = pcm[index];
        right = Channels == 1 ? left : pcm[index + 1];
    }

    public void Read(double position, out double left, out double right)
    {
        if (!(position >= 0 && position < Frames)) { left = right = 0; return; }
        ReadSegment(position, 0, Frames, false, out left, out right);
    }

    public void ReadSegment(double position, int begin, int end, bool loop, out double left, out double right)
    {
        if (begin < 0 || end > Frames || end <= begin || !double.IsFinite(position)) { left = right = 0; return; }
        if (position < begin || position >= end)
        {
            if (!loop) { left = right = 0; return; }
            double width = end - begin;
            position = begin + (((position - begin) % width) + width) % width;
        }
        int frame = (int)position;
        double fraction = position - frame;
        int i = frame * Channels, j = (frame + 1 < end ? frame + 1 : loop ? begin : frame) * Channels;
        left = pcm[i] + ((double)pcm[j] - pcm[i]) * fraction;
        right = Channels == 1 ? left : pcm[i + 1] + ((double)pcm[j + 1] - pcm[i + 1]) * fraction;
    }
}
