#!/usr/bin/env python3
#
# renode_temp.py
#
# Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

"""Temporary files of Renode in <repo>/tmp/renode instead of the system directory.

Renode keeps a copy of the translation library for every created core until it exits, which is gigabytes in
a long test run, and /tmp is often a small tmpfs. A killed Renode leaves its files and nobody removes them,
also after a successful renode-test. Files of processes that do not exist any more are removed here before
the next start.

Python scripts pass environment() to the process, which also removes the files when the script ends. To run any other command:
    python3 scripts/renode_temp.py renode --console run_firmware.resc

RENODE_RP2040_TMPDIR selects another directory. TMPDIR of the caller is ignored on purpose, tools set it to
a directory in /tmp.
"""

import atexit
import os
import re
import shutil
import subprocess
import sys
from pathlib import Path

REPO_DIR = Path(__file__).resolve().parent.parent
DIRECTORY_VARIABLE = "RENODE_RP2040_TMPDIR"
# Directory of Renode and sockets of its .NET runtime
OWNED_BY_PROCESS = re.compile(r"(?:renode|dotnet-diagnostic|clr-debug-pipe)-(\d+)(?:-.*)?")


def _is_running(pid):
    try:
        os.kill(pid, 0)
    except ProcessLookupError:
        return False
    except (PermissionError, OverflowError):
        pass
    return True


def remove_leftovers(directory):
    # os.kill(pid, 0) ends the process on Windows
    if os.name == "nt":
        return
    for path in directory.iterdir():
        match = OWNED_BY_PROCESS.fullmatch(path.name)
        if not match or _is_running(int(match.group(1))):
            continue
        if path.is_dir() and not path.is_symlink():
            shutil.rmtree(path, ignore_errors=True)
        else:
            path.unlink(missing_ok=True)


def environment():
    """Copy of the environment for a process that runs Renode."""
    directory = Path(os.environ.get(DIRECTORY_VARIABLE) or REPO_DIR / "tmp" / "renode").resolve()
    directory.mkdir(parents=True, exist_ok=True)
    remove_leftovers(directory)
    # Registered once, environment() is called for every test
    atexit.unregister(remove_leftovers)
    atexit.register(remove_leftovers, directory)
    # .NET and Python read TMPDIR on Linux and macOS, TMP and TEMP on Windows
    return dict(os.environ, TMPDIR=str(directory), TMP=str(directory), TEMP=str(directory))


def main():
    command = sys.argv[1:]
    if not command:
        print("Usage: renode_temp.py command [args]", file=sys.stderr)
        return 2
    if os.name == "nt":
        return subprocess.call([shutil.which(command[0]) or command[0], *command[1:]], env=environment())
    try:
        os.execvpe(command[0], command, environment())
    except FileNotFoundError:
        print(f"Command not found: {command[0]}", file=sys.stderr)
        return 127


if __name__ == "__main__":
    sys.exit(main())
