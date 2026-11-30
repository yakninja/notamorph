using System;
using System.Collections.Generic;
using System.Globalization;
using Notamorph.Core;
using Notamorph.Patterns;
using Music = Notamorph.Patterns.EventStream<Notamorph.Core.ControlValues>;

namespace Notamorph.Language;

public static partial class ScoreCompiler
{
    private sealed partial class Binder
    {
        private static Signal Periodic(string name) => new((time, _) =>
        {
            double t = Real(time - time.Floor());
            return name switch { "cosine" => 0.5 + 0.5 * Math.Cos(2*Math.PI*t),
                "triangle" => 1 - Math.Abs(2*t-1), "square" => t < 0.5 ? 1 : 0, _ => t };
        });

        private string Text(Expr e) => Eval(e.Args[0]) is Token text && !string.IsNullOrWhiteSpace(text.Value)
            ? text.Value : throw Fail(e.Token, DiagnosticCategory.Argument, "Expected a nonempty string.");

        private EventStream<double> Numbers(Expr e, object value) => value switch
        {
            MusicalTime n => EventStream<double>.Atom(Real(n)),
            Token t => Mini(t, NumericAtom),
            bool b => EventStream<double>.Atom(b ? 1 : 0),
            _ => throw Fail(e.Token, DiagnosticCategory.Type, "Expected a number or numeric pattern.")
        };

        private Music Euclid(Expr e, Music music)
        {
            if (e.Args.Length != 2 && e.Args.Length != 3) throw Fail(e.Token, DiagnosticCategory.Argument, "euclid expects 2 or 3 arguments.");
            int Integer(Expr arg)
            {
                var v = Number(Eval(arg),arg.Token);
                if (v.Denominator != 1) throw new FormatException("Euclidean rhythm requires integers.");
                return checked((int)v.Numerator);
            }
            int pulses = Integer(e.Args[0]), steps = Integer(e.Args[1]);
            if (steps < 1 || steps > 4096 || pulses < 0 || pulses > steps) throw new FormatException("Invalid Euclidean step or pulse count.");
            compileWork -= steps;
            if (compileWork < 0) throw Fail(e.Token,DiagnosticCategory.Limit,"Compilation work limit exceeded.");
            return music.Euclid(pulses,steps,e.Args.Length == 3 ? Integer(e.Args[2]) : 0);
        }

        private static double Calculate(string op, double a, double b) => op switch
        {
            "add" or "transpose" => a+b, "sub" => a-b, "mul" => a*b,
            _ => b == 0 ? throw new DivideByZeroException() : a/b
        };

        private static ControlValues Arithmetic(ControlValues v, string op, double n)
        {
            bool indexed = v.Note == null && v.Parameters.TryGetValue("n",out _);
            double result = Calculate(op,indexed ? v.Parameters["n"] : Core.Pitch.ToMidi(v.Note ?? "c4"),n);
            if (indexed && op != "transpose") return v.WithNumber("n",result);
            if (indexed && v.Sound == null) v = v.WithoutIndex();
            return v.WithNote(Midi(result));
        }

        private static string Midi(double n) => n >= 0 && n <= 127 && Math.Truncate(n) == n
            ? n.ToString(CultureInfo.InvariantCulture) : throw new FormatException("Expected an integer MIDI note from 0 to 127.");

        private sealed class NoteScale
        {
            private static readonly Dictionary<string,int[]> Modes = new(StringComparer.OrdinalIgnoreCase)
            {
                ["major"]=new[]{0,2,4,5,7,9,11}, ["minor"]=new[]{0,2,3,5,7,8,10},
                ["harmonic minor"]=new[]{0,2,3,5,7,8,11}, ["phrygian"]=new[]{0,1,3,5,7,8,10},
                ["phrygian dominant"]=new[]{0,1,4,5,7,8,10}, ["dorian"]=new[]{0,2,3,5,7,9,10},
                ["locrian"]=new[]{0,1,3,5,6,8,10}, ["chromatic"]=new[]{0,1,2,3,4,5,6,7,8,9,10,11},
                ["major pentatonic"]=new[]{0,2,4,7,9}, ["minor pentatonic"]=new[]{0,3,5,7,10}
            };
            private readonly int root;
            private readonly int[] offsets;
            public NoteScale(string text)
            {
                var parts = text.Split(':');
                string tonic = parts.Length == 1 ? "c4" : parts[0];
                if (!char.IsDigit(tonic.Length == 0 ? ' ' : tonic[tonic.Length-1])) tonic += "4";
                root = Core.Pitch.ToMidi(tonic);
                string mode = parts[parts.Length-1].Replace('_',' ').Replace('-',' ');
                if (parts.Length > 2 || !Modes.TryGetValue(mode,out offsets!)) throw new FormatException("Unknown scale '" + text + "'.");
            }
            public string Note(ControlValues v)
            {
                double degree = v.Parameters.TryGetValue("n",out double n) ? n : Core.Pitch.ToMidi(v.Note ?? "0");
                if (degree != Math.Truncate(degree)) throw new FormatException("Scale degrees must be integers.");
                int octave = checked((int)Math.Floor(degree / offsets.Length));
                int index = (int)(degree - (double)octave * offsets.Length);
                return Midi(root + octave*12.0 + offsets[index]);
            }
        }
    }
}
