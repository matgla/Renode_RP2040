# Renode RP2040 and RP2350 Simulation (**WIP**)

> [!CAUTION]
> **_work in progress_** - it may contain bugs or incorrect simulators behaviour.

This repository contains RP2040 MCU simulation description for [Renode](https://github.com/renode/renode), with **basic support for RP2350** (Arm Cortex-M33 cores).
Currently supported peripherals are described in the [peripherals section](#supported-peripherals-and-hardware).

It is a framework to build your own board level simulations that use RP2040 or RP2350.
There are predefined board descriptions:
- Raspberry Pico (RP2040): `boards/raspberry_pico.repl`
- Raspberry Pico 2 (RP2350A): `boards/raspberry_pico2.repl`

# Supported Peripherals And Hardware

$${\color{green}✓}$$ supported, $${\color{yellow}✓}$$ partially supported, $${\color{red}✗}$$ not supported, — not present in the chip

|    Peripheral   |  RP2040  |  RP2350  | Known Limitations  |
|       :---:     |  :---:   |  :---:   |       :---:        |
| **Boot** | $${\color{green}✓}$$ | $${\color{yellow}✓}$$ | RP2350: the real bootrom is loaded, but its flash boot path (OTP, QMI, image verification) is not modelled. Core 0 starts from the vector table of the flash image (also after a watchdog reboot), core 1 waits in the bootrom and is launched with the SDK FIFO handshake |
| **SIO** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Shared `RpSioBase` (CPUID, GPIO, inter-core FIFOs — depth 8 on RP2040, 4 on RP2350 — spinlocks). RP2040 adds dividers and the QSPI HI GPIO bank, FIFO interrupts on both cores. RP2350 adds doorbells, per-core `PERI_NONSEC` (inert, interpolators/TMDS are not modelled) and erratum E2. No XOR/SET/CLEAR aliases; 8/16-bit writes replicate the value on all byte lanes. Not modelled: interpolators, TMDS encoder, RISC-V MTIME/soft IRQ, Secure/Non-secure banking, and the pins behind `GPIO_HI_*` on RP2350 (`GPIO_HI_IN` reads 0, HI writes are stored only) |
| **IRQ** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Propagation from some peripherals is implemented |
| **DMA** | $${\color{green}✓}$$ | $${\color{red}✗}$$ | DMA implemented with ringing and control blocks support |
| **Clocks** | $${\color{yellow}✓}$$ | $${\color{green}✓}$$ | RP2040: mostly just stubs, but with tree propagation, virtual time is always correct |
| **GPIO** | $${\color{green}✓}$$ | $${\color{yellow}✓}$$ | Pins manipulation implemented, with interrupts support. Output enable from the selected peripheral is kept separate from the `OEOVER` field of `GPIOx_CTRL`; SIO keeps the written OUT/OE values and applies them when a pin gets the SIO function. `OUTOVER`, `OEOVER` and the pad `OD` bit act on the last level written by the peripheral. PIO may need to be manually reevaluated due to CPU emulation (it's not step by step). Look for RP2040_SPI (PL022) peripheral as an example. Statuses may not be adequate to simplify simulation for now. RP2350: GPIO30-47 (RP2350B) not supported |
| **XOSC** | $${\color{green}✓}$$ | $${\color{green}✓}$$ |  |
| **ROSC** | $${\color{green}✓}$$ | $${\color{red}✗}$$ |  |
| **PLL** | $${\color{green}✓}$$ | $${\color{green}✓}$$ |  |
| **SysConfig** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **SysInfo** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **PIO** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | IRQ and DMA supported, no `OUT_STICKY` |
| **USB** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **UART** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | Reimplemented PL011 to support DREQ generation for DMA and PIO interworking (in the future, not done yet) |
| **SPI** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Clock configuration not yet supported. Only master mode implemented with only one mode. Interworking with PIO is implemented! |
| **I2C** | $${\color{green}✓}$$ | $${\color{red}✗}$$ | Master mode, interrupts, DMA support |
| **PWM** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **Timers** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Alarms implemented, but not all registers. RP2350: TIMER0 and TIMER1 |
| **Watchdog** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | RP2040: tick generator is stubbed with just LimitTimer. RP2350: counts ticks of the TICKS block, scratch registers and reboot reason are kept over reboot |
| **RTC** | $${\color{red}✗}$$ | — | RP2350 has no RTC |
| **ADC** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Implemented, but RESD files were not verified. Resets and IRQs to be checked and to be added in all cases. |
| **SSI** | $${\color{yellow}✓}$$ | — | Implemented, XIP support/caches are stubbed. Resets/IRQs/DMA requests to be filled. RP2350 has QMI instead |
| **XIP** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | RP2040: partially implemented, bootrom correctly starts firmware. RP2350: flash is plain mapped memory, no cache |
| **Resets** | $${\color{green}✓}$$ | $${\color{yellow}✓}$$ | RP2040: device resetting works, added to support watchdog fully. RP2350: RESET_DONE reports all peripherals ready |
| **PSM** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Just a stub, doesn't reset anything, but model states |
| **Coprocessors** | — | $${\color{yellow}✓}$$ | Not implemented by Renode, so emulated with CPU hooks (`RP2350Coprocessors`). RCP (p7) checks always pass and salt is reported as initialised, GPIO coprocessor (p0) is fully emulated, double coprocessor (p4) arithmetic is not emulated yet |
| **TICKS** | — | $${\color{green}✓}$$ | Tick generators, COUNT is not modelled |
| **RISC-V cores (Hazard3)** | — | $${\color{red}✗}$$ | Only Cortex-M33 cores are simulated |
| **QMI, OTP, POWMAN, HSTX, TRNG, SHA256** | — | $${\color{red}✗}$$ |  |

# Requirements

- Renode **1.17.1**, use exactly this version. On Linux take `renode-1.17.1.linux-portable.tar.gz`
- .NET 10 SDK, to build the peripherals
- Python 3, for tests and the visualization

Build the peripherals once, and after every change in `emulation/`:

```bash
./scripts/build_peripherals.sh
```

The script finds Renode on `PATH`. Set `RenodePath` to use another one.

# Running firmware

## Raspberry Pico

`run_firmware.resc` in the root of the repository starts a firmware from an ELF file. In the Renode console:

```
$global.FIRMWARE=@my_firmware.elf
include @run_firmware.resc
showAnalyzer sysbus.uart0
start
```

## Raspberry Pico 2

RP2350 has basic support. Core 0 starts from the vector table in flash:

```
path add @path/to/Renode_RP2040
include @boards/initialize_raspberry_pico2.resc
sysbus LoadELF @my_firmware.elf
sysbus.cpu0 InitVectorTableOffset 0x10000000
sysbus.cpu0 VectorTableOffset 0x10000000
showAnalyzer sysbus.uart0
start
```

## Your own board

Describe the devices connected to the Pico in a `.repl` file that starts with `using "boards/raspberry_pico.repl"`.
[raspberry_clock.repl](raspberry_clock.repl) is an example with a LED, a button and a 7-segment display. Then set the file before the script is included:

```
$platform_file=@my_board.repl
$global.FIRMWARE=@my_firmware.elf
include @run_firmware.resc
```

To connect many simulated boards use the GPIOConnector of Renode, as in the [MSPC Board Simulation](https://github.com/matgla/mspc-south-bridge/).

## Accuracy

Renode executes many instructions of one core at once. If your firmware depends on exact timing between cores or devices, use a smaller quantum, the simulation gets slower:

```
emulation SetGlobalQuantum "0.000001"
```

# Board visualization

![gui](./images/gui_example.png)

LEDs, buttons and 7-segment displays of a board based on Raspberry Pico can be shown in a web browser. Install the dependencies in the Python environment Renode is started from:

```bash
pip3 install -r visualization/requirements.txt
```

Load a firmware with `run_firmware.resc`, then use

```
startVisualization 8080
```
and open localhost:8080 in your web browser.

Layouts are defined by user and can be saved in JSON file with `save` button inside `layout` section.
They can be loaded on the page, too, or with `visualizationLoadLayout @path_to_file`. `stopVisualization` closes the server.

If a 7-segment display is drawn wrong, zoom or refresh the page.

# Testing

```bash
./scripts/setup_venv.sh                       # once, Python dependencies
./scripts/run_tests.sh                        # all integration tests
./scripts/run_tests.sh --board rp2350         # one board: rp2040 or rp2350
./scripts/run_single_test.sh blink            # tests with a matching name
python3 scripts/run_unit_tests.py             # unit tests
```

The list of tested examples is in [docs/tests.md](docs/tests.md).

# Documentation

- [Tested pico-examples](docs/tests.md)
- [How the PIO simulation works, and its benchmark](docs/pio.md)
- [I2C](docs/i2c_support.md) and [its unit tests](docs/i2c_unit_testing.md)
- [Profiling of tests](docs/profiling.md)
- [Missing features](docs/todo.md)

# License

MIT, see [LICENSE](LICENSE).
