using System;
using System.Linq;
using Notamorph.Core;
using Notamorph.Patterns;
using Notamorph.Language;
using UnityEngine;

internal static class CorePackageCheck
{
    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
    private static void Verify()
    {
        var pattern = CyclePattern.Sequence("c4 d4 e4 f4".Split(' ')
            .Select(note => CyclePattern.Atom(new ControlValues(note: note))).ToArray());
        var context = new QueryContext("web-check");
        var split = new MusicalTime(3, 8);
        var events = pattern.Query(new TimeRange(0, split), context)
            .Concat(pattern.Query(new TimeRange(split, 1), context))
            .Where(e => e.HasOnset).ToArray();
        var full = pattern.Query(new TimeRange(0, 1), context).ToArray();
        if (events.Length != 4 || !events.Select(e => e.Whole).SequenceEqual(full.Select(e => e.Whole))
            || events[1].Whole.Start != new MusicalTime(1, 4) || events[2].Controls.Note != "e4")
            throw new InvalidOperationException("Notamorph packaged core failed its split-cycle query.");
        LanguageFixtureCheck.Run();
        try
        {
            ScoreCompiler.Compile("beat: s(\"bd\")\n  .missing()");
            throw new InvalidOperationException("Unknown method compiled.");
        }
        catch (ScoreException ex)
        {
            if (ex.Line != 2 || ex.Column != 4 || ex.Category != DiagnosticCategory.Name) throw;
        }
        Debug.Log("NOTAMORPH_LANGUAGE_PACKAGE_OK");
    }
}
