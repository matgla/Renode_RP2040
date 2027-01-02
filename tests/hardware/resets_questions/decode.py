#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of resets_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

NOT_RUN = 0xdeadbeef
header = (pathlib.Path(__file__).parent / "resets_questions.h").read_text()
blocks = int(re.search(r"RESETS_BLOCKS (\d+)", header).group(1))
fields = [(eval(count.replace("RESETS_BLOCKS", str(blocks))), text)
          for count, text in re.findall(r'X\(\w+, ([^,]+), "(.*?)"\)', header)]

sections = []
for line in open(sys.argv[1]):
    if line.startswith("== "):
        sections.append((line.strip(), []))
    elif re.match(r"0x[0-9a-f]+:", line) and sections:
        sections[-1][1].extend(int(x, 16) for x in line.split(":")[1].split())

complete = bool(sections)
for label, words in sections:
    size = sum(count for count, _ in fields) + 2
    if len(words) != size and int(label.split()[-1]) >= 20:
        # An answer of Q3, not an error
        print(f"{label}: THE BUS STOPS")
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
        per_line = 5 if text.startswith("Q3") else 3 if text.startswith("Q11") else 8
        for i in range(0, count, per_line):
            name = text if i == 0 else f"  [{i // per_line if per_line != 8 else i}]"
            if text.startswith("Q3") and all(v == NOT_RUN for v in values[i:i + per_line]):
                continue
            print(f"  {name:<100} " + " ".join("-" if v == NOT_RUN else f"0x{v:x}" for v in values[i:i + per_line]))
    if words[position] != 0x600dd00d:
        print("  NOT COMPLETE")
        complete = False
print("complete" if complete else "NOT COMPLETE")
