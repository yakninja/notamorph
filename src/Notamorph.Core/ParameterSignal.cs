using System;

namespace Notamorph.Core;

/// <summary>An immutable expression. Smoothing state belongs to a playback instance.</summary>
public sealed class ParameterSignal
{
    public string Name { get; }
    public string Operation { get; }
    public double A { get; }
    public double B { get; }
    public ParameterSignal? Input { get; }
    public double Default { get; }
    public int Depth { get; }
    public string Key { get; }

    public ParameterSignal(string name, double initial)
    {
        if (string.IsNullOrWhiteSpace(name) || !double.IsFinite(initial)) throw new ArgumentException("Invalid parameter name or default.");
        Name = name; A = Default = initial; Operation = "param"; Depth = 1;
        Key = FormattableString.Invariant($"{name.Length}:{name}={initial:R}");
    }

    public ParameterSignal(ParameterSignal input, string operation, double a, double b = 0)
    {
        Name = input.Name; Input = input; Operation = operation; A = a; B = b; Depth = input.Depth + 1;
        if (Depth > 64 || !double.IsFinite(a) || !double.IsFinite(b) || (operation == "smooth" && a < 0) ||
            (operation == "clamp" && a > b)) throw new ArgumentException("Invalid parameter signal arguments or depth.");
        Default = Transform(input.Default);
        Key = input.Key + FormattableString.Invariant($"/{operation}({a:R},{b:R})");
    }

    public double Transform(double value) => Operation switch
    {
        "add" => value + A, "sub" => value - A, "mul" => value * A,
        "div" => A != 0 ? value / A : throw new DivideByZeroException(),
        "range" => A + (B - A) * value,
        "clamp" => Math.Clamp(value, A, B),
        "gt" => value > A ? 1 : 0,
        "lt" => value < A ? 1 : 0,
        "eq" => value == A ? 1 : 0,
        "smooth" or "param" => value,
        _ => throw new ArgumentException("Unknown parameter operation " + Operation)
    };
}
