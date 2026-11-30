using System;
using System.Collections.Generic;
using Notamorph.Core;

namespace Notamorph.Dsp;

// Prepared notes hold the strong references, including during a release from a previous score.
internal sealed class LiveParameters
{
    private readonly Dictionary<string, double> inputs = new();
    private readonly Dictionary<string, WeakReference<LiveValue>> bindings = new();
    private readonly int rate;
    public LiveParameters(int rate) => this.rate = rate;

    public LiveValue Bind(ParameterSignal expr)
    {
        if (bindings.TryGetValue(expr.Key, out var weak) && weak.TryGetTarget(out var existing)) return existing;
        var parent = expr.Input == null ? null : Bind(expr.Input);
        var value = new LiveValue(expr, parent, rate, inputs.TryGetValue(expr.Name, out var raw) ? raw : RootDefault(expr));
        bindings[expr.Key] = new WeakReference<LiveValue>(value);
        return value;
    }

    private static double RootDefault(ParameterSignal expr) => expr.Input == null ? expr.Default : RootDefault(expr.Input);

    public void Set(string name, double value, int frame)
    {
        if (string.IsNullOrWhiteSpace(name) || !double.IsFinite(value)) throw new ArgumentException("Expected a named finite parameter.");
        if (inputs.TryGetValue(name, out var previous) && previous == value) return;
        inputs[name] = value;
        foreach (var weak in bindings.Values)
            if (weak.TryGetTarget(out var binding) && binding.Name == name) binding.Set(value, frame);
    }

    public void Prune()
    {
        var dead = new List<string>();
        foreach (var entry in bindings) if (!entry.Value.TryGetTarget(out _)) dead.Add(entry.Key);
        foreach (var key in dead) bindings.Remove(key);
    }
}

internal sealed class LiveValue
{
    private readonly ParameterSignal expression;
    private readonly LiveValue? parent;
    private readonly double duration;
    private int start;
    private double from, target;
    public string Name => expression.Name;

    public LiveValue(ParameterSignal expression, LiveValue? parent, int rate, double initial)
    {
        this.expression = expression; this.parent = parent;
        duration = expression.Operation == "smooth" ? rate * expression.A : 0;
        from = target = Final(initial);
    }

    private double Final(double raw) => expression.Transform(parent?.Final(raw) ?? raw);
    public double At(int frame)
    {
        if (expression.Operation == "param") return target;
        if (expression.Operation != "smooth") return expression.Transform(parent!.At(frame));
        double elapsed = frame - start;
        return elapsed >= duration || from == target ? target : from + (target - from) * (elapsed / duration);
    }

    public void Set(double raw, int frame)
    {
        if (expression.Operation != "param" && expression.Operation != "smooth") return;
        double next = Final(raw);
        if (target == next) return;
        from = At(frame); target = next; start = frame;
    }
}
