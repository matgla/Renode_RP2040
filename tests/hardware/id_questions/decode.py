#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of id_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "id_questions.h").read_text()
names = re.findall(r'X\(\w+, "(.*?)"\)', header)
debugger_names = re.findall(r'X\("(.*?)"\)', header)
sfdp_words = int(re.search(r"SFDP_WORDS (\d+)", header).group(1))

words = []
debugger = []
boot_ram = []
for line in open(sys.argv[1]):
    if re.match(r"0x[0-9a-f]+:", line):
        target = words if line.startswith("0x2002") else boot_ram if line.startswith("0x400e") else debugger
        target += [int(x, 16) for x in line.split(":")[1].split()]

if not words:
    print("NOT COMPLETE: no memory words in the measurement output")
    sys.exit(1)

print(f"CPUID 0x{words[0]:08x}")
for name, value in zip(names, words[1:]):
    print(f"{name:<74} 0x{value:x}")
position = 1 + len(names)
for i in range(0, sfdp_words, 4):
    data = b"".join(w.to_bytes(4, "little") for w in words[position + i:position + i + 4])
    print(f"Q2 SFDP 0x{4 * i:02x}: {data.hex(' ')}")
position += sfdp_words
for i, value in enumerate(boot_ram):
    print(f"{f'Q5 boot RAM after a normal boot, word {i}':<74} 0x{value:x}")
# The time between the two reads is not exact, print only whether the counter moved
for i, name in enumerate(debugger_names):
    pair = debugger[2 * i:2 * i + 2]
    state = "not measured" if len(pair) < 2 else "stopped" if pair[0] == pair[1] else "counts"
    print(f"{name:<74} {state}")
if len(words) <= position:
    print(f"NOT COMPLETE: expected {position + 1} words, got {len(words)}")
    sys.exit(1)
print("complete" if words[position] == 0x600dd00d else f"NOT COMPLETE 0x{words[position]:x}")
