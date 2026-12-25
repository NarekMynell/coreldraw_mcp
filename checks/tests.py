# /// script
# requires-python = ">=3.12"
# ///
"""
Builds and runs the unit tests, in parts side by side, and keeps how many there are. No CorelDRAW is started. Some hold how
long a thing takes, which a busy PC makes longer: what fails beside the others is run once more by itself, and that counts.

    uv run checks/tests.py          against the newest CorelDRAW on this PC; or 25, 26
"""

import json
import pathlib
import re
import subprocess
import sys
import time

from common import ROOT, receipt, side_by_side

HOST, ADDON = "CorelMcpHost.Tests", "CorelMcpAddon.Tests"
# Those that wait for windows and processes take the longest: each such class goes by itself.
SLOW = ["KeeperTests", "DialogTests", "CorelPageTests", "CorelConnectionTests"]
PARTS = [(HOST, f"FullyQualifiedName~.{name}.") for name in SLOW]
PARTS += [(HOST, "&".join(f"FullyQualifiedName!~.{name}." for name in SLOW)), (ADDON, "")]


def newest():
    suites = pathlib.Path("C:/Program Files/Corel/CorelDRAW Graphics Suite")
    return max(int(one.parts[-4]) for one in suites.glob("*/Programs64/Assemblies/Corel.Interop.VGCore.dll"))


def dotnet(what, project, version, *more):
    path = ROOT / "src" / project / f"{project}.csproj"
    how = [f"-p:CorelDrawVersion={version}", "-nologo", *more]
    ran = subprocess.run(["dotnet", what, str(path), *how], capture_output=True, text=True, encoding="utf-8", check=False)
    return ran.returncode, ran.stdout + ran.stderr


def alone(parts, version):
    """Runs what failed again, each by itself; the names of those that pass then, which are taken from what is wrong."""
    passed = []
    for part in parts:
        for one in list(part["wrong"]):
            name = re.match(r"[\w.]+", one)
            if not name:
                continue
            failed, said = dotnet("test", part["project"], version, "--no-build", "--filter", f"FullyQualifiedName={name[0]}")
            if failed or not re.search(r"Passed:\s+[1-9]", said):
                continue
            part["wrong"].remove(one)
            part["counts"]["failed"] -= 1
            part["counts"]["passed"] += 1
            passed.append(name[0].rpartition(".")[2])
    return passed


def main():
    began = time.time()
    if len(sys.argv) == 4:
        project, chosen, version = sys.argv[1:]
        failed, said = dotnet("test", project, version, "--no-build", *(["--filter", chosen] if chosen else []))
        counts = {key.lower(): int(number) for key, number in re.findall(r"(Failed|Passed|Skipped):\s+(\d+)", said)}
        if not counts:
            raise SystemExit(said)
        wrong = [
            ": ".join(one)
            for one in re.findall(
                r"^\s*Failed (\S.*?) \[.*?\n\s*Error Message:\s*(.*?)\n\s*Stack", said, re.MULTILINE | re.DOTALL
            )
        ]
        if failed and not wrong:
            wrong = [said[-2000:]]
        print(json.dumps({"project": project, "counts": counts, "wrong": wrong}))
        return
    version = int(sys.argv[1]) if len(sys.argv) > 1 else newest()
    for project in (HOST, ADDON):
        failed, said = dotnet("build", project, version, "-v", "q")
        if failed:
            raise SystemExit(said)
    parts = side_by_side([[*part, version] for part in PARTS])
    passed = alone(parts, version)
    counts = {project: {} for project in (HOST, ADDON)}
    for part in parts:
        for key, number in part["counts"].items():
            counts[part["project"]][key] = counts[part["project"]].get(key, 0) + number
    receipt(
        "tests",
        [one for part in parts for one in part["wrong"]],
        began,
        what="the unit tests of the server and of the tools it shares with the add-on",
        coreldraw=version,
        tests=sum(sum(one.values()) for one in counts.values()),
        passed_by_themselves=passed,
        **counts,
    )


main()
