#!/usr/bin/env python3
"""Print measure.sh output with names from gpio_questions.h. Usage: decode.py file"""
import pathlib
import re
import sys

header = (pathlib.Path(__file__).parent / "gpio_questions.h").read_text()
names = re.findall(r'X\(\w+, "(.*?)"\)', header)
summary_names = [
    "PROC0_SECURE0", "PROC0_NONSECURE0", "PROC0_SECURE1", "PROC0_NONSECURE1",
    "PROC1_SECURE0", "PROC1_NONSECURE0", "PROC1_SECURE1", "PROC1_NONSECURE1",
    "DORMANT_SECURE0", "DORMANT_NONSECURE0", "DORMANT_SECURE1", "DORMANT_NONSECURE1",
]

words = []
for line in open(sys.argv[1]):
    if re.match(r"0x[0-9a-f]+:", line):
        words += [int(x, 16) for x in line.split(":")[1].split()]

if not words:
    print("NOT COMPLETE: no memory words in the measurement output")
    sys.exit(1)

cpuid = words[0]
is_rp2040 = ((cpuid >> 4) & 0xfff) == 0xc60
bank_pins = 30 if is_rp2040 else 48
qspi_pins = 6 if is_rp2040 else 8
qspi_pad_names = ["SCLK", "SD0", "SD1", "SD2", "SD3", "SS"]
qspi_pin_names = (["SCLK", "SS", "SD0", "SD1", "SD2", "SD3"] if is_rp2040 else
                  ["DP", "DM", "SCLK", "SS", "SD0", "SD1", "SD2", "SD3"])

# Fixed layout: cpuid, scalar fields, three bank-0 arrays, QSPI arrays,
# initial/event summary arrays, and done. Always use the full array sizes,
# including entries which are unmeasured on RP2040.
bank0 = 1 + len(names)
qspi_pad = bank0 + 3 * 48
qspi_ctrl = qspi_pad + 6
qspi_status = qspi_ctrl + 8
summary_initial = qspi_status + 8
summary_event = summary_initial + 12
done = summary_event + 12
expected = done + 1
if len(words) < expected:
    print(f"NOT COMPLETE: expected {expected} words, got {len(words)}")
    sys.exit(1)

print(f"CPUID 0x{cpuid:08x}")
for i, name in enumerate(names):
    value = words[1 + i]
    text = "unmeasured" if value == 0xdeadc0de else f"0x{value:x}"
    print(f"{name:<78} {text}")

for i in range(bank_pins):
    print(f"Q1 bank0 GPIO{i:<2} pad 0x{words[bank0 + i]:x}, "
          f"CTRL 0x{words[bank0 + 48 + i]:x}, "
          f"STATUS 0x{words[bank0 + 96 + i]:x}")
for i in range(6):
    print(f"Q1 QSPI pad {qspi_pad_names[i]:<3} 0x{words[qspi_pad + i]:x}")
for i in range(qspi_pins):
    print(f"Q1 QSPI {qspi_pin_names[i]:<3} CTRL 0x{words[qspi_ctrl + i]:x}, "
          f"STATUS 0x{words[qspi_status + i]:x}")
for i, name in enumerate(summary_names):
    print(f"Q12 initial {name:<18} 0x{words[summary_initial + i]:x}")
for i, name in enumerate(summary_names):
    print(f"Q12 event   {name:<18} 0x{words[summary_event + i]:x}")

print("complete" if words[done] == 0x600dd00d else f"NOT COMPLETE 0x{words[done]:x}")
