#
# load_firmware.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

# loadFirmware @path - loads a firmware image for either chip.
#
# .elf: LoadELF, for the symbols and the RAM segments, then the file contents
#       of every PT_LOAD with a file size > 0 are written to its physical
#       address again. LoadELF writes zeros over a segment whose physical
#       address is shared with a following one (the .bss segment of an
#       RP2350 image sits on the last IMAGE_DEF), so the rewrite restores
#       the flash image. See BT9 in plans/generalization/PLAN_boot.txt.
# .bin: LoadBinary to the flash base.
#
# Flash is filled with 0xff (erased state) before the image is loaded.
# After loading both cores start from the bootrom (VectorTableOffset 0),
# because LoadELF guesses a vector table. Scripts that want a different
# start (prepare_rp2350.resc, flash/nuke) set it after loadFirmware.

import clr
import os
import struct

clr.AddReference("Infrastructure")

from System import Array, Byte

FLASH_BASE = 0x10000000
PT_LOAD = 1


def _fill_flash():
    size = int(monitor.Machine["sysbus.flash0"].Size)
    chunk = Array[Byte]([0xFF] * 65536)
    for offset in range(0, size, 65536):
        monitor.Machine["sysbus"].WriteBytes(chunk, FLASH_BASE + offset)


def _rewrite_load_segments(path):
    with open(path, "rb") as f:
        data = f.read()
    if data[:4] != b"\x7fELF":
        raise Exception("Not an ELF file: %s" % path)
    if data[4:5] != b"\x01":
        raise Exception("Only 32-bit ELF files are supported: %s" % path)
    phoff = struct.unpack("<I", data[28:32])[0]
    phentsize, phnum = struct.unpack("<HH", data[42:46])
    for i in range(phnum):
        offset = phoff + i * phentsize
        p_type, p_offset, _vaddr, p_paddr, p_filesz, _memsz, _flags, _align = struct.unpack(
            "<IIIIIIII", data[offset:offset + 32]
        )
        if p_type == PT_LOAD and p_filesz > 0:
            # Binary files are read as str in IronPython, so convert each byte
            segment = Array[Byte]([ord(c) for c in data[p_offset:p_offset + p_filesz]])
            monitor.Machine["sysbus"].WriteBytes(segment, p_paddr)


def mc_loadFirmware(path):
    if path.startswith("@"):
        path = path[1:]
    _fill_flash()
    if path.lower().endswith(".bin"):
        monitor.Parse("sysbus LoadBinary @%s 0x%x" % (path, FLASH_BASE))
    else:
        monitor.Parse("sysbus LoadELF @%s" % path)
        _rewrite_load_segments(path)
    for cpu in ("cpu0", "cpu1"):
        monitor.Parse("sysbus.%s VectorTableOffset 0x0" % cpu)
