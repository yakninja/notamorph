"""Serve the Unity build and an optional, tab-local digital capture page on localhost."""
import argparse
import http.server
from pathlib import Path

HERE = Path(__file__).resolve().parent
BUILD = HERE.parents[1] / "unity-host/Builds/Web"


class Handler(http.server.SimpleHTTPRequestHandler):
    def __init__(self, *args, **kwargs):
        super().__init__(*args, directory=str(BUILD), **kwargs)

    def do_GET(self):
        name = self.path.partition("?")[0]
        if name in ("/capture.html", "/capture.js", "/recorder.js"):
            data = (HERE / name[1:]).read_bytes()
            self.send_response(200)
            self.send_header("Content-Type", self.guess_type(name))
            self.send_header("Content-Length", str(len(data)))
            self.end_headers()
            self.wfile.write(data)
        else:
            super().do_GET()


if __name__ == "__main__":
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("--port", type=int, default=8784)
    args = parser.parse_args()
    if not (BUILD / "index.html").is_file():
        parser.error("Build the Unity Web player first.")
    http.server.ThreadingHTTPServer(("127.0.0.1", args.port), Handler).serve_forever()
