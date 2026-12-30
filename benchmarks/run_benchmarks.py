#!/usr/bin/python3
#
# run_benchmarks.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

"""Measures how much slower than real time the PIO models simulate, optionally against another source tree.

The result is the host time divided by the virtual time, so lower is better. Each Renode process gives its
best sample and the median of the processes is used, because whole processes happen to be 2 times slower or faster.
Both trees are measured alternately on the same machine.
"""

import argparse
import json
import os
import platform
import shutil
import statistics
import subprocess
import sys
import tempfile
from pathlib import Path

ROOT = Path(__file__).resolve().parent.parent
EXAMPLES = ROOT / "tests" / "pico-examples" / "build"

MODELS = ("managed", "piosim")


def find_board(tree, model):
    """Returns the board file with the model, or None. The default model of older trees was piosim."""
    default = "boards/raspberry_pico.repl"
    piosim = "boards/raspberry_pico_piosim.repl"
    if (tree / piosim).exists():
        return piosim if model == "piosim" else default
    if model == "piosim":
        return default
    managed = "boards/raspberry_pico_managed_pio.repl"
    return managed if (tree / managed).exists() else None


# One failed process is only a warning, a scenario fails after that many
MAX_FAILURES = 2


def edges(pin, seconds, expected):
    # Edges may be grouped by the quantum, so the count is not exact
    return {"source": pin, "time": seconds, "min": expected * 0.85, "max": expected * 1.15}


def firmware(elf, seconds, check, warmup):
    return {"elf": elf, "quantum": "0.0001", "time": seconds, "warmup": warmup, "check": check}


def signal(setup, quantum, seconds, edges_per_ms):
    # GPIO2 is the clock or the lowest data line, that changes with every byte
    # Shorter warmup measures code not optimized yet by the .NET JIT
    return {"setup": setup, "quantum": quantum, "time": seconds, "warmup": seconds * 2,
            "check": edges(2, 0.001, edges_per_ms)}


SCENARIOS = {
    "hello_serial": firmware("hello_world/serial/hello_serial.elf", 10.0,
                             {"source": "uart0", "time": 2.0, "min": 100, "max": 1000}, 5.0),
    "pio_uart_tx": firmware("pio/uart_tx/pio_uart_tx.elf", 10.0,
                            {"source": 0, "time": 2.0, "min": 50, "max": 10000}, 5.0),
    "pio_blink": firmware("pio/pio_blink/pio_blink.elf", 5.0,
                          {"source": 3, "time": 1.0, "min": 6, "max": 10}, 2.0),
    "pio_squarewave": firmware("pio/squarewave/pio_squarewave.elf", 0.1,
                               {"source": 0, "time": 0.0002, "min": 100, "max": 100000}, 0.5),
    "clock_1mhz_q1us": signal("clock_1mhz", "0.000001", 0.1, 2000),
    "clock_1mhz_q100us": signal("clock_1mhz", "0.0001", 0.5, 2000),
    "clock_30mhz_q1us": signal("clock_30mhz", "0.000001", 0.05, 60000),
    "clock_30mhz_q100us": signal("clock_30mhz", "0.0001", 0.05, 60000),
    "bus_30mhz_dma_q1us": signal("bus_30mhz", "0.000001", 0.03, 30000),
    "bus_30mhz_dma_q100us": signal("bus_30mhz", "0.0001", 0.03, 30000),
}


def run_renode(renode, tree, board, scenario, samples, timeout):
    """Returns (slowdown, None) or (None, reason)."""
    with tempfile.TemporaryDirectory(prefix="pio_benchmark_") as directory:
        output = Path(directory) / "result.json"
        parameters = dict(scenario, samples=samples, output=output.as_posix())
        commands = [
            f"path add @{tree.as_posix()}",
            f"$platform_file=@{(tree / board).as_posix()}",
            f"include @{(tree / 'boards/initialize_raspberry_pico.resc').as_posix()}",
            "logLevel 3",
        ]
        if "elf" in scenario:
            commands += [
                f"sysbus LoadELF @{(tree / 'bootroms/rp2040/b2.elf').as_posix()}",
                f"sysbus LoadELF @{(EXAMPLES / scenario['elf']).as_posix()}",
                "sysbus.cpu0 VectorTableOffset 0",
                "sysbus.cpu1 VectorTableOffset 0",
            ]
        commands += [f"include @{(ROOT / 'benchmarks/scenario.py').as_posix()}", "quit"]
        # Renode reads its input in a busy loop that fills the memory when it is at the end of file,
        # so give it a pipe that stays open
        stdin, keep_open = os.pipe()
        try:
            process = subprocess.run(
                [renode, "--disable-xwt", "--console", "--plain", "-e", "; ".join(commands)],
                env=dict(os.environ, BENCHMARK=json.dumps(parameters)), cwd=directory, stdin=stdin,
                stdout=subprocess.PIPE, stderr=subprocess.STDOUT, text=True, errors="replace", timeout=timeout)
        except subprocess.TimeoutExpired:
            return None, f"timeout after {timeout} s"
        finally:
            os.close(stdin)
            os.close(keep_open)
        if not output.exists():
            return None, "Renode failed:\n" + process.stdout[-2000:]
        result = json.loads(output.read_text())
    if not result["valid"]:
        check = scenario["check"]
        return None, f"{result['events']} events instead of {check['min']:.0f}-{check['max']:.0f}, {result['state']}"
    return min(result["samples"]) / scenario["time"], None


