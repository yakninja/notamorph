using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Numerics;
using Notamorph.Core;
using Notamorph.Patterns;
using Music = Notamorph.Patterns.EventStream<Notamorph.Core.ControlValues>;

namespace Notamorph.Language;

public static partial class ScoreCompiler
{
    public static Composition Compile(string source)
    {
        if (source == null) throw new ArgumentNullException(nameof(source));
        if (source.Length > 65536) throw new ScoreException(source, 0, DiagnosticCategory.Limit, "Source exceeds 65536 characters.");
        return new Binder(source).Compile();
    }

    private sealed class Signal
    {
        internal readonly Func<MusicalTime, int, double> At;
        internal readonly int Depth;
        internal Signal(Func<MusicalTime, int, double> at, int depth = 1) { At = at; Depth = depth; }
    }

    private sealed partial class Binder
    {
        private readonly string source;
        private readonly Dictionary<string, object> lets = new Dictionary<string, object>(StringComparer.Ordinal);
        private readonly List<ScoreTrack> tracks = new List<ScoreTrack>();
        private readonly HashSet<string> ids = new HashSet<string>(StringComparer.Ordinal);
        // One parser/evaluator instance per score. No ambient state or reflection.
        private MusicalTime tempo = 30;
        private int anonymous;
        private int compileWork = 262144;
        internal Binder(string source) => this.source = source;

        private ScoreException Fail(Token token, DiagnosticCategory category, string message) =>
            new ScoreException(source, token.Offset, category, message);

        internal Composition Compile()
        {
            foreach (var statement in new Parser(source).Statements())
            {
                var name = statement.Name;
                var expr = statement.Value;
                if (statement.Kind == StatementKind.Expression && expr.Form == Form.Call && expr.Receiver == null
                    && FunctionRegistry.Find(FunctionTarget.TempoStatement, expr.Token.Value) != null)
                {
                    ValidateCall(expr, FunctionTarget.TempoStatement);
                    var value = Number(Eval(expr.Args[0]), expr.Args[0].Token);
                    if (value <= 0) throw Fail(expr.Token, DiagnosticCategory.Argument, "Tempo must be positive.");
                    try { tempo = expr.Token.Value == "setcps" ? value * 60 : expr.Token.Value == "setbpm" ? value / 4 : value; }
                    catch (OverflowException e) { throw Fail(expr.Token, DiagnosticCategory.Argument, e.Message); }
                    continue;
                }
                object result = Eval(expr);
                if (statement.Kind == StatementKind.Binding)
                {
                    if (name.Value.Contains('$') || name.Value == "true" || name.Value == "false" || name.Value == "let")
                        throw Fail(name, DiagnosticCategory.Name, "Invalid binding name.");
                    if (!lets.TryAdd(name.Value, result)) throw Fail(name, DiagnosticCategory.Name, "Duplicate binding '" + name.Value + "'.");
                    continue;
                }
                var stream = AsMusic(result, expr.Token);
                if (statement.Kind == StatementKind.Track && name.Value == "_$") continue;
                string id = statement.Kind == StatementKind.Expression || name.Value == "$" ? "#" + (++anonymous) : name.Value;
                if (!ids.Add(id)) throw Fail(name, DiagnosticCategory.Name, "Duplicate track '" + id + "'.");
                tracks.Add(new ScoreTrack(id, stream, name.Offset));
            }
            return new Composition(source, tempo, tracks);
        }

        private object Eval(Expr e)
        {
            if (--compileWork < 0) throw Fail(e.Token, DiagnosticCategory.Limit, "Compilation work limit exceeded.");
            try
            {
                switch (e.Form)
                {
                    case Form.Literal: return e.Token.Kind == Kind.Text ? (object)e.Token : Fraction(e.Token.Value);
                    case Form.Name:
                        if (lets.TryGetValue(e.Token.Value, out var found)) return found;
                        switch (e.Token.Value)
                        {
                            case "true": return true;
                            case "false": return false;
                            case "silence": return Music.Silence;
                            case "sine": return new Signal((t, _) => 0.5 + 0.5 * Math.Sin(2 * Math.PI * Real(t)));
                            case "cosine": case "triangle": case "square": case "saw":
                                return Periodic(e.Token.Value);
                            case "rand": return new Signal((t, seed) => Music.RandomAt(t, seed, e.Token.Offset));
                        }
                        throw Fail(e.Token, DiagnosticCategory.Name, "Unknown name '" + e.Token.Value + "'.");
                    case Form.Negate: return 0 - Number(Eval(e.Args[0]), e.Token);
                    case Form.Binary:
                        var a = Number(Eval(e.Args[0]), e.Token);
                        var b = Number(Eval(e.Args[1]), e.Token);
                        return e.Token.Value switch { "+" => a+b, "-" => a-b, "*" => a*b, _ => a/b };
                    case Form.Call: return Call(e);
                    default: throw Fail(e.Token, DiagnosticCategory.Type, "A lambda is only valid as the transformation in every.");
                }
            }
            catch (ArithmeticException ex) { throw Fail(e.Token, DiagnosticCategory.Argument, ex.Message); }
            catch (FormatException ex) { throw Fail(e.Token, DiagnosticCategory.Argument, ex.Message); }
        }

