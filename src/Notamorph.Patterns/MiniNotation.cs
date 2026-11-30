using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Notamorph.Core;

namespace Notamorph.Patterns;

public sealed class MiniNotationException : Exception
{
    public int Offset { get; }
    internal MiniNotationException(int offset, string message) : base(message) => Offset = offset;
}

public static class MiniNotation
{
    /// <summary>Decode each atom during compilation. Errors use offsets into the original string.</summary>
    public static EventStream<T> Parse<T>(string text, Func<string, T> decode, Action<int>? charge = null) =>
        new Reader<T>(text, decode, charge).Read();

    private sealed class Reader<T>
    {
        private readonly string text;
        private readonly Func<string, T> decode;
        private readonly Action<int>? charge;
        private int pos, depth;
        private const int MaxCount = 4096;
        internal Reader(string text, Func<string, T> decode, Action<int>? charge)
        { this.text = text; this.decode = decode; this.charge = charge; }
        private char Current => pos < text.Length ? text[pos] : '\0';
        private void Space() { while (pos < text.Length && char.IsWhiteSpace(Current)) pos++; }
        private MiniNotationException Error(string message) => new MiniNotationException(pos, message);

        internal EventStream<T> Read()
        {
            var result = Group('\0', false);
            if (pos != text.Length) throw Error("Unexpected group delimiter.");
            return result;
        }

        private EventStream<T> Group(char end, bool alternate)
        {
            if (++depth > 48) throw Error("Mini-notation nesting limit exceeded.");
            var voices = new List<EventStream<T>>();
            do
            {
                var sequence = new List<(EventStream<T> Stream, int Weight)>();
                Space();
                while (Current != end && Current != ',' && pos < text.Length)
                {
                    int repeats = 1, weight = 1;
                    var item = Item();
                    while (true)
                    {
                        if (Current == '!') { pos++; repeats = Count(); }
                        else if (Current == '@') { pos++; weight = Count(); }
                        else if (Current == '*' || Current == '/')
                        {
                            char op = text[pos++];
                            var factor = Count();
                            item = item.Fast(op == '*' ? new MusicalTime(factor) : new MusicalTime(1, factor));
                        }
                        else if (Current == '(') item = Euclidean(item);
                        else if (Current == '?')
                        {
                            int salt = pos++;
                            double probability = 0.5;
                            if (char.IsDigit(Current) || Current == '.')
                            {
                                int start = pos;
                                while (char.IsDigit(Current) || Current == '.') pos++;
                                if (!double.TryParse(text.Substring(start, pos-start), NumberStyles.AllowDecimalPoint,
                                    CultureInfo.InvariantCulture, out probability) || probability > 1)
                                    throw new MiniNotationException(start, "Probability must be between 0 and 1.");
                            }
                            item = item.Where((_, time, seed) => EventStream<T>.RandomAt(time, seed, salt) >= probability);
                        }
                        else break;
                    }
                    if (sequence.Count + repeats > MaxCount) throw Error("Too many mini-notation slots.");
                    charge?.Invoke(repeats);
                    for (int i = 0; i < repeats; i++) sequence.Add((item, weight));
                    Space();
                }
                if (sequence.Count == 0) throw Error("Expected a pattern element.");
                if (alternate && sequence.Any(x => x.Weight != 1))
                {
                    int period = sequence.Sum(x => x.Weight);
                    voices.Add(EventStream<T>.Sequence(sequence).Fast(new MusicalTime(1, period)));
                }
                else if (sequence.Count == 1) voices.Add(sequence[0].Stream);
                else if (alternate) voices.Add(EventStream<T>.Alternate(sequence.Select(x => x.Stream)));
                else voices.Add(EventStream<T>.Sequence(sequence));
                if (Current != ',') break;
                pos++;
            } while (true);
            if (end != '\0')
            {
                if (Current != end) throw Error("Expected '" + end + "'.");
                pos++;
            }
            depth--;
            return voices.Count == 1 ? voices[0] : EventStream<T>.Stack(voices);
        }

        private EventStream<T> Item()
        {
            if (Current == '[') { pos++; return Group(']', false); }
            if (Current == '<') { pos++; return Group('>', true); }
            if (Current == '~') { pos++; return EventStream<T>.Silence; }
            int start = pos;
            while (pos < text.Length && !char.IsWhiteSpace(Current) && "[]<>,*/!@()?~".IndexOf(Current) < 0) pos++;
            if (pos == start) throw Error("Expected a note, sound, number, rest or group.");
            try { return EventStream<T>.Atom(decode(text.Substring(start, pos-start))); }
            catch (FormatException e) { throw new MiniNotationException(start, e.Message); }
        }

        private int Count(int min = 1)
        {
            int start = pos;
            while (char.IsDigit(Current)) pos++;
            if (!int.TryParse(text.Substring(start, pos-start), NumberStyles.None, CultureInfo.InvariantCulture,
                out int n) || n < min || n > MaxCount)
                throw new MiniNotationException(start, $"Expected an integer from {min} to {MaxCount}.");
            return n;
        }

        private void Require(char symbol)
        {
            Space();
            if (Current != symbol) throw Error("Expected '" + symbol + "'.");
            pos++;
            Space();
        }

        private EventStream<T> Euclidean(EventStream<T> item)
        {
            Require('(');
            int pulses = Count(0);
            Require(',');
            int steps = Count();
            Space();
            int rotation = 0;
            if (Current == ',') { Require(','); rotation = Count(0); }
            Require(')');
            if (pulses > steps) throw Error("Pulse count exceeds the step count.");
            charge?.Invoke(steps);
            return item.Euclid(pulses, steps, rotation);
        }
    }
}
