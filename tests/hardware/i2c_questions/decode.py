#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of the results, read from ram.elf next to it. Usage: decode.py file"""
import pathlib
import re
import struct
import sys

MAX_RESULTS = 400

raw = pathlib.Path(sys.argv[1])
elf = (raw.parent / "ram.elf").read_bytes()


def segments():
    phoff, = struct.unpack_from("<I", elf, 28)
    size, count = struct.unpack_from("<HH", elf, 42)
    for i in range(count):
        kind, offset, address, _, length = struct.unpack_from("<IIIII", elf, phoff + i * size)
        if kind == 1:
            yield address, elf[offset:offset + length]


memory = list(segments())


def string(address):
    for start, data in memory:
        if start <= address < start + len(data):
            end = data.index(b"\0", address - start)
            return data[address - start:end].decode()
    return f"?0x{address:x}"


words = []
for line in open(raw):
    if re.match(r"0x[0-9a-f]+:", line):
        words += [int(x, 16) for x in line.split(":")[1].split()]
if len(words) < 3 + 2 * MAX_RESULTS:
    sys.exit("NO RESULTS")

print(f"CPUID 0x{words[0]:08x}")
count = words[1]
for i in range(min(count, MAX_RESULTS)):
    print(f"{string(words[2 + i]):<40} 0x{words[2 + MAX_RESULTS + i]:08x}")
magic = words[2 + 2 * MAX_RESULTS]
print("complete" if magic == 0x600dd00d else f"NOT COMPLETE 0x{magic:x}")
