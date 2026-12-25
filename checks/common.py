"""What every check here shares: the server at work, and the receipt a check leaves in docs/proofs."""

import json
import os
import pathlib
import subprocess
import sys
import time
from concurrent.futures import ThreadPoolExecutor

sys.stdout.reconfigure(encoding="utf-8")  # a Windows console's own has no Armenian
ROOT = pathlib.Path(__file__).resolve().parent.parent
EXE = pathlib.Path(os.environ.get("CORELDRAW_MCP_EXE") or ROOT / "dist/coreldraw-mcp/coreldraw-mcp.exe")
WORK = ROOT / "checks/work"  # what a check writes for the server to read; git doesn't keep it


class Server:
    """The server as a client starts it, asked for one thing after the other."""

    def __init__(self, *words, **settings):
        env = {key: value for key, value in os.environ.items() if not key.startswith("CORELDRAW_MCP_")} | settings
        self._process = subprocess.Popen(
            [str(EXE), *words], stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.DEVNULL, env=env
        )
        self._asked, self.pid = 0, self._process.pid
        hello = {"protocolVersion": "2025-06-18", "capabilities": {}, "clientInfo": {"name": "checks", "version": "1"}}
        self.version = self._ask("initialize", hello)["result"]["serverInfo"]["version"]

    def __enter__(self):
        return self

    def __exit__(self, *_):
        self._process.stdin.close()
        self._process.wait(30)

    def _write(self, **said):
        self._process.stdin.write((json.dumps({"jsonrpc": "2.0", **said}) + "\n").encode())
        self._process.stdin.flush()

    def send(self, method, params):
        """Asks, and doesn't wait for the answer."""
        self._asked += 1
        self._write(id=self._asked, method=method, params=params)

    def take_back(self):
        """What was asked last is wanted no longer."""
        self._write(method="notifications/cancelled", params={"requestId": self._asked})

    def _ask(self, method, params):
        self.send(method, params)
        for line in self._process.stdout:
            said = json.loads(line)
            if said.get("id") == self._asked:
                return said
        raise RuntimeError(f"the server ended with {self._process.wait()}")

    def call(self, tool, **arguments):
        """The tool's answer, or {"refused": why}, and with that in `needs` what CorelDRAW needs a person for."""
        said = self._ask("tools/call", {"name": tool, "arguments": arguments})["result"]
        text = said["content"][0]["text"]
        if not said.get("isError"):
            return json.loads(text)
        needs = said.get("_meta", {}).get("why")
        return {"refused": text, "needs": needs} if needs else {"refused": text}


def pdf(objects):
    """A PDF file of these objects, the first of which is its catalog."""
    whole, places = bytearray(b"%PDF-1.6\n"), []
    for number, one in enumerate(objects, 1):
        places.append(len(whole))
        whole += b"%d 0 obj\n%s\nendobj\n" % (number, one)
    table, size = len(whole), len(places) + 1
    whole += b"xref\n0 %d\n0000000000 65535 f \n" % size + b"".join(b"%010d 00000 n \n" % place for place in places)
    return bytes(whole + b"trailer\n<< /Size %d /Root 1 0 R >>\nstartxref\n%d\n%%%%EOF\n" % (size, table))


def side_by_side(arguments, at_once=8):
    """This very script once for each list of arguments, so many at once; what each says at its end, as JSON on its last line."""

    def part(one):
        ran = subprocess.run([sys.executable, sys.argv[0], *map(str, one)], stdout=subprocess.PIPE, check=False)
        if ran.returncode:
            raise RuntimeError(f"{one} ended with {ran.returncode}")
        return json.loads(ran.stdout.decode("utf-8").splitlines()[-1])

    with ThreadPoolExecutor(at_once) as threads:
        return list(threads.map(part, arguments))


def receipt(name, wrong, began, **what):
    """Writes docs/proofs/<name>.json, says it in a line, and ends with 1 when something is wrong."""

    def git(*words):
        try:
            return subprocess.run(["git", "-C", str(ROOT), *words], capture_output=True, text=True, check=False).stdout.strip()
        except FileNotFoundError:  # a PC without git, where a CorelDRAW that opens may be
            return ""

    kept = {
        "commit": git("rev-parse", "--short", "HEAD") + (" and changes" if git("status", "--porcelain", "src") else ""),
        "at": time.strftime("%Y-%m-%d %H:%M"),
        "seconds": round(time.time() - began, 1),
        "passed": not wrong,
        **what,
        "wrong": wrong,
    }
    path = ROOT / "docs/proofs" / f"{name}.json"
    path.parent.mkdir(exist_ok=True)
    path.write_text(json.dumps(kept, indent=1, ensure_ascii=False) + "\n", encoding="utf-8", newline="\n")
    print(
        json.dumps(
            {key: value for key, value in kept.items() if not isinstance(value, list) or len(value) < 9}, ensure_ascii=False
        )
    )
    sys.exit(1 if wrong else 0)
