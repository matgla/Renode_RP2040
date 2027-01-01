#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of uart_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "uart_questions.h").read_text()
names = re.findall(r'X\(\w+, (\d+), "(.*?)"\)', header)
traces = re.findall(r'X\("(.*?)"\)', header)
length = int(re.search(r"UART_TRACE_LENGTH (\d+)", header).group(1))
FR = ["CTS", "DSR", "DCD", "BUSY", "RXFE", "TXFF", "RXFF", "TXFE", "RI"]
RIS = ["RIRIS", "CTSRIS", "DCDRIS", "DSRRIS", "RXRIS", "TXRIS", "RTRIS", "FERIS", "PERIS", "BERIS", "OERIS"]


def bits(value, flags):
    return " ".join(name for i, name in enumerate(flags) if value >> i & 1) or "-"


words = []
for line in open(sys.argv[1]):
    if re.match(r"0x[0-9a-f]+:", line):
        words += [int(x, 16) for x in line.split(":")[1].split()]
if not words:
    sys.exit("NO RESULTS")

print(f"CPUID 0x{words[0]:08x}")
position = 1
for count, name in names:
    values = words[position:position + int(count)]
    position += int(count)
    print(f"{name:<90} " + "  ".join(f"0x{v:x}" if v < 10 or v > 0x100000 else f"0x{v:x} ({v})" for v in values))
bit = words[position]
position += 1
print(f"bit period {bit}")
for name in traces:
    print(f"{name}\n      bits  TX RTS  FR | RIS")
    for i in range(words[position]):
        time, state = words[position + 1 + 2 * i:position + 3 + 2 * i]
        pins = state >> 20
        print(f"  {time / bit:8.2f}  {pins & 1}  {pins >> 2 & 1}    {bits(state & 0x1ff, FR)} | {bits(state >> 9 & 0x7ff, RIS)}")
    if words[position] == length:
        print("  TRACE FULL")
    position += 1 + 2 * length
print("complete" if words[position] == 0x600dd00d else f"NOT COMPLETE 0x{words[position]:x}")
