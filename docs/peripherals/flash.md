# Flash and XIP

Firmware is executed directly from `sysbus.flash0`, a mapped memory. The bootrom and the flash functions of the SDK use a controller, `RP2040XIPSSI` (`emulation/peripherals/spi/rp2040_xip_ssi.cs`) or `RP2350QMI` (`emulation/peripherals/spi/rp2350_qmi.cs`), with the flash model `W25QXX` (`emulation/externals/w25q16.cs`), which changes the same memory.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| Execution from flash | ✅ | ✅ |
| Controller | `sysbus.xip_ssi` at `0x18000000` | `sysbus.qmi` at `0x400d0000`, direct mode |
| Erase and program | ✅ | ✅ |
| DMA requests | 38 and 39 | ❌ |
| XIP cache, counters, streaming | ❌ | ❌ |
| Cache as SRAM | ❌ | plain memory at `0x13ffc000` |
| Second chip select, PSRAM | not in the chip | ❌ |

## What works

- `flash_range_erase` and `flash_range_program`
- Erase of 4, 32 and 64 kB and of the whole chip
- Identification: JEDEC ID (`0x9f`), manufacturer and device ID (`0x90`, `0xab`), unique ID (`0x4b`), SFDP (`0x5a`)
- Status registers 1-3 with write enable `0x06` or `0x50`. `QE` is set, as in a new chip. `0x01` with two bytes writes registers 1 and 2
- RP2040: standard, dual and quad reads, also in the continuous mode used by the second stage
- RP2040: reads by the DMA through the SSI, as in the example `flash/ssi_dma`
- RP2040: interrupts of the SSI on IRQ 6: levels of the FIFOs with their thresholds, overflow and underflow. They follow the datasheet (4.10.7) and are not measured. `RISR` is assumed to have no `TXE` while the SSI is disabled

## Limitations

**Do not work**

- RP2350: address translation, timing and formats of `M0` and `M1` (only stored), `AUTO_CS0N`
- Protection of blocks by the status registers, which are only stored
- Security registers, suspend and resume, power-down, QPI mode
- XIP control registers, cache as SRAM at `0x15000000`, streaming
- Transmit-only and EEPROM modes of the SSI, its error flags in `SR`

**Differ from the hardware**

- There is no cache: every read has the same speed, and data are never old
- Programming replaces bytes. A real flash can only change bits from 1 to 0, so a missing erase is not noticed
- Erase and program take no time, `BUSY` is always 0
- A status register written after `0x50` keeps its value like after `0x06`, and the one-time bits `LB1`-`LB3` can be cleared
- SFDP is the table of a W25Q128JV with the density of the configured memory
- Firmware can write to the flash addresses directly, this changes the flash
- Reads of the flash while it is being programmed work. On a real chip they crash

## Unique ID

`flash_get_unique_id` returns the parameter `uniqueId` of `W25QXX`, 8 bytes with the highest one first. The default is `0xe661a4c1234567` followed by the capacity byte of the JEDEC ID: `e6 61 a4 c1 23 45 67 15` for 2 MB. Every board has the same ID, so give machines that talk to each other different ones, in a `.repl` file:

```
xip_flash:
    uniqueId: 0xe661a4c1234567aa
```

or in the monitor before the firmware starts: `sysbus.xip_ssi.xip_flash UniqueId 0xe661a4c1234567aa` (`sysbus.qmi.xip_flash` on RP2350).

On RP2040 this is also the ID of `pico_get_unique_board_id`. RP2350 takes that one from the OTP, parameter `chipId` of [`sysbus.otp`](otp.md). In the monitor `sysbus.otp ChipId 0x...` changes it. The bootrom copies it to boot RAM when it boots, so set it before the firmware starts. With `bootFromFlash true` the bootrom does not run and the ID is 0.

## Measured on hardware

The answers to the commands were measured on a W25Q128JV with RP2350, see `tests/hardware/id_questions`: the unique ID and the device ID repeat, `SR2` is `0x02` and `SR3` `0x60`. The flash chips of Pico (W25Q16JV) and Pico 2 (W25Q32JV) are assumed to be the same except for the capacity. What a write changes in the status registers comes from the datasheet.

## Tests

- `tests/unit/flash`, `tests/unit/ssi`, `tests/unit/boot`
- `tests/testcases/flash`, `tests/testcases/rp2350/flash`
