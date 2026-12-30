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
| **Clocks** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | One implementation (`RpClocksBase`) for both chips: CTRL/DIV/SELECTED registers, frequencies computed on demand, resus, FC0 frequency counter, GPOUT (shared `RpClockOutput`) and GPIN inputs (set `Gpin0Frequency`/`Gpin1Frequency` from the monitor or a `.repl`; they count only while a pin has the `CLOCK_GPINn` function). SysTick follows `clk_sys` on both chips. Not modelled: clock gating by `WAKE_EN`/`SLEEP_EN` and the SLEEP state, DORMANT wake-up, resus by TIMEOUT, FC0 timing (the measurement completes at once), duty cycle/PHASE/NUDGE, and core speed (still 125/150 MHz whatever `clk_sys` is) |
| **GPIO** | $${\color{green}✓}$$ | $${\color{yellow}✓}$$ | Pins manipulation implemented, with interrupts support. Output enable from the selected peripheral is kept separate from the `OEOVER` field of `GPIOx_CTRL`; SIO keeps the written OUT/OE values and applies them when a pin gets the SIO function. `OUTOVER`, `OEOVER` and the pad `OD` bit act on the last level written by the peripheral. PIO may need to be manually reevaluated due to CPU emulation (it's not step by step). Look for RP2040_SPI (PL022) peripheral as an example. Statuses may not be adequate to simplify simulation for now. RP2350: GPIO30-47 (RP2350B) not supported |
| **XOSC** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | Register behaviour follows the datasheets (invalid codes, `BADWRITE` write-1-to-clear, `COUNT` reads 1 while running). `STABLE`/`LOCK` are set at once instead of after the startup delay. DORMANT writes only log a warning, the chip is not stopped |
| **ROSC** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | Shared `RpRoscBase`: range and divider follow the datasheets, drive strength is the popcount of the DS field, randomisation is stored only. The absolute frequency is a model (RP2040 reset 0x5fbe9b, RP2350 reset 11 MHz), not characterised in the datasheets either. DORMANT writes only log a warning |
| **PLL** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | Output is 0 when powered down or a divider is 0, BYPASS gives the XOSC frequency. RP2350 adds the `LOCK_N` sticky interrupt (IRQ 42/43) |
| **SysConfig** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **SysInfo** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **PIO** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | IRQ and DMA supported, no `OUT_STICKY` |
| **USB** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **UART** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | Reimplemented PL011 to support DREQ generation for DMA and PIO interworking (in the future, not done yet) |
| **SPI** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Clock configuration not yet supported. Only master mode implemented with only one mode. Interworking with PIO is implemented! |
| **I2C** | $${\color{green}✓}$$ | $${\color{red}✗}$$ | Master mode, interrupts, DMA support |
| **PWM** | $${\color{red}✗}$$ | $${\color{red}✗}$$ |  |
| **Timers** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | Alarms implemented, but not all registers. The counter and alarms follow the tick source: the watchdog tick generator on RP2040 (`clk_ref` / `CYCLES` while `ENABLE` is set) and TICKS Timer0/Timer1 on RP2350, standing still at frequency 0. RP2350: TIMER0 and TIMER1 |
| **Watchdog** | $${\color{green}✓}$$ | $${\color{green}✓}$$ | RP2040: LimitTimer tick generator (with the RP2040-E1 doubling in the watchdog counter only). RP2350: counts ticks of the TICKS block, scratch registers and reboot reason are kept over reboot |
| **RTC** | $${\color{red}✗}$$ | — | RP2350 has no RTC |
| **ADC** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Implemented, but RESD files were not verified. Resets and IRQs to be checked and to be added in all cases. |
| **SSI** | $${\color{yellow}✓}$$ | — | Implemented, XIP support/caches are stubbed. Resets/IRQs/DMA requests to be filled. RP2350 has QMI instead |
| **XIP** | $${\color{yellow}✓}$$ | $${\color{yellow}✓}$$ | RP2040: partially implemented, bootrom correctly starts firmware. RP2350: flash is plain mapped memory, no cache |
| **Resets** | $${\color{green}✓}$$ | $${\color{yellow}✓}$$ | RP2040: device resetting works, added to support watchdog fully. RP2350: RESET_DONE reports all peripherals ready |
| **PSM** | $${\color{yellow}✓}$$ | $${\color{red}✗}$$ | Just a stub, doesn't reset anything, but model states |
| **Coprocessors** | — | $${\color{yellow}✓}$$ | Not implemented by Renode, so emulated with CPU hooks (`RP2350Coprocessors`). RCP (p7) checks always pass and salt is reported as initialised, GPIO coprocessor (p0) is fully emulated, double coprocessor (p4) arithmetic is not emulated yet |
| **TICKS** | — | $${\color{green}✓}$$ | Tick generators (`clk_ref` / `CYCLES` while enabled), `COUNT` counts down the remaining `clk_ref` cycles |
| **RISC-V cores (Hazard3)** | — | $${\color{red}✗}$$ | Only Cortex-M33 cores are simulated |
| **QMI, OTP, POWMAN, HSTX, TRNG, SHA256** | — | $${\color{red}✗}$$ |  |

# How PIO simulation works

The PIO is written in C# (`RP2040ManagedPio`), it works without a native library. The blocks are named `sysbus.pio0` and `sysbus.pio1`. The first seconds are 2-4 times slower, until
.NET optimizes the code, see [PIO Benchmark](#pio-benchmark).

Cycles in which no state machine executes anything are skipped, so a waiting PIO costs almost nothing.

Many PIO cycles are executed at one moment of the virtual time, at most one global quantum. A device that needs exact times has to use the cycle number
instead of the virtual time: every pin change is reported by the event `IPioPins.Driven` as (block, system clock cycle, output levels, output enables).

Every pin change that somebody reacts to is delivered one by one, this is the slowest part of fast signals. Changes of a pin without listeners are merged: only
the last level and the edge flags in `INTR` are updated after a batch of cycles. A listener is a connection in a `.repl` file, a hook on the GPIO, an enabled interrupt,
a subscriber of `IPioPins.Driven` or a program in the other PIO that reads pins. Everything that can't be ruled out counts as a listener, see `RpGpioBase.IsPinWatched`.

DMA transfers paced by a PIO are prepared before a batch of cycles: the model gets up to 256 words of every FIFO and moves them in the cycle in which the DMA would.
The last word of a transfer always goes through the DMA model, so interrupts and chaining are not affected. `sysbus.pio0 DmaStreams false` goes back to single transfers.

PIO blocks don't have threads of their own. A block is executed up to the current time before every access to its registers (with the exact time of the core),
before a change of a pin that its program reads and at the end of every quantum. A core sees the right state of the PIO also in the middle of a quantum, but changes
that nobody asked about (pins, interrupts, DMA requests) are delivered at the end of the quantum at the latest.
The PIO is also executed before every access to the registers of the DMA and before a start of its channels, so words are neither moved before the start of a channel
nor missing when a core checks the progress.

A block that reads pins of another block gets their changes in the right cycle, whatever the quantum is. Two blocks that read pins of each other are simulated in turns,
each of them up to the cycle in which the other may change something, so such programs are slower the more often they do anything.

Known limitations: a core that reads pins driven by a PIO through `SIO` sees them as they were after the last execution of the block, and a device that measures
the virtual time instead of using `IPioPins.Driven` sees many changes at the same time.

`sysbus.pio0 StartTrace "file"` writes every change of the pin outputs with its system clock number.

# How to use Raspberry Pico simulation

To use Raspberry Pico simulation clone Renode_RP2040 repository, then add path to it and include `boards/initialize_raspberry_pico.resc`.

Example use:
```
(monitor) path add @repos/Renode_RP2040
(monitor) include @boards/initialize_raspberry_pico.resc
(raspberry_pico) sysbus LoadELF @repos/Renode_RP2040/pico-examples/build/hello_world/serial/
hello_serial.elf
(raspberry_pico) showAnalyzer sysbus.uart0
(raspberry_pico) start
```
> [!NOTE]
> set VectorTableOffset to valid address for your firmware, for pico-examples it can be __VECTOR_TABLE symbol.

You may use it inside your simulation scripts, look at `tests/prepare.resc` as an example.

# RP2350 (Raspberry Pico 2) basic support

RP2350A with Cortex-M33 cores is described in `cores/rp2350a.repl`, Raspberry Pico 2 board in `boards/raspberry_pico2.repl`.
pico-examples built with `PICO_BOARD=pico2` (`scripts/build_pico_examples.sh pico2`) run `hello_serial`, `blink`, `hello_gpio_irq`, `hello_multicore`, `multicore_runner`, `multicore_runner_queue`, `multicore_doorbell`, `hello_timer`, `timer_lowlevel`, `hello_divider`, `hello_48MHz` and `hello_watchdog`.

```
(monitor) path add @repos/Renode_RP2040
(monitor) include @boards/initialize_raspberry_pico2.resc
(raspberry_pico_2) sysbus LoadELF @hello_serial.elf
(raspberry_pico_2) sysbus.cpu0 InitVectorTableOffset 0x10000000
(raspberry_pico_2) sysbus.cpu0 VectorTableOffset 0x10000000
(raspberry_pico_2) showAnalyzer sysbus.uart0
(raspberry_pico_2) start
```

Supported peripherals and limitations are listed in the [peripherals section](#supported-peripherals-and-hardware).

# How to define own board
Raspberry Pico configuration may be extended to configure board connections.
As an example you can check `tests/pio/clocked_input/raspberry_pico_with_redirected_spi.repl`.

Then you can include `boards/initialize_custom_board.resc` after setting $platform_file variable that points to your board.

```
$platform_file=@my_board.repl
include @boards/initialize_custom_board.resc
```

# Easy firmware execution
In the root of repository, there is the `run_firmware.resc` script that configures RP2040 with specified firmware in ELF file.

Just define your script or use renode console to use it.

```
$global.FIRMWARE=my_awesome_binary.elf
include @run_firmware.resc
```

If you need to use your own board:
```
$platform_file=@my_awesome_board.repl
$global.FIRMWARE=my_awesome_binary.elf
include @run_firmware.resc
```

# Board visualization
There is possibility to visualize board using python visualization plugin.
> [!IMPORTANT]
> Only Raspberry Pico based boards are currently supported
> You can add buttons or leds and they will be automatically registered
> But totally different boards are not supported yet

To use it create python virtual env, then inside virtualenv:
```
pip3 install -r visualization/requirements.txt
renode --console your_simulation.resc

inside renode console:
(rasbperry_pico) startVisualization 8080
```
and open localhost:8080 in your web browser.

[`raspberry_clock.repl`](./raspberry_clock.repl) is an example of a custom board for the GUI: a Raspberry Pico with a LED, a button and a 4-digit 7-segment display.
Start Renode from the root of the repository:
```
(monitor) $global.FIRMWARE=@your_firmware.elf
(monitor) $platform_file=@raspberry_clock.repl
(monitor) include @run_firmware.resc
(rasbperry_pico) startVisualization 8080
(rasbperry_pico) start
```
Use `pause` before `stopVisualization`.

Layouts are defined by user and can be saved in JSON file with `save` button inside `layout` section.

Loading is supported from website or with `visualizationLoadLayout @path_to_file` command.

Elements on PCB can be marked as board elements with `visualizationSetBoardElement <name>` command.
But they are not rendered yet. This is planned feature.

Example GUI may look like shown below:
![gui](./images/gui_example.png)

## Known bugs
There is a bug that sometimes 7-segment display is not rendered correctly.
Zooming or refreshing browser seems to fix the problem as a workaround.

# Multi Node simulation.
Many RP2040 simulators may interwork together. I am using that possibility in full MSPC simulation. To interwork between them GPIOConnector may be used, please check existing usage (`simulation` directory):
 [MSPC Board Simulation](https://github.com/matgla/mspc-south-bridge/)

# Emulation accuracy
Renode is using optimizations to speed up emulation executing huge number of instructions at once per core.
This leads to accuracy problems which may be visible in some testing scenarios.
To improve accuracy you can use command:
``` emulation SetGlobalQuantum "0.000001" ```
With value necessary for your needs.

You can check example usages inside tests/pio/pio_blink/pio_blink.resc or tests/adc/adc_console/adc_console.resc.

# Renode Version

This respository is highly coupled with Renode version.
Use this repository with stable Renode **1.17.1**.

On Linux use `renode-1.17.1.linux-portable.tar.gz` (bundled runtime, used by CI).

Building `Peripherals.dll` requires the .NET 10 SDK. The build looks for Renode assemblies in `RenodePath`
(default `/opt/renode`); `scripts/build_peripherals.sh` derives it from the `renode` found on `PATH`, otherwise pass it explicitly:

```bash
dotnet build emulation/Peripherals.csproj -c Release -p:RenodePath=/path/to/renode_1.17.1-portable
```

# Testing
I am testing simulator code using official pico-examples and some custom made build on top of pico-examples. For more informations look at pico_example_patches. Current tests list with statuses:

## Test Setup

Tests require Python dependencies to be installed. The recommended way is to use a virtual environment:

```bash
# Setup virtual environment and install dependencies
./scripts/setup_venv.sh

# Run tests
./scripts/run_tests.sh

# Run tests of one board only: rp2040, rp2350 or all (default)
./scripts/run_tests.sh --board rp2350
```

RP2040 tests are listed in `tests/tests.yaml`, RP2350 tests in `tests/tests_rp2350.yaml`.

Alternatively, you can manually set up the environment:

```bash
# Create virtual environment
python3 -m venv venv

# Activate it
source venv/bin/activate

# Install dependencies
pip install -r tests/requirements.txt

# Run tests
./scripts/run_tests.sh
```

Scripts in `scripts/` that build or run tests share one lock, so a second one started in the same checkout waits for the first.

The test runner now builds `emulation/Peripherals.csproj` once at the start of a run and uses the precompiled DLL via `cores/initialize_peripherals.resc`. For live source compilation while developing peripherals, include `cores/initialize_peripherals_source.resc` explicitly.

## PIO Benchmark

`benchmarks/run_benchmarks.py` measures how many times slower than real time the PIO is simulated, lower is better. It needs built pico-examples and `Peripherals.dll`.

```bash
# All scenarios
python3 benchmarks/run_benchmarks.py

# Only the scenarios with these names, compared with another built tree
python3 benchmarks/run_benchmarks.py clock_30mhz bus -b /path/to/other/Renode_RP2040
```

Every scenario also checks that the pins (or UART) work, a broken model fails instead of being fast.

In CI a pull request is compared with `main` on the same machine, the table is in the summary of the workflow run. A slowdown over 20% is only a warning.
Results of `main` are collected with charts on the `benchmark-history` branch.

## ADC
| Example | Passed |
| :---: | :---:    |
| [adc_console](https://github.com/raspberrypi/pico-examples/tree/master/adc/adc_console) | $${\color{green}✓}$$ |
| [dma_capture](https://github.com/raspberrypi/pico-examples/tree/master/adc/dma_capture) | $${\color{green}✓}$$ |
| [hello_adc](https://github.com/raspberrypi/pico-examples/tree/master/adc/hello_adc) | $${\color{green}✓}$$ |
| [joystick_display](https://github.com/raspberrypi/pico-examples/tree/master/adc/joystick_display) | $${\color{green}✓}$$ |
| [microphone_adc](https://github.com/raspberrypi/pico-examples/tree/master/adc/microphone_adc) | $${\color{green}✓}$$ |
| [onboard_temperature](https://github.com/raspberrypi/pico-examples/tree/master/adc/onboard_temperature) | $${\color{green}✓}$$ |
| [read_vsys](https://github.com/raspberrypi/pico-examples/tree/master/adc/read_vsys) | $${\color{green}✓}$$ |

## Blink
| Example | Passed |
| :---: | :---:    |
| [blink](https://github.com/raspberrypi/pico-examples/tree/master/blink) | $${\color{green}✓}$$ |

## Clocks
| Example | Passed |
| :---: | :---:    |
| [detached_clk_peri](https://github.com/raspberrypi/pico-examples/tree/master/clocks/detached_clk_peri) | $${\color{green}✓}$$ |
| [hello_48MHz](https://github.com/raspberrypi/pico-examples/tree/master/clocks/hello_48MHz) | $${\color{green}✓}$$ |
| [hello_gpout](https://github.com/raspberrypi/pico-examples/tree/master/clocks/hello_gpout) | $${\color{green}✓}$$ |
| [hello_resus](https://github.com/raspberrypi/pico-examples/tree/master/clocks/hello_resus) | $${\color{green}✓}$$ |

## Divider

| Example | Passed |
| :---: | :---:    |
| [divider](https://github.com/raspberrypi/pico-examples/tree/master/divider) | $${\color{green}✓}$$ |

## DMA
| Example | Passed |
| :---: | :---:    |
| [channel_irq](https://github.com/raspberrypi/pico-examples/tree/master/dma/channel_irq) | $${\color{green}✓}$$ |
| [control_blocks](https://github.com/raspberrypi/pico-examples/tree/master/dma/control_blocks) | $${\color{green}✓}$$ |
| [hello_dma](https://github.com/raspberrypi/pico-examples/tree/master/dma/hello_dma) | $${\color{green}✓}$$ |
| [sniff_crc](https://github.com/raspberrypi/pico-examples/tree/master/dma/sniff_crc) | $${\color{green}✓}$$ |

## Flash
| Example | Passed |
| :---: | :---:    |
| [cache_perfctr](https://github.com/raspberrypi/pico-examples/tree/master/flash/cache_perfctr) | $${\color{red}✗}$$ |
| [nuke](https://github.com/raspberrypi/pico-examples/tree/master/flash/nuke) | $${\color{green}✓}$$ |
| [program](https://github.com/raspberrypi/pico-examples/tree/master/flash/program) | $${\color{green}✓}$$ |
| [ssi_dma](https://github.com/raspberrypi/pico-examples/tree/master/flash/ssi_dma) | $${\color{green}✓}$$ |
| [xip_stream](https://github.com/raspberrypi/pico-examples/tree/master/flash/xip_stream) | $${\color{red}✗}$$ |

## GPIO
| Example | Passed |
| :---: | :---:    |
| [dht_sensor](https://github.com/raspberrypi/pico-examples/tree/master/gpio/dht_sensor) | $${\color{red}✗}$$ |
| [hello_7segment](https://github.com/raspberrypi/pico-examples/tree/master/gpio/hello_7segment) | $${\color{green}✓}$$ |
| [hello_gpio_irq](https://github.com/raspberrypi/pico-examples/tree/master/gpio/hello_gpio_irq) | $${\color{green}✓}$$ |

## Hello World

| Example | Passed |
| :---: | :---:    |
| [serial](https://github.com/raspberrypi/pico-examples/tree/master/hello_world/serial) | $${\color{green}✓}$$ |
| [usb](https://github.com/raspberrypi/pico-examples/tree/master/hello_world/usb) | $${\color{red}✗}$$ |

## I2C
| Example | Passed |
| :---: | :---:    |
| [bmp280_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/bmp280_i2c) | $${\color{green}✓}$$ |
| [bus_scan](https://github.com/raspberrypi/pico-examples/tree/master/i2c/bus_scan) | $${\color{green}✓}$$ |
| [ht16k33_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/ht16k33_i2c) | $${\color{green}✓}$$ |
| [lcd_1602_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/lcd_1602_i2c) | $${\color{green}✓}$$ |
| [lis3dh_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/lis3dh_i2c) | $${\color{green}✓}$$ |
| [mpc9808_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/mcp9808_i2c) | $${\color{green}✓}$$ |
| [mma8451_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/mma8451_i2c) | $${\color{green}✓}$$ |
| [mpl3115a2_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/mpl3115a2_i2c) | $${\color{green}✓}$$ |
| [mpu6050_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/mpu6050_i2c) | $${\color{green}✓}$$ |
| [pa1010d_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/pa1010d_i2c) | $${\color{green}✓}$$ |
| [pcf8523_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/pcf8523_i2c) | $${\color{green}✓}$$ |
| [slave_mem_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/slave_mem_i2c) | $${\color{green}✓}$$ |
| [ssd1306_i2c](https://github.com/raspberrypi/pico-examples/tree/master/i2c/ssd1306_i2c) | $${\color{green}✓}$$ |

## Interp

| Example | Passed |
| :---: | :---:    |
| [hello_interp](https://github.com/raspberrypi/pico-examples/tree/master/interp/hello_interp) | $${\color{red}✗}$$ |

## Multicore
| Example | Passed |
| :---: | :---:    |
| [hello_multicore](https://github.com/raspberrypi/pico-examples/tree/master/multicore/hello_multicore) | $${\color{green}✓}$$ |
| [multicore_fifo_irqs](https://github.com/raspberrypi/pico-examples/tree/master/multicore/multicore_fifo_irqs) | $${\color{green}✓}$$ |
| [multicore_runners](https://github.com/raspberrypi/pico-examples/tree/master/multicore/multicore_runner) | $${\color{green}✓}$$ |
| [multicore_runner_queue](https://github.com/raspberrypi/pico-examples/tree/master/multicore/multicore_runner_queue) | $${\color{green}✓}$$ |

## PIO
| Example | Passed |
| :---: | :---:    |
| [addition](https://github.com/raspberrypi/pico-examples/tree/master/pio/addition) | $${\color{green}✓}$$ |
| [apa102](https://github.com/raspberrypi/pico-examples/tree/master/pio/apa102) | $${\color{red}✗}$$ |
| [clocked_input](https://github.com/raspberrypi/pico-examples/tree/master/pio/clocked_input) | $${\color{green}✓}$$ |
| [differential_manchester](https://github.com/raspberrypi/pico-examples/tree/master/pio/differential_manchester) | $${\color{green}✓}$$ |
| [hello_pio](https://github.com/raspberrypi/pico-examples/tree/master/pio/hello_pio) | $${\color{green}✓}$$ |
| [hub75](https://github.com/raspberrypi/pico-examples/tree/master/pio/hub75) | $${\color{red}✗}$$ |
| [i2c](https://github.com/raspberrypi/pico-examples/tree/master/pio/i2c) | $${\color{red}✗}$$ |
| [ir_nec](https://github.com/raspberrypi/pico-examples/tree/master/pio/ir_nec) | $${\color{red}✗}$$ |
| [logic_analyser](https://github.com/raspberrypi/pico-examples/tree/master/pio/logic_analyser) | $${\color{red}✗}$$ |
| [manchester_encoding](https://github.com/raspberrypi/pico-examples/tree/master/pio/manchester_encoding) | $${\color{red}✗}$$ |
| [onewire](https://github.com/raspberrypi/pico-examples/tree/master/pio/onewire) | $${\color{red}✗}$$ |
| [pio_blink](https://github.com/raspberrypi/pico-examples/tree/master/pio/pio_blink) | $${\color{green}✓}$$ |
| [pwm](https://github.com/raspberrypi/pico-examples/tree/master/pio/pwm) | $${\color{red}✗}$$ |
| [quadrature_encoder](https://github.com/raspberrypi/pico-examples/tree/master/pio/quadrature_encoder) | $${\color{red}✗}$$ |
| [spi](https://github.com/raspberrypi/pico-examples/tree/master/pio/spi) | $${\color{red}✗}$$ |
| [squarewave](https://github.com/raspberrypi/pico-examples/tree/master/pio/squarewave) | $${\color{red}✗}$$ |
| [st7789_lcd](https://github.com/raspberrypi/pico-examples/tree/master/pio/st7789_lcd) | $${\color{red}✗}$$ |
| [uart_rx](https://github.com/raspberrypi/pico-examples/tree/master/pio/uart_rx) | $${\color{red}✗}$$ |
| [uart_tx](https://github.com/raspberrypi/pico-examples/tree/master/pio/uart_tx) | $${\color{red}✗}$$ |
| [ws2812](https://github.com/raspberrypi/pico-examples/tree/master/pio/ws2812) | $${\color{red}✗}$$ |

## PWM
| Example | Passed |
| :---: | :---:    |
| [hello_pwm](https://github.com/raspberrypi/pico-examples/tree/master/pwm/hello_pwm) | $${\color{red}✗}$$ |
| [led_fade](https://github.com/raspberrypi/pico-examples/tree/master/pwm/led_fade) | $${\color{red}✗}$$ |
| [measure_duty_cycle](https://github.com/raspberrypi/pico-examples/tree/master/pwm/measure_duty_cycle) | $${\color{red}✗}$$ |

## Reset
| Example | Passed |
| :---: | :---:    |
| [hello_reset](https://github.com/raspberrypi/pico-examples/tree/master/reset/hello_reset) | $${\color{red}✗}$$ |

## RTC
| Example | Passed |
| :---: | :---:    |
| [hello_rtc](https://github.com/raspberrypi/pico-examples/tree/master/rtc/hello_rtc) | $${\color{red}✗}$$ |
| [rtc_alarm](https://github.com/raspberrypi/pico-examples/tree/master/rtc/rtc_alarm) | $${\color{red}✗}$$ |
| [rtc_alarm_repeat](https://github.com/raspberrypi/pico-examples/tree/master/rtc/rtc_alarm_repeat) | $${\color{red}✗}$$ |

## SPI
| Example | Passed |
| :---: | :---:    |
| [bme280_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/bme280_spi) | $${\color{red}✗}$$ |
| [max7219_32x8_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/max7219_32x8_spi) | $${\color{red}✗}$$ |
| [max7219_8x7seg_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/max7219_8x7seg_spi) | $${\color{red}✗}$$ |
| [mpu9250_spi](https://github.com/raspberrypi/pico-examples/tree/master/spi/mpu9250_spi) | $${\color{red}✗}$$ |
| [spi_dma](https://github.com/raspberrypi/pico-examples/tree/master/spi/spi_dma) | $${\color{red}✗}$$ |
| [spi_flash](https://github.com/raspberrypi/pico-examples/tree/master/spi/spi_flash) | $${\color{red}✗}$$ |
| [spi_master_slave](https://github.com/raspberrypi/pico-examples/tree/master/spi/spi_master_slave) | $${\color{red}✗}$$ |

## System
| Example | Passed |
| :---: | :---:    |
| [hello_double_tap](https://github.com/raspberrypi/pico-examples/tree/master/system/hello_double_tap) | $${\color{red}✗}$$ |
| [narrow_io_write](https://github.com/raspberrypi/pico-examples/tree/master/system/narrow_io_write) | $${\color{red}✗}$$ |
| [unique_board_id](https://github.com/raspberrypi/pico-examples/tree/master/system/unique_board_id) | $${\color{red}✗}$$ |

# Timer
| Example | Passed |
| :---: | :---:    |
| [hello_timer](https://github.com/raspberrypi/pico-examples/tree/master/timer/hello_timer) | $${\color{green}✓}$$ |
| [periodic_sampler](https://github.com/raspberrypi/pico-examples/tree/master/timer/periodic_sampler) | $${\color{red}✗}$$ |
| [timer_lowlevel](https://github.com/raspberrypi/pico-examples/tree/master/timer/timer_lowlevel) | $${\color{green}✓}$$ |

# USB
| Example | Passed |
| :---: | :---:    |
| [device](https://github.com/raspberrypi/pico-examples/tree/master/usb/device) | $${\color{red}✗}$$ |
| [dual](https://github.com/raspberrypi/pico-examples/tree/master/usb/dual) | $${\color{red}✗}$$ |
| [host](https://github.com/raspberrypi/pico-examples/tree/master/usb/host) | $${\color{red}✗}$$ |

# Watchdog
| Example | Passed |
| :---: | :---:    |
| [hello_watchdog](https://github.com/raspberrypi/pico-examples/tree/master/watchdog/hello_watchdog) | $${\color{green}✓}$$ |

# License

MIT License

Copyright (c) 2024 Mateusz Stadnik (matgla@live.com)

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
