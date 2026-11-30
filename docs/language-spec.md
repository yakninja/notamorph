# Writing a score

A UTF-8 `.nota` file describes tracks in cycles. Compile the text with `ScoreCompiler.Compile`. A successful compile returns an immutable composition. Each query returns events with a track ID, a full musical interval, its intersection with the query, and controls. Only fragments with `HasOnset` start a voice.

```javascript
setcpm(72 / 4)
let hats = s("hh*8").gain("0.12 0.03 0.06 0.03")
clock: hats
$: note("<[d2,eb2] [c2,db2]>/2").s("sawtooth").gain(0.13)
_$: s("bd")
```

Named tracks keep their identifier. Duplicate names are errors. An expression or `$:` creates an anonymous track. `_$:` type-checks a track and omits it from the composition. Define a binding with `let name = expression` before using it. Method chains and calls can span lines. Semicolons are optional. Both `//` line comments and `/* ... */` block comments are supported.

Literals include decimal numbers, single- or double-quoted strings, and `true` and `false`. A string can escape its delimiter or a backslash. Arithmetic uses exact fractions with conventional precedence for `+ - * /`, unary minus and parentheses. Division by zero and unrepresentable fractions produce diagnostics. The only lambda form is a pattern parameter followed by a method chain, as in `p.every(2, x => x.fast(2))`. The compiler resolves names against local bindings and the published function registry.

## Mini-notation

| Input | Meaning |
|---|---|
| `bd ~ hh` | Three equal slots, with a rest in the middle |
| `[bd sd] hh` | Divide the first half into two steps |
| `[c4,e4,g4]` | Three simultaneous notes |
| `<a4 c5>` | Alternate on successive cycles |
| `bd*4`, `bd/2` | Compress or stretch local musical time |
| `a4!3 b4`, `a4@3 b4` | Three separate onsets for a4, or one a4 lasting three shares |
| `bd(3,8,1)` | Three pulses over eight steps, rotated right by one step |
| `hh?`, `hh?0.25` | Drop candidates with probability 0.5 or 0.25 |
| `bd:2` | Sound bd with sample index 2 |

Groups nest. Each layer divides its parent interval. Alternating choices advance their nested sequence on successive visits. The seed argument to `Composition.Query` controls random choices. Querying adjacent pieces with the same seed preserves the original onsets. Sound and numeric mini-patterns used as controls intersect the visible fragments of the receiving pattern.

## Diagnostics and limits

`ScoreException` exposes a category and one-based line and column. Strings used as mini-notation report the offending position in the original score. A failed compile leaves previously returned compositions usable. To apply an edit, assign the new composition only after compilation succeeds.

Source is limited to 65,536 UTF-16 code units, expressions and signal chains to depth 64, mini-notation groups to depth 48, and individual repeat and step counts to 4,096. Compilation also charges for expanded slots, so repeated references cannot expand without limit. Each query shares a traversal budget across tracks and defaults to 65,536 result fragments. A query that exceeds a limit raises a diagnostic before returning a result.

## Query a score from C#

```csharp
using Notamorph.Core;
using Notamorph.Language;

var score = ScoreCompiler.Compile("hats: s('hh*8').gain(0.12)");
var hits = score.Query(new TimeRange(0, 1));
```

This query returns eight hits in the first cycle. Use `Whole` for an event's original interval, `Part` for the portion inside your query, and `HasOnset` to trigger a note once when querying adjacent intervals.
