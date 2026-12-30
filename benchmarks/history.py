#!/usr/bin/python3
#
# history.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

"""Adds results of run_benchmarks.py to history.jsonl and draws README.md with charts next to it."""

import argparse
import json
from pathlib import Path

CHART_POINTS = 40
TABLE_ROWS = 20


def render(history):
    lines = ["# PIO benchmark history", "",
             "Host time / virtual time of every commit on main, lower is better. Written by CI.", "",
             "GitHub runners differ, compare the CPU before blaming a commit. "
             "The benchmark of a pull request measures both versions on one machine.", ""]
    series = {}
    for entry in history:
        for result in entry["results"]:
            if result["value"] is not None:
                series.setdefault((result["scenario"], result["model"]), []).append((entry, result["value"]))

    for (scenario, model), points in series.items():
        points = points[-CHART_POINTS:]
        top = max(value for _, value in points) * 1.1
        lines += [f"## {scenario}, {model}", "", "```mermaid", "xychart-beta",
                  "    x-axis [" + ", ".join(f'"{entry["commit"][:7]}"' for entry, _ in points) + "]",
                  f'    y-axis "x real time" 0 --> {top:.3f}',
                  "    line [" + ", ".join(f"{value:.3f}" for _, value in points) + "]", "```", ""]

    lines += ["## Commits", "", "| Date | Commit | CPU |", "|---|---|---|"]
    lines += [f"| {entry['date']} | {entry['commit'][:7]} | {entry['cpu']} |" for entry in history[:-TABLE_ROWS - 1:-1]]
    return "\n".join(lines) + "\n"


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("results", type=Path)
    parser.add_argument("directory", type=Path)
    parser.add_argument("--commit", required=True)
    parser.add_argument("--date", required=True)
    arguments = parser.parse_args()

    path = arguments.directory / "history.jsonl"
    history = [json.loads(line) for line in path.read_text().splitlines()] if path.exists() else []
    # A repeated CI run replaces the previous result
    history = [entry for entry in history if entry["commit"] != arguments.commit]
    results = json.loads(arguments.results.read_text())
    history.append({"commit": arguments.commit, "date": arguments.date, "cpu": results["cpu"],
                    "results": [{key: r[key] for key in ("scenario", "model", "value")} for r in results["results"]]})
    path.write_text("".join(json.dumps(entry) + "\n" for entry in history))
    (arguments.directory / "README.md").write_text(render(history), encoding="utf-8")


if __name__ == "__main__":
    main()
