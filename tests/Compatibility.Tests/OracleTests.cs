using System;
using System.IO;
using System.Text.Json;
using Notamorph.Core;
using Xunit;

namespace Notamorph.Acceptance;

public class OracleTests
{
    [Theory]
    [InlineData(0, 0)]
    [InlineData(0, 1)]
    [InlineData(0, 2)]
    [InlineData(1, 0)]
    [InlineData(1, 1)]
    [InlineData(1, 2)]
    public void InterpreterMatchesPublishedBrowserOutput(int fixture, int query)
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "strudel-1.3.0.json")));
        var item = json.RootElement[fixture];
        var arc = item.GetProperty("queries")[query];
        var expected = new System.Collections.Generic.List<string>();
        foreach (var e in arc.GetProperty("events").EnumerateArray())
        {
            expected.Add(string.Join("|", e.GetProperty("onset").GetString(), e.GetProperty("duration").GetString(),
                e.GetProperty("partStart").GetString(), e.GetProperty("partEnd").GetString(),
                e.GetProperty("note").GetString(), e.GetProperty("sound").GetString(), e.GetProperty("gain").GetRawText()));
        }
        static MusicalTime Time(JsonElement n)
        {
            decimal d = n.GetDecimal();
            long denominator = 1;
            while (d != decimal.Truncate(d)) { d *= 10; denominator *= 10; }
            return new MusicalTime((long)d, denominator);
        }
        ObservedQueries.Check(item.GetProperty("source").GetString()!,
            new TimeRange(Time(arc.GetProperty("from")), Time(arc.GetProperty("to"))), expected.ToArray());
    }
}
