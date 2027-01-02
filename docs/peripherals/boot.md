# Boot, cores and memory

The cores are the `CortexM` models of Renode, the memories are plain mapped memories. They are described in `cores/rp2040.repl` and `cores/rp2350a.repl`.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Cores | 2 × Cortex-M0+, 125 MIPS | 2 × Cortex-M33, 150 MIPS, no Hazard3 |
| Bootrom | 16 kB, `bootroms/rp2040/b2.elf` | 32 kB, stepping A4, `bootroms/rp2350/bootrom-combined.bin` |
| Flash | 2 MB at `0x10000000` | 4 MB at `0x10000000` |
| Aliases of the flash | `0x13000000` | `0x14000000`, `0x1c000000` |
| SRAM | 264 kB | 520 kB |
| Boot RAM | — | 1 kB, write-once bits and boot locks |
| USB RAM | 4 kB, as plain memory | 4 kB, as plain memory |
| Core 0 starts from | bootrom, then the second stage in flash | bootrom, then the image in flash |
| Core 1 starts from | bootrom, waits for the FIFO sequence of the SDK | bootrom, waits for the FIFO sequence of the SDK |

## What works

- Both chips run their real bootrom, also after a reboot by the [watchdog](watchdog.md):

| The bootrom starts | RP2040 | RP2350 |
| :--- | :---: | :---: |
| Firmware in flash | ✅ second stage with a right CRC | ✅ image with an IMAGE_DEF |
| Watchdog vector (scratch 4-7) | ✅ | ✅ SRAM and flash |
| Image in SRAM (`RAM_IMAGE`) | — | ✅ |
| [POWMAN](powman.md) vector (`BOOT0-3`) | — | ✅ |
| USB code, when flash is blank or BOOTSEL is pressed | ✅ waits forever | ✅ waits forever |

- `multicore_launch_core1` on both chips
- `multicore_reset_core1` on both chips
- Functions of the bootrom, for example flash programming
- Cores can write to the bootrom memory, but every reset restores it

## Loading firmware

`loadFirmware @file` loads an `.elf` or `.bin` file. It erases the flash to `0xff` first and both cores start in the bootrom. It is available after one of the `boards/initialize_*.resc` scripts.

`sysbus LoadELF` damages the last block of an RP2350 image, so the bootrom rejects it. It still works together with a start address set by hand, see [Configuration](../configuration.md#raspberry-pico-2).

Set `sysbus.sio BootselPressed true` before a reset to boot RP2350 with BOOTSEL pressed.

## Limitations

**Do not work**

- Partition tables, address translation, signed and encrypted images, boot from OTP and from UART on RP2350
- RISC-V cores of RP2350
- USB boot (BOOTSEL), there is no USB
- Aliases of the flash at `0x11000000` and `0x12000000`, and the SRAM banks without striping at `0x21000000` on RP2040

**Differ from the hardware**

- A check of the bootrom of RP2350 that fails is logged as `rcp_panic` and the core goes on. The hardware stops, see [Coprocessors](coprocessors.md)
- The speed of the cores is constant, it does not follow `clk_sys`. Only the timers and SysTick do
- Secure code cannot enable the MPU of the Non-secure state. Renode would also apply it to the calls of the Secure gateways of the bootrom
- There are no wait states and no cache, see [Flash and XIP](flash.md)
- Cores execute many instructions at once, see [Accuracy](../configuration.md#accuracy)
- On RP2040 a register that no model has returns its reset value from the SVD file. On RP2350 it returns 0. Both log a warning
- The size of flash is fixed. For another one change `flash0` in the `.repl` file

## Tests

- `tests/testcases/multicore`, `tests/testcases/rp2350/multicore`
- `tests/unit/boot`
- Every example starts this way
