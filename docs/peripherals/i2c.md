# I2C

The model `RP2040I2C` (`emulation/peripherals/i2c/rp2040_i2c.cs`) is a master that works on whole bytes. The controllers are `sysbus.i2c0` and `sysbus.i2c1`, only on RP2040.

A write to `IC_DATA_CMD` is executed at once: the byte goes to the connected device, or a byte is read from it to the RX FIFO. There is no delay and no activity on the SDA and SCL pins.

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.i2c0` | `0x40044000`, interrupt 23 | ❌ |
| `sysbus.i2c1` | `0x40048000`, interrupt 24 | ❌ |
| DMA requests | ❌ | ❌ |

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

## What works

- Transfers driven by polling, as in `i2c_write_blocking` and `i2c_read_blocking` of the SDK
- Transfers without STOP, followed by a repeated START
- An abort when no device has the address
- Interrupts, except the cases below

## Limitations

**Do not work**

- DMA: the requests are not connected to the DMA, a transfer paced by I2C never ends
- XOR, SET and CLEAR aliases of the registers: writes are lost with a warning. This affects `hw_set_bits` and `i2c_set_slave_mode` of the SDK
- 8 and 16-bit accesses to the registers
- Slave mode, general call and START byte. The test `slave_mem_i2c` uses `I2CEEPROM` as the slave
- 10-bit addresses, they are cut to 8 bits

**Differ from the hardware**

- `TX_EMPTY` is set after a transfer and not when the controller is enabled. A driver that waits for this interrupt to start a transfer never starts
- `IC_ENABLE.ABORT` does not end a transfer
- The FIFOs are not flushed after an abort
- Disabling the controller does not clear the error interrupts
- `IC_DATA_CMD` reads back the command bits together with the data, use only the low 8 bits
- An open transfer is not visible in `IC_STATUS`
- SCL counters have no effect

## Tests

- `tests/unit/i2c` and `emulation/tests/peripherals/i2c`, described in [I2C unit tests](../i2c_unit_testing.md)
- `tests/testcases/i2c`, the examples listed in [Tested examples](../tests.md)
