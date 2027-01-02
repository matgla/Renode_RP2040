# Renode RP2040 and RP2350 simulation

Simulation of the Raspberry Pi RP2040 and RP2350 microcontrollers for [Renode](https://github.com/renode/renode). It runs the same ELF files as a Raspberry Pico, so firmware can be tested and debugged without a board.

> [!CAUTION]
> **Work in progress**, it may contain bugs. RP2350 has only basic support.

![Pico bench](./images/bench.png)

# What it can do

- Run unmodified firmware on both cores, started by the real bootrom of the chip
- Simulate PIO programs, also together with DMA, SPI and connected devices
- Connect LEDs, buttons, 7-segment displays, and I2C sensors and displays to the pins
- Draw a board in the [editor](docs/board_editor.md), run firmware on it and use its displays, buttons and serial terminal in a web browser
- Test firmware automatically with Robot Framework. Over 50 [pico-examples](docs/tests.md) are tested this way

| | RP2040 | RP2350 |
| :--- | :---: | :---: |
| Two cores, FIFOs, spinlocks | ✅ | ✅ |
| GPIO with interrupts | ✅ | ✅ |
| UART | ✅ | ✅ |
| Timers, watchdog | ✅ | ✅ |
| Reset of single peripherals | ✅ | ✅ |
| Clocks, PLL, XOSC | ✅ | ✅ |
| SPI | ✅ | ✅ |
| I2C | ✅ | ✅ |
| DMA | ✅ | ✅ |
| PIO | ✅ | ✅ |
| ADC | ✅ | ✅ |
| Flash programming | ✅ | ✅ |
| PWM | ✅ | ✅ |
| Time of day with an alarm (`pico_aon_timer`) | ❌ | ✅ |
| USB | ❌ | ❌ |

Many of them have limits. Every model has [its own page](docs/peripherals/README.md) with what works on each chip and what does not.

# Quick start

You need Renode **1.17.1** (exactly this version, on Linux `renode-1.17.1.linux-portable.tar.gz`) and the .NET 10 SDK.

```bash
git clone https://github.com/matgla/Renode_RP2040.git
cd Renode_RP2040
./scripts/build_peripherals.sh
renode --console
```

Then in the Renode console:

```
$global.FIRMWARE=@my_firmware.elf
include @run_firmware.resc
showAnalyzer sysbus.uart0
start
```

Raspberry Pico 2, your own board and other settings are in [Configuration](docs/configuration.md).

# Tests

```bash
./scripts/setup_venv.sh                       # once, Python dependencies
./scripts/run_tests.sh                        # integration tests of both chips
./scripts/run_single_test.sh blink            # tests with a matching name
python3 scripts/run_unit_tests.py             # unit tests
```

# Documentation

- [Configuration](docs/configuration.md): boards, Pico 2, accuracy, building
- [Peripherals](docs/peripherals/README.md), their limitations, and [what is missing](docs/todo.md)
- [Board editor](docs/board_editor.md)
- [Tested examples](docs/tests.md), [I2C unit tests](docs/i2c_unit_testing.md), [profiling of tests](docs/profiling.md), [CI](docs/ci.md)

# License

MIT, see [LICENSE](LICENSE).
