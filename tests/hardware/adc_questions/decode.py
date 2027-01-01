#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of adc_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "adc_questions.h").read_text()
names = re.findall(r'X\(\w+, "(.*?)"\)', header)
traces = re.findall(r'X\("(.*?)"\)', header)
length = int(re.search(r"ADC_TRACE_LENGTH (\d+)", header).group(1))

words = []
for line in open(sys.argv[1]):
    if re.match(r"0x[0-9a-f]+:", line):
        words += [int(x, 16) for x in line.split(":")[1].split()]

position = 1 + len(names)
ratio = words[position]
print(f"CPUID 0x{words[0]:08x}, {ratio} cycles of clk_sys in a cycle of clk_adc")
for name, value in zip(names, words[1:]):
    if name.startswith("T "):
        text = f"{value / ratio:.1f} cycles"
    elif name.startswith("P "):
        text = f"{value / ratio / 64:.2f} cycles per sample"
    else:
        text = f"0x{value:x}"
    print(f"{name:<78} {text}")
position += 1
for name in traces:
    print(f"{name}: time in cycles of clk_adc, READY, AINSEL, LEVEL")
    for i in range(words[position]):
        time, state = words[position + 1 + 2 * i:position + 3 + 2 * i]
        print(f"  {time / ratio:8.1f}  {state & 1} {state >> 4 & 0xf} {state >> 8}")
    position += 1 + 2 * length
print("complete" if words[position] == 0x600dd00d else f"NOT COMPLETE 0x{words[position]:x}")
