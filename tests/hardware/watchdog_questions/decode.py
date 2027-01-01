#!/usr/bin/env python3
"""Decode measure.sh output. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "watchdog_questions.h").read_text()
main_block = header.split("#define WATCHDOG_RESULTS(X)", 1)[1].split("// Six words", 1)[0]
alias_block = header.split("#define WATCHDOG_ALIAS_RESULTS(X)", 1)[1].split("struct watchdog_results", 1)[0]
names = re.findall(r'X\(\w+, "(.*?)"\)', main_block)
alias_names = re.findall(r'X\(\w+, "(.*?)"\)', alias_block)
magic = int(re.search(r"WATCHDOG_QUESTIONS_DONE (0x[0-9a-f]+)u", header).group(1), 16)
words_per_struct = 18

sections = []
current = None
for line in open(sys.argv[1]):
    if line.startswith("== "):
        current = {"label": line.strip(), "words": [], "errors": []}
        sections.append(current)
    elif re.match(r"0x[0-9a-f]+:", line) and current is not None:
        current["words"] += [int(x, 16) for x in line.split(":")[1].split()]
    elif current is not None and ("Error:" in line or "Failed" in line):
        current["errors"].append(line.strip())

complete = True
if not sections:
    print("NOT COMPLETE: no measurement sections")
    sys.exit(1)

for section in sections:
    label = section["label"]
    words = section["words"]
    if "Q1 alias" in label:
        alias = re.search(r"Q1 alias (SET|XOR|CLEAR)", label).group(1)
        index = {"SET": 0, "XOR": 2, "CLEAR": 4}[alias]
        if len(words) >= 2 and not any("Failed to write memory" in error for error in section["errors"]):
            for name, value in zip(alias_names[index:index + 2], words[:2]):
                print(f"  {name:<78} 0x{value:x}")
        elif not words and any("Failed to write memory at 0x" in error for error in section["errors"]):
            print(f"Q1 {alias} alias: write failed with a bus fault")
        else:
            print(f"{label}: NOT COMPLETE, words={len(words)}, errors={section['errors']}")
            complete = False
        continue
    if "Q5b" in label:
        print(f"{label}: words={[hex(x) for x in words]}, errors={section['errors']}")
        if len(words) < 6:
            complete = False
        continue
    if "Q5" in label:
        if len(words) < 6:
            print(f"{label}: NOT COMPLETE, expected six CTRL reads, got {len(words)}")
            complete = False
            continue
        for i, name in enumerate(("control, both cores running", "core 0 halted, core 1 running, PAUSE_DBG0=1", "core 1 halted, core 0 running, PAUSE_DBG1=1")):
            first, second = words[2 * i:2 * i + 2]
            stopped = (first & 0xffffff) == (second & 0xffffff)
            print(f"Q5 {name}: TIME stopped={'yes' if stopped else 'no'}")
            if (i == 0 and stopped) or (i != 0 and not stopped):
                print(f"{label}: NOT COMPLETE, unexpected Q5 control/pause result")
                complete = False
        continue

    if len(words) < words_per_struct:
        print(f"{label}: NOT COMPLETE, expected {words_per_struct} words, got {len(words)}")
        complete = False
        continue
    print(f"{label}: CPUID 0x{words[0]:08x}")
    for name, value in zip(names, words[1:]):
        print(f"  {name:<78} 0x{value:x}")
    position = 1 + len(names)
    done = words[position]
    print(f"  done 0x{done:x}")
    if done != magic:
        complete = False

print("complete" if complete else "NOT COMPLETE")
sys.exit(0 if complete else 1)
