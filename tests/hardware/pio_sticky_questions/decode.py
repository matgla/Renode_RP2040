#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of pio_sticky_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "pio_sticky_questions.h").read_text()
fields = [(int(count), text) for count, text in re.findall(r'X\(\w+, (\d+), "(.*?)"\)', header)]
words = [int(x, 16) for line in open(sys.argv[1]) if re.match(r"0x[0-9a-f]+:", line) for x in line.split(":")[1].split()]

if len(words) != sum(count for count, _ in fields) + 2 or words[-1] != 0x600dd00d:
    print("NOT COMPLETE")
    sys.exit()
print(f"CPUID 0x{words[0]:08x}")
position = 1
for count, text in fields:
    print(f"{text}: " + " ".join(f"0x{w:x}" for w in words[position:position + count]))
    position += count
print("complete")
