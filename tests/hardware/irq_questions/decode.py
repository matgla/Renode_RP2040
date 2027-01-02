#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of irq_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "irq_questions.h").read_text()
sources = re.findall(r'X\("(.*?)"\)', header)
fields = [(len(sources) if count == "IRQ_SOURCE_COUNT" else int(count), text)
          for count, text in re.findall(r'X\(\w+, (\w+), "(.*?)"\)', header)]
CORES = ["none", "core 0", "core 1", "both"]


def describe(word):
    if word & 0xff == 0xff:
        return "not pending"
    return (f"IRQ {word & 0xff:<3} {CORES[word >> 8 & 3]:<7} in reset: {CORES[word >> 16 & 3]:<7} cleared: {CORES[word >> 12 & 3]}"
            + (", PENDING BEFORE" if word >> 20 & 1 else "") + (f", {word >> 24} MORE LINES" if word >> 24 else ""))


words = []
for line in open(sys.argv[1]):
    if re.match(r"0x[0-9a-f]+:", line):
        words += [int(x, 16) for x in line.split(":")[1].split()]

size = sum(count for count, _ in fields) + 2
if len(words) != size:
    print(f"NOT COMPLETE: {len(words)} words of {size}")
    sys.exit(1)
print(f"CPUID 0x{words[0]:08x}")
position = 1
for count, text in fields:
    values = words[position:position + count]
    position += count
    if text == "sources":
        for name, value in zip(sources, values):
            print(f"  {name:<24} {describe(value)}")
    else:
        print(f"{text:<110} " + " ".join(f"0x{v:x}" for v in values))
print("complete" if words[position] == 0x600dd00d else f"NOT COMPLETE 0x{words[position]:x}")
