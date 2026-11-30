"""Compare the production CLI event output to the independent Strudel observations."""
import json
import subprocess
import sys
from fractions import Fraction
from pathlib import Path
from tempfile import TemporaryDirectory

cli = ["dotnet", sys.argv[1]]
fixtures = Path(__file__).with_name("strudel-1.3.0.json")
keys = ("onset", "duration", "partStart", "partEnd", "note", "sound", "gain")
def rows(events):
    return sorted(json.dumps([event[key] for key in keys]) for event in events)

count = 0
with TemporaryDirectory() as temp:
    score = Path(temp) / "fixture.nota"
    for fixture in json.loads(fixtures.read_text()):
        score.write_text(fixture["source"])
        subprocess.run(cli + ["validate", score], check=True)
        for query in fixture["queries"]:
            start = Fraction(str(query["from"]))
            end = Fraction(str(query["to"]))
            result = subprocess.check_output(cli + ["events", score, "--from", str(start), "--cycles", str(end-start)])
            assert rows(json.loads(result)) == rows(query["events"]), (fixture["source"], start, end)
            count += 1
    score.write_text("bad: s('hh').missing(1)")
    result = subprocess.run(cli + ["validate", score], capture_output=True, text=True)
    assert result.returncode == 1 and "missing" in result.stderr, result
print(f"{count} CLI event queries matched. Invalid score produced a diagnostic.")
