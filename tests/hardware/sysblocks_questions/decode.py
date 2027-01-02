#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of sysblocks_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

NOT_RUN = 0xdeadbeef
PORTS = ["SIO1", "SIO0", "APB", "FASTPERI", "SRAM9", "SRAM8", "SRAM7", "SRAM6", "SRAM5", "SRAM4", "SRAM3", "SRAM2",
         "SRAM1", "SRAM0", "XIP1", "XIP0", "ROM"]
header = (pathlib.Path(__file__).parent / "sysblocks_questions.h").read_text()
workloads = re.findall(r'X\("(.*?)"\)', header)
counts = {"SYSBLOCKS_WORKLOAD_COUNT * SYSBLOCKS_EVENTS": len(workloads) * 4 * len(PORTS)}
fields = [(counts.get(count) or int(count), text) for count, text in re.findall(r'X\(\w+, ([^,]+), "(.*?)"\)', header)]


def print_counters(values):
    for w, workload in enumerate(workloads):
        print(f"  Q6 {workload}")
        for p, port in enumerate(PORTS):
            up, down, contested, access = values[4 * (len(PORTS) * w + p):][:4]
            if up or down or contested or access:
                print(f"     {port:<9} access {access:<5} contested {contested:<5} stall downstream {down:<5} upstream {up}")


sections = []
for line in open(sys.argv[1]):
    if line.startswith("== "):
        sections.append((line.strip(), []))
    elif re.match(r"0x[0-9a-f]+:", line) and sections:
        sections[-1][1].extend(int(x, 16) for x in line.split(":")[1].split())

complete = bool(sections)
size = sum(count for count, _ in fields) + 2
for label, words in sections:
    if label.startswith("== debugger"):
        print(f"{label}: " + " ".join(f"0x{x:x}" for x in words))
        continue
    if len(words) != size:
        print(f"{label}: NOT COMPLETE, {len(words)} words of {size}")
        complete = False
        continue
    print(f"{label}: CPUID 0x{words[0]:08x}")
    position = 1
    for count, text in fields:
        values = words[position:position + count]
        position += count
        if all(value == NOT_RUN for value in values):
            continue
        if text == "Q6":
            print_counters(values)
            continue
        print(f"  {text:<100} " + " ".join("-" if v == NOT_RUN else f"0x{v:x}" for v in values))
    if words[position] != 0x600dd00d:
        print("  NOT COMPLETE")
        complete = False
print("complete" if complete else "NOT COMPLETE")
