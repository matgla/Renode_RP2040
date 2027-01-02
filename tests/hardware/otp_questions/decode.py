#!/usr/bin/env python3
"""Prints the output of measure.sh with the names of otp_questions.h and checks ECC and CRC. Usage: decode.py file

The identifiers of the chip (CHIPID, RANDID, INFO_CRC) and its calibration are not printed, only whether they are
consistent. The raw output of measure.sh has them, do not commit it."""
import pathlib
import re
import sys
import zlib

ECC_MASKS = (0b0000001010110101011011, 0b0000000011011001101101, 0b0000001100011110001110,
             0b0000000000011111110000, 0b0000001111100000000000, 0b0111111111111111111111)
PRIVATE = {**{row: f"CHIPID{row}" for row in range(4)}, **{row: f"RANDID{row - 4}" for row in range(4, 12)},
           0x10: "ROSC_CALIB", 0x11: "LPOSC_CALIB", 0x36: "INFO_CRC0", 0x37: "INFO_CRC1"}


def encode(value):
    for bit, mask in enumerate(ECC_MASKS):
        value |= (bin(value & mask).count("1") & 1) << (16 + bit)
    return value


def crc32_not_reflected(data):
    crc = 0xffffffff
    for byte in data:
        crc ^= byte << 24
        for _ in range(8):
            crc = (crc << 1 ^ (0x04c11db7 if crc >> 31 else 0)) & 0xffffffff
    return crc ^ 0xffffffff


header = (pathlib.Path(__file__).parent / "otp_questions.h").read_text()
names = re.findall(r'X\(\w+, "(.*?)"\)', header)

words = []
for line in open(sys.argv[1]):
    if re.match(r"0x[0-9a-f]+:", line):
        words += [int(x, 16) for x in line.split(":")[1].split()]

if len(words) != 1 + len(names) + 64 + 128 + 64 + 128 + 1:
    print(f"NOT COMPLETE: {len(words)} words")
    sys.exit(1)

print(f"CPUID 0x{words[0]:08x}")
for name, value in zip(names, words[1:]):
    print(f"{name:<78} 0x{value:x}")
position = 1 + len(names)
sw_lock, raw, ecc, locks = (words[position + a:position + b] for a, b in ((0, 64), (64, 192), (192, 256), (256, 384)))

print("Q1 SW_LOCK that are not 0: " + ", ".join(f"{i}: 0x{x:x}" for i, x in enumerate(sw_lock) if x))
print("Q1, Q4 rows 0x000-0x07f that are not 0. ECC: the upper 8 bits are the ones of the code")
for row, value in enumerate(raw):
    if value:
        data = value & 0xffff if value >> 22 != 3 else ~value & 0xffff
        kind = "ECC" if value == encode(value & 0xffff) else "ECC with BRP" if value ^ 0xffffff == encode(data) else "no ECC"
        window = ecc[row // 2] >> 16 * (row & 1) & 0xffff
        shown = PRIVATE.get(row, f"0x{value:06x}")
        print(f"  0x{row:03x} {shown:<12} {kind}, OTP_DATA {'same' if window == data else 'different'}")
print("Q1 rows 0xf80-0xfff that are not 0")
for row, value in enumerate(locks):
    if value:
        print(f"  0x{row + 0xf80:03x} page {row // 2} LOCK{row & 1} 0x{value:06x}")

data = b"".join(x.to_bytes(4, "little") for x in ecc[:0x36 // 2])
stored = ecc[0x36 // 2]
print("Q3 CRC32 of bytes 0x00-0x6b of OTP_DATA, seed and final XOR all ones, reflected as in the datasheet: "
      + ("INFO_CRC" if zlib.crc32(data) == stored else "not INFO_CRC"))
print("Q3 the same, not reflected: " + ("INFO_CRC" if crc32_not_reflected(data) == stored else "not INFO_CRC"))
print("complete" if words[-1] == 0x600dd00d else f"NOT COMPLETE 0x{words[-1]:x}")
