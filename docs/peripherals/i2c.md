# I2C

Both chips use `RpI2cBase` (`emulation/peripherals/i2c/rp_i2c_base.cs`), with `RP2040I2C` and `RP2350I2C` as small classes on top. The controllers are `sysbus.i2c0` and `sysbus.i2c1`, each works as a master and as a slave.

A transfer takes the time given by the SCL counters, with the byte as the smallest step. The commands wait in the TX FIFO, and a master without a STOP command holds the bus. There is no activity on the SDA and SCL pins.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.i2c0` | `0x40044000`, interrupt 23, DMA 32 and 33 | `0x40090000`, interrupt 36, DMA 44 and 45 |
| `sysbus.i2c1` | `0x40048000`, interrupt 24, DMA 34 and 35 | `0x40098000`, interrupt 37, DMA 46 and 47 |

## Connecting a device

Add the device to the `.repl` file of your board with its 7-bit address:

```
using "boards/raspberry_pico.repl"

bmp280: I2C.BMP280 @ i2c0 0x76
```

| Model | Device |
| :--- | :--- |
| `BMP280` | temperature and pressure sensor |
| `HT16K33` | LED display driver |
| `I2CEEPROM` | memory |
| `LCD1602_I2C` | text display |
| `LIS3DH`, `MMA8451` | accelerometers |
| `MCP9808` | temperature sensor |
| `MPL3115A2` | altimeter |
| `MPU6050` | accelerometer and gyroscope |
| `PA1010D` | GPS |
| `PCF8523` | real-time clock |
| `SSD1306` | OLED display |

They are in `emulation/externals/`. I2C models of Renode can be connected, too. For your own device write a class with the interface `II2CPeripheral`.

A device with a 10-bit address is one registered above `0x7f`.

## Connecting two controllers

Wires between the pins of two controllers are one line in the `.repl` file:

```
i2c1:
    WiredTo: i2c0
```

Each of them can be the master or the slave, and both reach the devices of the other. They have to be in one machine. `slave_mem_i2c` runs this way.

## What works

- Polling, interrupts and DMA
- Transfers without STOP, repeated START, also by a change of the direction, and with RESTART disabled
- Slave mode: read requests that hold SCL until the program has written data, a full RX FIFO with and without `RX_FIFO_FULL_HLD_CTRL`, `IC_SLV_DATA_NACK_ONLY`
- 7 and 10-bit addresses, general call, START byte
- Aborts with their sources and the number of flushed commands, `IC_ENABLE.ABORT`, disabling in the middle of a transfer
- Two masters on one bus, the second one waits for STOP
- XOR, SET and CLEAR aliases, 8 and 16-bit accesses

## Measured behaviour

Flags, FIFOs and errors follow [measurements on RP2040 and RP2350](../../tests/hardware/i2c_questions/README.md), both chips behave the same. Some of it is not what the datasheet tells:

- `IC_DMA_TDLR` and `IC_DMA_RDLR` have no effect: the DMA is requested while there is room in the TX FIFO or data in the RX FIFO. Writes of values above 15 are ignored
- The requests go on after an abort, although `TX_ABRT` holds the TX FIFO empty. The words are lost
- A slave that writes data before the master has asked for it gets `TX_ABRT` with `ABRT_MASTER_DIS`, the data is lost
- `IC_COMP_VERSION` is `0x3230312a` on RP2040, as in the datasheet, and `0x3230332a` on RP2350
- A write to an XOR, SET or CLEAR alias reads the register first, with its side effects: an alias of `IC_DATA_CMD` takes a byte from the RX FIFO and sends it as a command, an alias of `IC_CLR_*` clears the interrupts (measured on RP2350 only)
- A slave disabled while it has to answer a read keeps SCL low. The bus stays busy, also after `ABORT` of the master
- `ABORT` of a master with a full RX FIFO and `RX_FIFO_FULL_HLD_CTRL` ends the hold: the next byte is lost with `RX_OVER`. The slave asks for the byte (`RD_REQ`) already while the FIFO is full (measured on RP2350 only)

## Limitations

**Differ from the hardware**

- SDA and SCL stay released. `IC_SDA_HOLD`, `IC_SDA_SETUP` and the rise times have no effect, a program that reads the pins or a PIO does not see the transfer
- No lost arbitration: a master never starts while the bus is in use
- `START_DET` is set together with `ACTIVITY`, not a few cycles later
- After a read command the chip takes the next one from the TX FIFO earlier
- A device gets all written bytes together at STOP or repeated START and acknowledges always. It can't hold SCL

## Tests

- `tests/unit/i2c` and `emulation/tests/peripherals/i2c`, described in [I2C unit tests](../i2c_unit_testing.md). `I2CTwoControllersTests` expects the values of the real chip
- `tests/testcases/i2c` and `tests/testcases/rp2350/i2c`, the examples listed in [Tested examples](../tests.md)
- On RP2350 the examples of the sensors print with `double`. They need a build with `PICO_DEFAULT_DOUBLE_IMPL=compiler` until the double coprocessor is simulated
- `tests/hardware/i2c_questions`, a program that measures the real chip
