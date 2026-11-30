using System;
using System.Globalization;
using System.Linq;
using Notamorph.Core;
using Notamorph.Language;

namespace Notamorph.Acceptance
{
    public static class ObservedQueries
    {
        public static void Check(string source, TimeRange range, string[] expected)
        {
            var events = ScoreCompiler.Compile(source).Query(range);
            var actual = events.Select(e => string.Join("|", e.Whole.Start.ToString(),
                (e.Whole.End - e.Whole.Start).ToString(), e.Part.Start.ToString(), e.Part.End.ToString(),
                e.Controls.Note ?? "", e.Controls.Sound ?? "", e.Controls.Gain.ToString("G15", CultureInfo.InvariantCulture)))
                .OrderBy(x => x, StringComparer.Ordinal).ToArray();
            var sorted = expected.OrderBy(x => x, StringComparer.Ordinal).ToArray();
            if (!actual.SequenceEqual(sorted))
                throw new InvalidOperationException($"Query {range} for {source}: expected [{string.Join(", ", sorted)}], got [{string.Join(", ", actual)}]");
        }
    }
}
