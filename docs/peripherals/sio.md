# SIO

The common part is `RpSioBase` (`emulation/peripherals/sio/rp_sio_base.cs`), the rest is in `RP2040SIO` and `RP2350SIO`. The name is `sysbus.sio` on both chips.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Address | `0xd0000000` | `0xd0000000` |
| CPUID, 32 spinlocks | ✅ | ✅ |
| FIFO between the cores | 8 words | 4 words |
| FIFO interrupts | 15 and 16, both reach both cores | 25, each core has its own |
| GPIO | 30 pins | GPIO0-29 |
| Upper GPIO bank | 6 QSPI pins | values are stored, no pins |
| Integer divider | ✅ | not in the chip |
| Doorbells | not in the chip | ✅, interrupt 26 |
| Interpolators | ❌ | ❌ |
| TMDS encoder, RISC-V timer | not in the chip | ❌ |

## What works

- Multicore functions of the SDK: launch of core 1, FIFO, spinlocks, mutexes, queues
- `GPIO_OUT` and `GPIO_OE` keep their values and are applied when a pin gets the SIO function
- Errors of the FIFO: `WOF` and `ROE`
- Erratum E2 of RP2350: a write to `0x180`-`0x1fc` releases a spinlock

## Limitations

**Do not work**

- Interpolators: reads return 0 with a warning
- GPIO32-47 behind `GPIO_HI_*` on RP2350. Bits 24-31 are the pins of `gpio_qspi` (USB DP/DM, SCLK, SS, SD0-SD3) and work; `sysbus.sio BootselPressed true` pulls the pad of SS low like the button of the board, the pad, `INTR` and `GPIO_HI_IN` see it
- Separate Secure and Non-secure registers of RP2350. `PERI_NONSEC` is only stored

**Differ from the hardware**

- The divider gives the result at once, not after 8 cycles
- Division by 0 on RP2040 leaves the last quotient and remainder. The datasheet does not describe the result
- `FIFO_ST`: on RP2040 a flag is cleared by writing 1 to it, as in the register table. RP2350 clears both with any write, measured on the chip
- A core that reads pins driven by a [PIO](pio.md) sees them as they were after the last execution of the PIO

## Tests

- `tests/unit/sio`
- `tests/testcases/multicore`, `tests/testcases/divider` and their versions in `tests/testcases/rp2350`
- `tests/hardware/sio_questions`, a program that measures the real chip
