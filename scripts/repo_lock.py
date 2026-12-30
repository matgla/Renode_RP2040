#!/usr/bin/env python3
#
# repo_lock.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

"""One lock for all scripts that build or test this checkout.

They share the pico-examples clone, emulation/obj, Peripherals.dll and output directories,
so only one of them may run at a time.

Shell scripts restart themselves under the lock:
    exec python3 repo_lock.py -- command [args]
Python scripts call acquire(). Scripts started by the owner of the lock do not lock again.

The system releases the lock when its owner exits, also after a crash. The lock file stays.
The file handle is not inherited, so build servers left by dotnet do not keep the lock.
"""

import os
import signal
import subprocess
import sys
import time
from pathlib import Path

REPO_DIR = Path(__file__).resolve().parent.parent
LOCK_FILE = REPO_DIR / "tmp" / "scripts.lock"
# Holds the path of the locked checkout, so a script of another checkout still locks its own
HELD_VARIABLE = "RENODE_RP2040_LOCK_HELD"
POLL_SECONDS = 0.5

# Kept open until the process exits
_lock_file = None


def _try_lock(file):
    if os.name == "nt":
        import msvcrt

        # Far behind the text, because a locked region can't be read by others
        file.seek(1 << 30)
        try:
            msvcrt.locking(file.fileno(), msvcrt.LK_NBLCK, 1)
            return True
        except OSError:
            return False

    import fcntl

    try:
        fcntl.flock(file, fcntl.LOCK_EX | fcntl.LOCK_NB)
        return True
    except BlockingIOError:
        return False


def acquire(description):
    """Wait for the lock and keep it until this process exits."""
    global _lock_file

    if os.environ.get(HELD_VARIABLE) == str(REPO_DIR):
        return

    LOCK_FILE.parent.mkdir(exist_ok=True)
    file = open(LOCK_FILE, "a+", encoding="utf-8")
    waiting = False
    while not _try_lock(file):
        if not waiting:
            waiting = True
            file.seek(0)
            print(f"Waiting for another script to finish: {file.read().strip()}", file=sys.stderr, flush=True)
        time.sleep(POLL_SECONDS)

    file.seek(0)
    file.truncate()
    file.write(f"{description} (pid {os.getpid()})\n")
    file.flush()
    _lock_file = file
    os.environ[HELD_VARIABLE] = str(REPO_DIR)


def main():
    command = sys.argv[1:]
    if command[:1] == ["--"]:
        command = command[1:]
    if not command:
        print("Usage: repo_lock.py -- command [args]", file=sys.stderr)
        return 2

    try:
        acquire(" ".join(command))
    except KeyboardInterrupt:
        return 130

    process = subprocess.Popen(command)
    # Ctrl+C reaches the child directly. Wait for it, its cleanup must run under the lock.
    signal.signal(signal.SIGINT, signal.SIG_IGN)
    signal.signal(signal.SIGTERM, lambda *_: process.terminate())
    code = process.wait()
    return code if code >= 0 else 128 - code


if __name__ == "__main__":
    sys.exit(main())