        private static MusicalTime Fraction(string text)
        {
            int dot = text.IndexOf('.');
            string digits = text.Replace(".", "");
            if (digits.Length > 40) throw new FormatException("Number exceeds precision limit.");
            var n = BigInteger.Parse(digits, CultureInfo.InvariantCulture);
            var d = dot < 0 ? BigInteger.One : BigInteger.Pow(10, text.Length-dot-1);
            var gcd = BigInteger.GreatestCommonDivisor(n, d);
            return new MusicalTime((long)(n/gcd), (long)(d/gcd));
        }

        private static double Real(MusicalTime value) => (double)value.Numerator / value.Denominator;
        private MusicalTime Number(object value, Token token) => value is MusicalTime number ? number
            : throw Fail(token, DiagnosticCategory.Type, "Expected a number.");
        private Music AsMusic(object value, Token token) => value as Music
            ?? throw Fail(token, DiagnosticCategory.Type, "Expected a musical pattern.");
        private void ValidateCall(Expr e, FunctionTarget target)
        {
            var signature = FunctionRegistry.Find(target, e.Token.Value);
            if (signature == null)
                throw Fail(e.Token, DiagnosticCategory.Name, $"Unknown {target} function '{e.Token.Value}'.");
            if (signature.Arity is int n && e.Args.Length != n)
                throw Fail(e.Token, DiagnosticCategory.Argument, $"'{signature.Name}' expects {n} argument(s).");
        }

        private EventStream<T> Mini<T>(Token token, Func<string, T> decode)
        {
            void Charge(int count)
            {
                compileWork -= count;
                if (compileWork < 0) throw Fail(token, DiagnosticCategory.Limit, "Expanded pattern exceeds the compilation limit.");
            }
            Charge(token.Value.Length);
            try { return MiniNotation.Parse(token.Value, decode, Charge); }
            catch (MiniNotationException ex)
            {
                int offset = token.Offset + 1;
                for (int i = 0; i < ex.Offset; i++, offset++) if (source[offset] == '\\') offset++;
                throw new ScoreException(source, offset, DiagnosticCategory.MiniNotation, ex.Message);
            }
        }

