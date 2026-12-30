# Boot, cores and memory

The cores are the `CortexM` models of Renode, the memories are plain mapped memories. They are described in `cores/rp2040.repl` and `cores/rp2350a.repl`.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Cores | 2 × Cortex-M0+, 125 MIPS | 2 × Cortex-M33, 150 MIPS, no Hazard3 |
| Bootrom | 16 kB, `bootroms/rp2040/b2.elf` | 32 kB, `bootroms/rp2350/bootrom-combined.bin` |
| Flash | 2 MB at `0x10000000` | 4 MB at `0x10000000` |
| Aliases of the flash | `0x13000000` | `0x14000000` |
| SRAM | 264 kB | 520 kB |
| Boot RAM | — | 1 kB, write-once bits and boot locks |
| USB RAM | 4 kB, as plain memory | 4 kB, as plain memory |
| Core 0 starts from | bootrom, then the second stage in flash | vector table in flash |
| Core 1 starts from | bootrom, waits for the FIFO sequence of the SDK | bootrom, waits for the FIFO sequence of the SDK |

## What works

- RP2040 runs its real bootrom: it copies the second stage from flash and starts the firmware
- `multicore_launch_core1` on both chips
- Functions of the bootrom, for example flash programming on RP2040
- A reboot by the [watchdog](watchdog.md)

On RP2350 the start address has to be set after the firmware is loaded, see [Configuration](../configuration.md#raspberry-pico-2).

## Limitations

**Do not work**

- Start of the firmware by the bootrom of RP2350: OTP, QMI, image verification, partitions and encrypted images
- RISC-V cores of RP2350
- USB boot (BOOTSEL), there is no USB
- Aliases of the flash at `0x11000000` and `0x12000000`, and the SRAM banks without striping at `0x21000000` on RP2040

**Differ from the hardware**

- The speed of the cores is constant, it does not follow `clk_sys`. Only the timers and SysTick do
- There are no wait states and no cache, see [Flash and XIP](flash.md)
- Cores execute many instructions at once, see [Accuracy](../configuration.md#accuracy)
- On RP2040 a register that no model has returns its reset value from the SVD file. On RP2350 it returns 0. Both log a warning
- The size of flash is fixed. For another one change `flash0` in the `.repl` file

## Tests

- `tests/testcases/multicore`, `tests/testcases/rp2350/multicore`
- Every example starts this way
