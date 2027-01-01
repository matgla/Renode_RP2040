# SPI

The common implementation is `RpSpiBase`
(`emulation/peripherals/spi/rp_spi_base.cs`), with `RP2040SPI` and `RP2350SPI`
for the respective chips. It is a master and a slave. It changes the pins edge by edge
at the configured speed, so it can work with a [PIO](pio.md), with devices on pins and
with the SPI models of Renode. The controllers are `sysbus.spi0` and `sysbus.spi1`.

The controller of the flash is another one, see [Flash and XIP](flash.md).

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.spi0` | `0x4003c000`, interrupt 18 | `0x40080000`, interrupt 31 |
| `sysbus.spi1` | `0x40040000`, interrupt 19 | `0x40088000`, interrupt 32 |
| DMA requests of `spi0`, TX and RX | 16, 17 | 24, 25 |
| DMA requests of `spi1`, TX and RX | 18, 19 | 26, 27 |
| Output of TX | always on | only during a frame, or while a slave is selected and `SOD` = 0 |

## Connecting a device

**A model of Renode** (`ISPIPeripheral`) is registered at the controller. Its chip select is usually a pin driven by SIO, so connect this pin as well. A flash with chip select on GPIO17:

```
flash_memory: Memory.MappedMemory @ sysbus 0x30000000 {
    size: 0x100000
}

flash_device: SPI.W25QXX @ spi0 {
    underlyingMemory: flash_memory
}

gpio:
    17 -> flash_device@0
```

If the model has no input for chip select, give the pin to the controller instead:

```
spi0:
    chipSelectPin: 17
```

The device then gets data only while the pin is low, and `FinishTransmission` when it goes high. Without `chipSelectPin`, a pin with the function `SPI0 CSn` ends the transmission.

Frames of 4 to 8 bits are sent as one byte, frames of 9 to 16 bits as two, the high one first
and aligned to the right. The response is cut to the frame width. In Microwire a registered
`ISPIPeripheral` gets the 8-bit control byte and then zeros while it answers.

**Several models** are connected through `SPIMultiplexer` of Renode, with one chip select input for each:

```
mux: SPI.SPIMultiplexer @ spi0 {
    init: { SetActiveLow 0; SetActiveLow 1 }
}

flash_device: SPI.W25QXX @ mux 0 {
    underlyingMemory: flash_memory
}

other_device: SPI.W25QXX @ mux 1 {
    underlyingMemory: other_memory
}

gpio:
    17 -> mux@0
    20 -> mux@1
```

**Two boards** in one emulation can be connected with each other, see [spi_master_slave](../../tests/testcases/spi/spi_master_slave). Use `emulation SetGlobalSerialExecution true` and a quantum shorter than the time of 8 frames, because the slave gets all bits of a quantum at once. As on the hardware, a slave takes a word from its FIFO when CSn goes low and loses it when CSn goes high, so keep CSn high until the master is configured.

**A device on pins** works on SCK, TX, RX and CS, for example as a model with `IGPIOReceiver` connected in the `.repl` file. Pins can also be connected with each other, see [redirected SPI pins](../../tests/testcases/pio/clocked_input/raspberry_pico_with_redirected_spi.repl).

## What works

- Master and slave in all 4 modes, frames of 4 to 16 bits, 8-word FIFOs, loopback
- Motorola, TI and Microwire frames, including back-to-back frames; Microwire is half duplex
- CSn/FSS, SCK and TX with the levels and times of the hardware, also between frames
- Speed from `clk_peri` and both dividers. Nothing is sent while `clk_peri` is off
- Interrupts of both cores: receive, transmit, timeout (32 bit periods) and overrun
- [DMA](dma.md) requests
- 8 and 16-bit accesses, XOR, SET and CLEAR aliases

## Limitations

**Do not work**

- FRF = 3 is reserved and undefined. It is transferred as Motorola with a warning
- A real device model for the exact width of a 9 to 15-bit frame is not provided; the controller
  sends two bytes and logs a warning once per width

**Differ from the hardware**

- An `ISPIPeripheral` gets the whole frame when it starts and works in every mode, also in one that the real device does not support
- A TI slave releases TX with the last falling edge, the chip up to 1.5 periods later
- The DMA requests of a slave wait for the end of the quantum. At high speed the FIFO can overrun, set a shorter quantum then
- The reset of the block in `RESETS` does not reset the model

Times, idle levels and the rules of the slave, including TI and Microwire, are [measured on RP2350](../../tests/hardware/spi_questions/README.md). RP2040 is not measured, the model assumes the same rules, except the output of TX, which follows the datasheet. FRF = 3 remains the documented Motorola-with-warning default.

## Tests

- `tests/unit/spi` on both chips, `emulation/tests/peripherals/spi`
- `tests/testcases/spi` and `tests/testcases/rp2350/spi`: `spi_dma`, `spi_flash` and `spi_master_slave`
- `tests/testcases/pio/clocked_input`