        private static double NumericAtom(string text)
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value)
                || double.IsNaN(value) || double.IsInfinity(value))
                throw new FormatException("Expected a finite numeric pattern element.");
            return value;
        }

        private static string Pitch(string text)
        {
            Core.Pitch.ToMidi(text);
            return text;
        }

        private object Call(Expr e)
        {
            string fn = e.Token.Value;
            object? receiver = e.Receiver == null ? null : Eval(e.Receiver);
            if (receiver != null && !(receiver is Signal) && !(receiver is ParameterSignal) && !(receiver is Music))
                throw Fail(e.Token, DiagnosticCategory.Type, "Methods require a signal or musical pattern.");
            ValidateCall(e, receiver == null ? FunctionTarget.Standalone :
                receiver is Signal or ParameterSignal ? FunctionTarget.Signal : FunctionTarget.Pattern);
            if (receiver is Signal input && input.Depth >= 64)
                throw Fail(e.Token, DiagnosticCategory.Limit, "Signal nesting limit exceeded.");
            if (receiver == null) return Construct(e);
            if (receiver is ParameterSignal parameter)
            {
                if (fn is "fast" or "slow") throw Fail(e.Token, DiagnosticCategory.Type, "Game parameters use playback seconds.");
                double a = Real(Number(Eval(e.Args[0]), e.Token));
                double b = e.Args.Length == 2 ? Real(Number(Eval(e.Args[1]), e.Token)) : 0;
                try { return new ParameterSignal(parameter, fn, a, b); }
                catch (ArgumentException ex) { throw Fail(e.Token, DiagnosticCategory.Argument, ex.Message); }
            }
            if (receiver is Signal operand && fn is "add" or "sub" or "mul" or "div")
            {
                double n = Real(Number(Eval(e.Args[0]), e.Token));
                if (fn == "div" && n == 0) throw new DivideByZeroException();
                return new Signal((t,seed) => Calculate(fn,operand.At(t,seed),n), operand.Depth+1);
            }
            if (receiver is Signal temporal && fn is "gt" or "lt" or "eq" or "clamp")
            {
                double a = Real(Number(Eval(e.Args[0]), e.Token));
                double b = fn == "clamp" ? Real(Number(Eval(e.Args[1]), e.Token)) : 0;
                if (fn == "clamp" && a > b) throw Fail(e.Token, DiagnosticCategory.Argument, "Clamp minimum exceeds maximum.");
                return new Signal((t, seed) => {
                    double v = temporal.At(t, seed);
                    return fn switch { "gt" => v > a ? 1 : 0, "lt" => v < a ? 1 : 0, "eq" => v == a ? 1 : 0, _ => Math.Clamp(v,a,b) };
                }, temporal.Depth + 1);
            }
            if (fn == "fast" || fn == "slow")
            {
                var factor = Number(Eval(e.Args[0]), e.Token);
                if (factor <= 0) throw Fail(e.Token, DiagnosticCategory.Argument, "Time factor must be positive.");
                if (fn == "slow") factor = 1 / factor;
                if (receiver is Signal signal) return new Signal((time, seed) => signal.At(time * factor, seed), signal.Depth + 1);
                return AsMusic(receiver, e.Token).Fast(factor);
            }
            if (fn == "range")
            {
                if (!(receiver is Signal signal)) throw Fail(e.Token, DiagnosticCategory.Type, "range requires a signal.");
                double low = Real(Number(Eval(e.Args[0]), e.Token)), high = Real(Number(Eval(e.Args[1]), e.Token));
                return new Signal((t, seed) => low + (high-low) * signal.At(t, seed), signal.Depth + 1);
            }
            var music = AsMusic(receiver, e.Token);
            switch (fn)
            {
                case "_pianoroll": return music.Map((v, _, _) => v.WithPianoRoll());
                case "every": return Every(e, music);
                case "rev": return music.Reverse();
                case "early": case "late":
                    var offset = Number(Eval(e.Args[0]), e.Token);
                    return music.Late(fn == "early" ? 0-offset : offset);
                case "euclid": return Euclid(e,music);
                case "struct":
                    var rhythm = Eval(e.Args[0]);
                    return music.Structure(rhythm is Token mask
                    ? Mini(mask, x => x == "t" ? 1 : x == "f" ? 0 : NumericAtom(x)) : Numbers(e,rhythm));
                case "degrade": case "degradeBy":
                    double probability = fn == "degrade" ? 0.5 : Real(Number(Eval(e.Args[0]),e.Token));
                    if (probability < 0 || probability > 1) throw new FormatException("Probability must be between 0 and 1.");
                    return music.Where((_,t,seed) => Music.RandomAt(t,seed,e.Token.Offset) >= probability);
                case "scale":
                    var scale = new NoteScale(Text(e));
                    return music.Map((v,_,_) => v.WithoutIndex().WithNote(scale.Note(v)));
                case "bank":
                    string bank = Text(e);
                    return music.Map((v,_,_) => v.WithBank(bank));
                case "add": case "sub": case "mul": case "div": case "transpose":
                    var operandValue = Eval(e.Args[0]);
                    if (operandValue is MusicalTime amount)
                    {
                        double scalar = Real(amount);
                        if (fn == "div" && scalar == 0) throw new DivideByZeroException();
                        return music.Map((v,_,_) => Arithmetic(v,fn,scalar));
                    }
                    return music.Bind(Numbers(e,operandValue),(v,n) => Arithmetic(v,fn,n));
                case "s": case "sound": case "note":
                    return music.Bind(Selector(e), (current, selected) => fn == "note"
                        ? current.WithNote(selected.Note!) : ApplySound(current, selected));
                case "mask": case "when": return Gate(e, music);
                default: return NumericControl(e, music);
            }
        }

        private object Construct(Expr e)
        {
            switch (e.Token.Value)
            {
                case "n": return Numbers(e,Eval(e.Args[0])).Map((n,_,_) => new ControlValues().WithNumber("n", n));
                case "param":
                    if (!(Eval(e.Args[0]) is Token name) || string.IsNullOrWhiteSpace(name.Value))
                        throw Fail(e.Args[0].Token, DiagnosticCategory.Argument, "Expected a nonempty parameter name.");
                    return new ParameterSignal(name.Value, Real(Number(Eval(e.Args[1]), e.Token)));
                case "note": case "s": case "sound": return Selector(e);
                case "silence": return Music.Silence;
                case "stack": case "cat": case "fastcat":
                    var items = e.Args.Select(x => AsMusic(Eval(x), x.Token)).ToArray();
                    if (e.Token.Value == "stack") return Music.Stack(items);
                    if (e.Token.Value == "cat") return Music.Alternate(items);
                    return Music.Sequence(items.Select(x => (x, 1)).ToArray());
                default: throw Fail(e.Token, DiagnosticCategory.Name, "Unknown function '" + e.Token.Value + "'.");
            }
        }

        private Music Selector(Expr e)
        {
            bool note = e.Token.Value == "note";
            var arg = Eval(e.Args[0]);
            if (note && arg is MusicalTime midi)
            {
                if (midi.Denominator != 1 || midi < 0 || midi > 127)
                    throw Fail(e.Args[0].Token, DiagnosticCategory.Argument, "MIDI note must be an integer from 0 to 127.");
                return Music.Atom(new ControlValues(note: midi.ToString()));
            }
            if (!(arg is Token literal)) throw Fail(e.Token, DiagnosticCategory.Type, "Expected a mini-notation string.");
            return Mini(literal, text => note ? new ControlValues(note: Pitch(text)) : Sound(text));
        }

        private Music Gate(Expr e, Music music)
        {
            object gate = Eval(e.Args[0]);
            if (gate is ParameterSignal live) return music.Map((v, _, _) => v.When(live));
            if (gate is bool flag) return flag ? music : Music.Silence;
            if (gate is MusicalTime level) return level == 0 ? Music.Silence : music;
            if (gate is Signal predicate) return music.Where((_, t, seed) => predicate.At(t, seed) != 0);
            if (gate is Token mask) return music.GateAtOnset(Mini(mask, NumericAtom));
            throw Fail(e.Token, DiagnosticCategory.Type, "Expected a boolean or numeric mask.");
        }

        private Music NumericControl(Expr e, Music music)
        {
            string fn = e.Token.Value;
            var value = Eval(e.Args[0]);
            if (fn == "loop" && value is bool loop) return music.Map((v,_,_) => v.WithNumber(fn,loop ? 1 : 0));
            if (value is MusicalTime number)
            {
                var n = CheckedControl(fn, Real(number));
                return music.Map((v, _, __) => v.WithNumber(fn, n));
            }
            if (value is ParameterSignal live)
            {
                if (!(fn is "gain" or "pan" or "lpf" or "hpf" or "bpf")) throw Fail(e.Token, DiagnosticCategory.Type,
                    "Held parameter controls support gain, pan and filter cutoff.");
                return music.Map((v, _, _) => v.WithLiveControl(fn, live));
            }
            if (value is Signal modulation)
                return music.Map((v, t, seed) => v.WithNumber(fn, CheckedControl(fn, modulation.At(t, seed))));
            if (value is Token pattern)
                return music.Bind(Mini(pattern, x => CheckedControl(fn, NumericAtom(x))), (v, n) => v.WithNumber(fn, n));
            throw Fail(e.Token, DiagnosticCategory.Type, "Expected a number, signal or numeric pattern.");
        }

        private static double CheckedControl(string name, double value)
        {
            if (name == "gain" && value < 0) throw new FormatException("Gain must be nonnegative.");
            return value;
        }

        private static ControlValues Sound(string text)
        {
            int colon = text.IndexOf(':');
            if (colon < 0) return new ControlValues(sound: text);
            if (colon == 0 || !int.TryParse(text.Substring(colon+1), NumberStyles.None, CultureInfo.InvariantCulture, out int index))
                throw new FormatException("Invalid sample index in '" + text + "'.");
            return new ControlValues(sound: text.Substring(0, colon)).WithNumber("n", index);
        }

        private static ControlValues ApplySound(ControlValues value, ControlValues sound)
        {
            var result = value.WithSound(sound.Sound!);
            if (value.Sound == null && value.Parameters.TryGetValue("n", out var degree)) result = result.WithNumber("n",degree);
            return sound.Parameters.TryGetValue("n", out var index) ? result.WithNumber("n", index) : result;
        }

        private Music Every(Expr e, Music music)
        {
            var n = Number(Eval(e.Args[0]), e.Token);
            if (n.Denominator != 1 || n < 1 || n > int.MaxValue) throw Fail(e.Token, DiagnosticCategory.Argument, "every requires a positive integer.");
            var lambda = e.Args[1];
            if (lambda.Form != Form.Lambda) throw Fail(lambda.Token, DiagnosticCategory.Type, "Expected p => p.method(...).");
            var body = lambda.Args[0];
            var root = body;
            while (root.Receiver != null) root = root.Receiver;
            if (body.Form != Form.Call || root.Form != Form.Name || root.Token.Value != lambda.Token.Value)
                throw Fail(body.Token, DiagnosticCategory.Type, "Lambda must be a chain on its pattern parameter.");
            string parameter = lambda.Token.Value;
            bool existed = lets.TryGetValue(parameter, out var previous);
            lets[parameter] = music;
            try { return music.Every((int)n.Numerator, AsMusic(Eval(body), body.Token)); }
            finally { if (existed) lets[parameter] = previous!; else lets.Remove(parameter); }
        }
    }
}
