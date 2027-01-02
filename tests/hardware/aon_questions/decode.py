#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of aon_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "aon_questions.h").read_text()
names = re.findall(r'X\(\w+, "(.*?)"\)', header)
RESET_NAMES = ["SET_TIME_31TO16", "READ_TIME_UPPER", "READ_TIME_LOWER", "ALARM_TIME_47TO32", "TIMER", "INTE", "CHIP_RESET"]

words = []
resets = []
for line in open(sys.argv[1]):
    if line.startswith("== "):
        resets.append((line[3:].strip(), []))
    elif re.match(r"0x[0-9a-f]+:", line):
        target = resets[-1][1] if resets else words
        target += [int(x, 16) for x in line.split(":")[1].split()]

if not words:
    print("NOT COMPLETE: no memory words in the measurement output")
    sys.exit(1)

print(f"CPUID 0x{words[0]:08x}")
for name, value in zip(names, words[1:]):
    print(f"{name:<78} 0x{value:x} ({value})")
complete = len(words) == len(names) + 2 and words[-1] == 0x600dd00d
for name, values in resets:
    print(f"Q7 {name}: " + ", ".join(f"{n} 0x{v:x}" for n, v in zip(RESET_NAMES, values)))
    complete = complete and len(values) == len(RESET_NAMES)
print("complete" if complete else f"NOT COMPLETE, {len(words)} words")
