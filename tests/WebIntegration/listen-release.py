"""Collect the operator's listening result from a loopback-only Safari page."""
from functools import partial
from http.server import SimpleHTTPRequestHandler, ThreadingHTTPServer
from pathlib import Path
import secrets
import subprocess
import sys
from threading import Event, Thread

build = Path(sys.argv[1]).resolve(strict=True)
token = secrets.token_urlsafe(24)
finished = Event()
panel = """
<form id="review" hidden><p>Did you hear any unexpected clicks or dropouts in The Unseen?</p>
<button value="pass">No</button> <button value="fail">Yes</button></form>
<script>
const review = document.querySelector('#review');
const listeningStatus = document.querySelector('#status');
new MutationObserver(() => {
    review.hidden = listeningStatus.value !== 'Finished' || document.querySelector('#score').value !== 'unseen';
}).observe(listeningStatus, {childList:true, subtree:true, characterData:true});
review.onsubmit = async event => {
    event.preventDefault();
    const r = await fetch('/TOKEN/' + event.submitter.value, {method:'POST'});
    if (r.ok) review.replaceChildren('Listening result saved. You can close this tab.');
};
</script>
""".replace("TOKEN", token)


class Handler(SimpleHTTPRequestHandler):
    def do_GET(self):
        if self.path != "/listen":
            return super().do_GET()
        page = ((build / "index.html").read_text() + panel).encode()
        self.send_response(200)
        self.send_header("Content-Type", "text/html; charset=utf-8")
        self.send_header("Content-Length", str(len(page)))
        self.end_headers()
        self.wfile.write(page)

    def do_POST(self):
        choices = {f"/{token}/pass": True, f"/{token}/fail": False}
        if self.path not in choices:
            return self.send_error(404)
        self.server.heard_cleanly = choices[self.path]
        self.send_response(204)
        self.end_headers()
        finished.set()


with ThreadingHTTPServer(("127.0.0.1", 0), partial(Handler, directory=build)) as server:
    Thread(target=server.serve_forever, daemon=True).start()
    url = f"http://127.0.0.1:{server.server_port}/listen"
    print("Safari listening check. Press Play for The Unseen, then record what you heard.", flush=True)
    try:
        subprocess.run(["open", "-a", "Safari", url], check=True)
        if not finished.wait(300):
            print("Listening result pending.")
            sys.exit(3)
        print("Listener heard no unexpected artifacts." if server.heard_cleanly else "Listener reported artifacts.")
        sys.exit(0 if server.heard_cleanly else 1)
    finally:
        server.shutdown()
