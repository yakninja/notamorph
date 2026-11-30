using System;
using System.Globalization;

namespace Notamorph.Core;

public static class Pitch
{
    public static int ToMidi(string text)
    {
        if (int.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out int midi) && midi <= 127)
            return midi;
        if (text.Length >= 2)
        {
            int natural = char.ToLowerInvariant(text[0]) switch
            {
                'c' => 0, 'd' => 2, 'e' => 4, 'f' => 5, 'g' => 7, 'a' => 9, 'b' => 11, _ => -1
            };
            int accidental = text[1] switch { 'b' => -1, '#' or 's' => 1, _ => 0 };
            int index = accidental == 0 ? 1 : 2;
            if (natural >= 0 && int.TryParse(text.Substring(index), NumberStyles.AllowLeadingSign,
                CultureInfo.InvariantCulture, out int octave))
            {
                long pitch = (octave + 1L) * 12 + natural + accidental;
                if (pitch >= 0 && pitch <= 127) return (int)pitch;
            }
        }
        throw new FormatException("Invalid note '" + text + "'.");
    }
}
