# Using Strudel-style patterns

Notamorph understands a subset of Strudel-style pattern notation. A drum pattern such as `s("hh*8").gain("0.12 0.03 0.06 0.03")` plays eight hits per cycle. Each of the four gain values covers two hits. In `note("<[d2,eb2] [c2,db2]>/2")`, each bracketed pair is a chord, and each chord lasts two cycles.

Use the function reference when adapting an existing score. Notamorph score files accept a small expression language with bindings, named tracks and chained calls. JavaScript imports, arbitrary functions and external sample downloads are outside that language. A sound name selects a built-in Notamorph instrument or a WAV you supply, so the timbre can differ from a Strudel performance.

Named tracks give your game a way to mute or solo a part. Use `param`, `smooth` and `when` to connect a track to game state. [Score syntax](language-spec.md) · [Supported functions](function-reference.md) · [Adaptive playback](live-playback.md)
