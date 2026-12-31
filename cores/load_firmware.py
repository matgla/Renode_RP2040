#
# load_firmware.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

# loadBootrom @path - loads the bootrom of a chip to address 0, .elf or .bin.
# Used by boards/initialize_board.resc.
#
# loadFirmware @path - loads a firmware image for either chip.
#
# .elf: LoadELF, for the symbols and the RAM segments, then the file contents
#       of every PT_LOAD with a file size > 0 are written to its physical
#       address again. LoadELF writes zeros over a segment whose physical
#       address is shared with a following one (the .bss segment of an
#       RP2350 image sits on the last IMAGE_DEF), so the rewrite restores
#       the flash image. See BT9 in plans/generalization/PLAN_boot.txt.
#       RP2350: segments that the startup code copies to RAM are reported to
#       sysbus.coprocessors, which has to know their coprocessor instructions.
# .bin: LoadBinary to the flash base.
#
# The whole flash is filled with 0xff (erased state) before the image is loaded,
# so a second loadFirmware removes the first image. Add further images (e.g. an
# application next to a bootloader) with sysbus LoadELF or LoadBinary.
# An error stops the calling script.
# After loading both cores start from the bootrom (VectorTableOffset 0),
# because LoadELF guesses a vector table. Scripts that want a different
# start (bootFromFlash, flash/nuke) set it after loadFirmware.
#
# bootFromFlash true|false - RP2350 only. true: core 0 skips the bootrom and
# starts from the vector table at the beginning of flash, also after a reset.
# For firmware without IMAGE_DEF, which the bootrom rejects.

import clr
import struct

clr.AddReference("Infrastructure")

from System import Array, Byte

BOOTROM_BASE = 0x00000000
FLASH_BASE = 0x10000000
PT_LOAD = 1


def _fill_flash():
    size = int(monitor.Machine["sysbus.flash0"].Size)
    chunk = Array[Byte]([0xFF] * 65536)
    for offset in range(0, size, 65536):
        monitor.Machine["sysbus"].WriteBytes(chunk, FLASH_BASE + offset)


def _parse(command):
    # Parse prints the error and returns False, the calling script would go on
    if not monitor.Parse(command):
        raise Exception("Command failed: %s" % command)


def _read_file(path):
    with open(path, "rb") as f:
        return f.read()


def _check_elf(path, data):
    if data[:4] != b"\x7fELF":
        raise Exception("Not an ELF file: %s" % path)
    if data[4:5] != b"\x01":
        raise Exception("Only 32-bit ELF files are supported: %s" % path)


def _coprocessors():
    # Only RP2350 has them
    try:
        return monitor.Machine["sysbus.coprocessors"]
    except Exception:
        return None


def _rewrite_load_segments(data):
    coprocessors = _coprocessors()
    phoff = struct.unpack("<I", data[28:32])[0]
    phentsize, phnum = struct.unpack("<HH", data[42:46])
    for i in range(phnum):
        offset = phoff + i * phentsize
        p_type, p_offset, vaddr, p_paddr, p_filesz, _memsz, _flags, _align = struct.unpack(
            "<IIIIIIII", data[offset:offset + 32]
        )
        if p_type == PT_LOAD and p_filesz > 0:
            # Binary files are read as str in IronPython, so convert each byte
            if vaddr != p_paddr and coprocessors is not None:
                coprocessors.AddCopiedCode(p_paddr, vaddr, p_filesz)
            segment = Array[Byte]([ord(c) for c in data[p_offset:p_offset + p_filesz]])
            monitor.Machine["sysbus"].WriteBytes(segment, p_paddr)


def _strip_path(path):
    return path[1:] if path.startswith("@") else path


def _is_bin(path):
    return path.lower().endswith(".bin")


def mc_loadBootrom(path):
    path = _strip_path(path)
    if _is_bin(path):
        _parse("sysbus LoadBinary @%s 0x%x" % (path, BOOTROM_BASE))
    else:
        _parse("sysbus LoadELF @%s" % path)
    # Every reset restores this image, see rp_bootrom.cs
    _parse("sysbus.bootrom0 Protect")


def mc_loadFirmware(path):
    path = _strip_path(path)
    is_bin = _is_bin(path)
    # Before flash is erased, so that a wrong path changes nothing
    data = _read_file(path)
    if not is_bin:
        _check_elf(path, data)
    _fill_flash()
    if _coprocessors() is not None:
        _coprocessors().ClearCopiedCode()
    if is_bin:
        _parse("sysbus LoadBinary @%s 0x%x" % (path, FLASH_BASE))
    else:
        _parse("sysbus LoadELF @%s" % path)
        _rewrite_load_segments(data)
    for cpu in ("cpu0", "cpu1"):
        _parse("sysbus.%s VectorTableOffset 0x0" % cpu)


def mc_bootFromFlash(enabled):
    if str(enabled).lower() not in ("true", "false"):
        raise Exception("Use true or false, not: %s" % enabled)
    if str(enabled).lower() == "true":
        _parse("sysbus.cpu0 InitVectorTableOffset 0x%x" % FLASH_BASE)
        _parse("sysbus.cpu0 VectorTableOffset 0x%x" % FLASH_BASE)
