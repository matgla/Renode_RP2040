#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of spi_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "spi_questions.h").read_text()
names = re.findall(r'X\(\w+, "(.*?)"\)', header)
traces = re.findall(r'X\("(.*?)"\)', header)
length = int(re.search(r"SPI_TRACE_LENGTH (\d+)", header).group(1))

words = []
for line in open(sys.argv[1]):
    if re.match(r"0x[0-9a-f]+:", line):
        words += [int(x, 16) for x in line.split(":")[1].split()]

print(f"CPUID 0x{words[0]:08x}")
for name, value in zip(names, words[1:]):
    print(f"{name:<76} 0x{value:x}")
position = 1 + len(names)
bit = words[position]
position += 1
print(f"bit period {bit}")
for name in traces:
    print(f"{name}: time in bit periods, CSn SCK TX, OE of TX, SR, RIS")
    for i in range(words[position]):
        time, state = words[position + 1 + 2 * i:position + 3 + 2 * i]
        print(f"  {time / bit:8.2f}  {state & 1} {state >> 1 & 1} {state >> 2 & 1}  {state >> 3 & 1}  SR {state >> 4 & 0x1f:02x}  RIS {state >> 12:x}")
    position += 1 + 2 * length
print("complete" if words[position] == 0x600dd00d else f"NOT COMPLETE 0x{words[position]:x}")
