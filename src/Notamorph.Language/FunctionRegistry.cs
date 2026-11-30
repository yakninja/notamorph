using System;
using System.Collections.Generic;
using System.Linq;

namespace Notamorph.Language;

public enum FunctionTarget { Standalone, Pattern, Signal, TempoStatement }

public sealed class FunctionSignature
{
    public string Name { get; }
    public FunctionTarget Target { get; }
    /// <summary>Null for variadic composition functions.</summary>
    public int? Arity { get; }
    internal FunctionSignature(string name, FunctionTarget target, int? arity)
    { Name = name; Target = target; Arity = arity; }
}

/// <summary>The exact call surface accepted by the text compiler.</summary>
public static class FunctionRegistry
{
    private static readonly Dictionary<(FunctionTarget, string), FunctionSignature> Lookup = new();
    public static IReadOnlyList<FunctionSignature> Signatures { get; }

    static FunctionRegistry()
    {
        Register(FunctionTarget.TempoStatement, 1, "setcpm setcps setbpm");
        Register(FunctionTarget.Standalone, 1, "s sound note n");
        Register(FunctionTarget.Standalone, 0, "silence");
        Register(FunctionTarget.Standalone, null, "stack cat fastcat");
        Register(FunctionTarget.Pattern, 0, "_pianoroll");
        Register(FunctionTarget.Pattern, 2, "every");
        Register(FunctionTarget.Pattern, null, "euclid");
        Register(FunctionTarget.Pattern, 0, "rev degrade");
        Register(FunctionTarget.Pattern, 1, "early late struct degradeBy add sub mul div n scale transpose velocity legato bpf hpq bpq lpenv lpa lpd lps lpr roomsize distort phaser bank speed begin end loop");
        Register(FunctionTarget.Signal, 1, "add sub mul div");
        Register(FunctionTarget.Pattern, 1, "fast slow s sound note mask when gain pan freq attack decay sustain release lpf hpf lpq delay delaytime delayfeedback room orbit");
        Register(FunctionTarget.Standalone, 2, "param");
        Register(FunctionTarget.Signal, 2, "range clamp");
        Register(FunctionTarget.Signal, 1, "smooth gt lt eq");
        Register(FunctionTarget.Signal, 1, "fast slow");
        Signatures = Array.AsReadOnly(Lookup.Values.OrderBy(s => s.Name, StringComparer.Ordinal)
            .ThenBy(s => s.Target).ToArray());
    }

    private static void Register(FunctionTarget target, int? arity, string names)
    {
        foreach (string name in names.Split(' '))
            Lookup.Add((target, name), new FunctionSignature(name, target, arity));
    }

    public static FunctionSignature? Find(FunctionTarget target, string name) =>
        Lookup.TryGetValue((target, name), out var signature) ? signature : null;
}