def cpu_name():
    try:
        for line in Path("/proc/cpuinfo").read_text().splitlines():
            if line.startswith("model name"):
                return line.split(":", 1)[1].strip()
    except OSError:
        pass
    return platform.processor() or platform.machine()


def format_table(results, with_baseline, warn_above):
    header = ["Scenario", "Model", "x real time"] + (["base", "change"] if with_baseline else [])
    lines = ["| " + " | ".join(header) + " |", "|---|---|" + "---:|" * (len(header) - 2)]
    for entry in results:
        value, base = entry["value"], entry.get("baseline")
        row = [entry["scenario"], entry["model"], "failed" if value is None else f"{value:.2f}"]
        if with_baseline:
            change = "–"
            if value and base:
                change = f"{100 * (value / base - 1):+.0f} %" + (" ⚠️" if is_slower(entry, warn_above) else "")
            row += ["–" if base is None else f"{base:.2f}", change]
        lines.append("| " + " | ".join(row) + " |")
    return "\n".join(lines) + "\n"


def is_slower(entry, warn_above):
    value, base = entry["value"], entry.get("baseline")
    return bool(value and base and value > base * (1 + warn_above / 100))


def parse_arguments():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument("pattern", nargs="*", help="run only scenarios containing one of these texts")
    parser.add_argument("-m", "--model", action="append", choices=MODELS, help="run only this model")
    parser.add_argument("-e", "--renode", default="renode", help="path to renode")
    parser.add_argument("-r", "--repeat", type=int, default=3, help="Renode processes per scenario (default 3)")
    parser.add_argument("-s", "--samples", type=int, default=3, help="samples in each process (default 3)")
    parser.add_argument("-b", "--baseline", type=Path, help="another tree with a built Peripherals.dll")
    parser.add_argument("-t", "--timeout", type=int, default=180, help="limit of one Renode process in seconds")
    parser.add_argument("--warn-above", type=float, default=20, help="slowdown in %% to warn about (default 20)")
    parser.add_argument("--json", type=Path, help="write results to this file")
    parser.add_argument("--markdown", type=Path, help="append the table to this file")
    return parser.parse_args()


def main():
    arguments = parse_arguments()
    renode = shutil.which(arguments.renode)
    if renode is None:
        sys.exit(f"Renode not found: {arguments.renode}")
    renode = str(Path(renode).absolute())

    trees = {"value": ROOT}
    if arguments.baseline:
        trees["baseline"] = arguments.baseline.resolve()
    for tree in trees.values():
        if not (tree / "emulation/bin/Release/Peripherals.dll").exists():
            sys.exit(f"Build emulation/Peripherals.csproj first in {tree}")

    scenarios = {name: s for name, s in SCENARIOS.items()
                 if not arguments.pattern or any(p in name for p in arguments.pattern)}
    if not scenarios:
        sys.exit("No scenario matches, available: " + ", ".join(SCENARIOS))
    missing = [s["elf"] for s in scenarios.values() if "elf" in s and not (EXAMPLES / s["elf"]).exists()]
    if missing:
        sys.exit(f"Build pico-examples first, missing in {EXAMPLES}: " + ", ".join(missing))

    models = arguments.model or MODELS
    results = [{"scenario": s, "model": m, "value": None} for s in scenarios for m in models]
    failures = {}
    values = {}
    for repeat in range(arguments.repeat):
        for entry in results:
            for key, tree in trees.items():
                run = (entry["scenario"], entry["model"], key)
                board = find_board(tree, entry["model"])
                if failures.get(run, 0) >= MAX_FAILURES or board is None:
                    continue
                value, error = run_renode(renode, tree, board, scenarios[entry["scenario"]], arguments.samples,
                                          arguments.timeout)
                label = f"[{repeat + 1}/{arguments.repeat}] {run[0]} {run[1]}" + (" base" if key == "baseline" else "")
                if error:
                    failures[run] = failures.get(run, 0) + 1
                    print(f"{label}: FAILED, {error}", flush=True)
                    if key == "value" and os.environ.get("GITHUB_ACTIONS"):
                        print("::warning title=PIO benchmark::" + f"{label}: {error}".replace("\n", "%0A"))
                    continue
                values.setdefault(run, []).append(value)
                entry[key] = statistics.median(values[run])
                print(f"{label}: x{value:.2f}", flush=True)

    for (scenario, model, key), count in failures.items():
        if count >= MAX_FAILURES or (scenario, model, key) not in values:
            for entry in results:
                if (entry["scenario"], entry["model"]) == (scenario, model):
                    entry[key] = None

    table = format_table(results, arguments.baseline is not None, arguments.warn_above)
    print("\n" + table)
    if arguments.json:
        arguments.json.write_text(json.dumps({"cpu": cpu_name(), "results": results}, indent=2) + "\n")
    if arguments.markdown:
        with arguments.markdown.open("a", encoding="utf-8") as output:
            output.write(f"## PIO benchmark\n\nHost time / virtual time, lower is better. {cpu_name()}\n\n{table}\n")

    for entry in results:
        name = f"{entry['scenario']} ({entry['model']})"
        if is_slower(entry, arguments.warn_above) and os.environ.get("GITHUB_ACTIONS"):
            print(f"::warning title=PIO benchmark::{name}: x{entry['baseline']:.2f} -> x{entry['value']:.2f}")
    # Only a scenario that doesn't work is an error, times on shared runners are too noisy for that
    return 1 if any(entry["value"] is None for entry in results) else 0


if __name__ == "__main__":
    sys.exit(main())
