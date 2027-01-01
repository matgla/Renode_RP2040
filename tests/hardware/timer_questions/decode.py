#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of timer_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "timer_questions.h").read_text()
names = re.findall(r'X\(\w+, "(.*?)"\)', header)

words = []
for line in open(sys.argv[1]):
    if re.match(r"0x[0-9a-f]+:", line):
        words += [int(x, 16) for x in line.split(":")[1].split()]

if not words:
    print("NOT COMPLETE: no memory words in the measurement output")
    sys.exit(1)

print(f"CPUID 0x{words[0]:08x}")
for name, value in zip(names, words[1:]):
    print(f"{name:<78} 0x{value:x}")
position = 1 + len(names)
if len(words) <= position:
    print(f"NOT COMPLETE: expected {position + 1} words, got {len(words)}")
    sys.exit(1)
print("complete" if words[position] == 0x600dd00d else f"NOT COMPLETE 0x{words[position]:x}")
