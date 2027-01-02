# Renode RP2040 and RP2350 Simulation - Agent Guide

## Project Overview

This repository contains a **RP2040 MCU simulation** for the [Renode](https://github.com/renode/renode) emulation framework. It provides a complete simulation of the Raspberry Pi RP2040 microcontroller, including support for various peripherals, multicore execution, and PIO (Programmable I/O) simulation. RP2350 (RP2350A, Cortex-M33 cores) has basic support.

**Project Status**: Work in progress (WIP). Some peripherals may contain bugs or incomplete implementations.

### Supported Peripherals

The page of every model with its addresses, interrupts and limitations is in `docs/peripherals/`.

| Peripheral | RP2040 | RP2350 | Notes |
|------------|--------|--------|-------|
| **Boot** | 🟢 Full | 🟡 Partial | Both chips run their real bootrom (`loadFirmware` starts both cores in it). RP2040: boot2 boots a flash image and a watchdog vector, also after a reboot. RP2350 (A4): flash image, watchdog vector in SRAM/flash, `RAM_IMAGE` and a POWMAN `BOOT0` vector; blank flash or BOOTSEL ends in the USB code. No USB boot (both chips), no UART boot of RP2350, no partition tables, address translation, OTP or secure boot |
| **SIO** | 🟡 Partial | 🟡 Partial | Shared `RpSioBase`: CPUID, GPIO, FIFOs (depth 8/4), spinlocks; RP2040 dividers + QSPI HI bank, RP2350 doorbells + E2 + QSPI HI bank (`GPIO_HI_*` bits 24-31). No interpolators, TMDS, MTIME, Secure/Non-secure banking, or RP2350 GPIO32-47 |
| **IRQ** | 🟡 Partial | 🟡 Partial | `RpNvicBase` with `RP2040NVIC`/`RP2350NVIC`: 32/52 lines, priority bits `0xc0`/`0xf0`, NMI by the level of the lines in `NmiMask` (RP2040 SYSCFG, RP2350 `RP2350Eppb` with `SLEEPCTRL`). Every line of a modelled block goes to both cores, core-local ones to their own. `tests/unit/irq` has a table of all inputs: a new model moves its row from `@{NOT_MODELLED}` to `@{LINES}`. No lock is held while the NVIC of Renode is called. Measured with `tests/hardware/irq_questions` |
| **DMA** | 🟡 Partial | 🟡 Partial | Shared `RpDma`: all channel features, timers, interrupts, checksums. RP2350: security registers without effect |
| **Clocks** | 🟢 Full | 🟢 Full | Shared `RpClocksBase` for both chips: CTRL/DIV/SELECTED, frequencies on demand, resus, FC0, GPOUT (`RpClockOutput`) and GPIN inputs (`Gpin0Frequency`/`Gpin1Frequency`, only while a pin has the `CLOCK_GPINn` function). SysTick follows `clk_sys` on both. Not modelled: WAKE_EN/SLEEP_EN gating and SLEEP, DORMANT wake-up, resus by TIMEOUT, FC0 timing, duty cycle/PHASE/NUDGE, core speed |
| **GPIO** | 🟢 Full | 🟡 Partial | `RpGpioBase` on masks with one `Update(mask)` path: function, OUTOVER/OEOVER, ISO latch (RP2350), OD, pulls with bus keeper, IE, INOVER, IRQOVER, interrupts of both cores and DORMANT_WAKE, RP2350 `IRQSUMMARY`. Pads by `RpPadsBase` tables with the reset values of both chips. QSPI banks of both chips (`gpio_qspi`, IRQ 14 / 23). Measured with `tests/hardware/gpio_questions`. No GPIO30-47 on RP2350 |
| **XOSC** | 🟢 Full | 🟢 Full | Shared `RpXoscBase` with `RP2040XOSC`/`RP2350XOSC`: crystal oscillator; `STABLE`/`LOCK` set at once, DORMANT writes only warn |
| **ROSC** | 🟢 Full | 🟢 Full | Shared `RpRoscBase`; range/divider/drive-strength (popcount) follow the datasheets, absolute frequency is a model (RP2040 0x5fbe9b, RP2350 11 MHz at reset) |
| **PLL** | 🟢 Full | 🟢 Full | Shared `RpPllBase` with `RP2040PLL`/`RP2350PLL`: system and USB PLL; RP2350 adds `LOCK_N` sticky interrupt (IRQ 42/43) |
| **SYSCFG** | 🟡 Partial | 🟡 Partial | `RpSysCfgBase`: `PROC_CONFIG` halted flags (debugger halt = `IsHalted`, not PSM), NMI masks of RP2040, the rest is only stored |
| **SYSINFO, TBMAN** | 🟢 Full | 🟢 Full | Constants from the `.repl`: RP2040 B2, RP2350 A4 (`chipId`) RP2350A (`packageSel`). The rig has A2 |
| **BUSCTRL** | 🟡 Partial | 🟡 Partial | `RpBusCtrlBase`: counters of core and DMA accesses (`tests/hardware/sysblocks_questions`), APB stalls. Core accesses are off by default because of the slow CPU memory hook, `$count_core_accesses=true` before the board script or `CountCoreAccesses true` turns them on. No contention or instruction fetches |
| **VREG_AND_CHIP_RESET** | 🟡 Partial | — | Reset reasons in `CHIP_RESET` (`PressRun`, `RescueReset`), `VREG`/`BOD` only stored. RP2350 has POWMAN |
| **PIO** | 🟡 Partial | 🟡 Partial | Shared `RpManagedPioBase`: IRQ, DMA and `OUT_STICKY` supported. RP2350: three blocks with flags of the neighbours, no GPIO30-47. Measured with `tests/hardware/pio_rp2350_questions`, `pio_exec_questions` and `pio_sticky_questions` |
| **USB** | 🔴 None | 🔴 None | Not implemented |
| **UART** | 🟡 Partial | 🟡 Partial | Shared `RpUartBase` with `RP2040Uart`/`RP2350Uart`: PL011 with character time from `clk_peri`, 32-place FIFOs, all interrupts, errors, loopback and DMA by the FIFO level; TX edges, RX decoding, CTS, RTS (`RTSEN`) and break on the pins, also with a PIO: TX edges are driven later with their own times (`IPinEdgeSource`, `RpGpioBase.DriveEdges`), RX characters come at register accesses and at the end of a quantum. `innerLock` is a leaf lock: clock source, pins, IRQ, DMA and `CharReceived` are used only after it is released (`Notify`) |
| **SPI** | 🟡 Partial | 🟡 Partial | Shared `RpSpiBase` with `RP2040SPI`/`RP2350SPI`: master and slave in 4 modes with the times measured on RP2350 (`tests/hardware/spi_questions`), DMA, `ISPIPeripheral` devices (several through `SPIMultiplexer`). TI/Microwire frames are included; FRF = 3 keeps the Motorola-with-warning default. `fifoLock` is a leaf lock: the slave runs in `LevelChanged` with the lock of the pins held |
| **I2C** | 🟡 Partial | 🟡 Partial | Shared `RpI2cBase` with `RP2040I2C`/`RP2350I2C`: master and slave, whole bytes with the time of SCL, DMA, `II2CPeripheral` devices. `WiredTo` connects two controllers, they share one lock. The pins are not driven. Measured with `tests/hardware/i2c_questions`, see `docs/peripherals/i2c.md` |
| **PWM** | 🟡 Partial | 🟡 Partial | Shared `RpPwmBase`: counter, divider, double buffering, DIVMODE B input, wrap IRQ, DREQ. `INOVER` of a B pin reaches the slice. RP2350: slices 8-11 have no pins (GPIO32-47) |
| **Timers** | 🟡 Partial | 🟡 Partial | Shared `RpTimerBase` with `RP2040Timer`/`RP2350Timer`: alarms, `ARMED` and `INTR`/`INTE`/`INTF`/`INTS` with their aliases as measured on RP2350 (`tests/hardware/timer_questions`), low-32-bit matching, `TIMEHW`/`TIMELW`; counter follows the tick source (watchdog TICK on RP2040, TICKS Timer0/Timer1 on RP2350), stops at frequency 0. Latched `TIMEHR`/`TIMELR`, `PAUSE`, `DBGPAUSE` and RP2350 `LOCKED` (only the time)/`SOURCE` as measured with `tests/hardware/id_questions` |
| **Watchdog** | 🟢 Full | 🟢 Full | Shared `RpWatchdogBase` with `RP2040Watchdog`/`RP2350Watchdog`: RP2040 LimitTimer tick generator (RP2040-E1 doubling in the counter only), RP2350 TICKS block. A watchdog reboot keeps REASON, scratch and SRAM; `machine Reset` clears REASON and scratch, SRAM is kept in both cases. RP2350 reports the reboot reason in POWMAN `CHIP_RESET` from POWMAN `WDSEL` |
| **RTC** | 🟢 Full | — | `RP2040Rtc`: calendar, alarm (IRQ 25), 2 periods of `clk_rtc` of write delay. From the datasheet and the SDK, not measured; assumptions are in `docs/peripherals/rtc.md`. PCF8523 I2C RTC is available as an external device |
| **ADC** | 🟡 Partial | 🟡 Partial | Shared `RpAdcBase` with `RP2040ADC`/`RP2350ADC`: polling, FIFO interrupts and DMA. Voltages are set by commands, RESD files are not verified, conversion errors and noise are not modelled. RP2350B's nine inputs are not modelled. Q1-Q10 were measured on RP2350B; RP2040 is assumed to follow the same rules |
| **SSI** | 🟡 Partial | — | RP2350 has QMI instead. Interrupts of the FIFO levels and errors on IRQ 6, from the datasheet |
| **XIP** | 🟡 Partial | 🟡 Partial | XIP support/caches stubbed |
| **Resets** | 🟢 Full | 🟢 Full | Shared `RpResetsBase` with `RP2040Resets`/`RP2350Resets`: every block with a model is reset by its bit and can not be reached until it is released (`SetPeripheralEnabled`), `DONE` of UART/SPI/ADC waits for the clock, `WDSEL` resets single blocks by the watchdog. All blocks are in reset after loading and `machine Reset`: scripts without firmware need `sysbus.resets ReleaseAll`. A model whose `Reset()` also touches other blocks or has work to finish implements `IBlockResettable` (GPIO, pads, PWM, DMA, I2C, PIO). Measured with `tests/hardware/resets_questions` |
| **PSM** | 🟡 Partial | 🟡 Partial | Common `RpPsmBase` (`psm/rp_psm_base.cs`): `DONE` is the valid stages with `FRCE_OFF` cleared (`0x0001ffff` on RP2040, `0x01ffffff` on RP2350 after reset). `FRCE_OFF` of a core halts it on 0→1 and resets it to the bootrom on 1→0, its NVIC is reset too (`ResetWithCore`, active lines are pending again) and the SIO FIFOs stay, so `multicore_reset_core1` works. The reset is executed at the next synchronisation. Other stages are only stored. RP2350 `WDSEL` is kept over a watchdog reboot |
| **Coprocessors** | — | 🟡 Partial | RP2350: RCP, GPIO and DCP (`RP2350DoubleCoprocessor`) emulated with CPU hooks. The DCP was measured with `tests/hardware/dcp_questions`, its instances are in `RP2350CortexM` |
| **TICKS** | — | 🟢 Full | RP2350 tick generators |
| **RISC-V cores (Hazard3)** | — | 🔴 None |  |
| **QMI** | — | 🟡 Partial | Direct mode over the flash chip, immediate. XIP reads do not use it, M0/M1 and address translation are only stored, no AUTO_CS0N, nothing on CS1 |
| **OTP** | — | 🟡 Partial | RP2350: factory rows (`chipId`, `randId*`), ECC, the four read windows, programming by `otp_access` of the bootrom, soft and hard locks, keys, IRQ 38, as measured with `tests/hardware/otp_questions` (read only: never program the OTP of the rig). `LoadRows`/`SaveRows` and the optional `persistentFile`. ARCHSEL to RISC-V, debug and glitch flags are only stored, see `docs/peripherals/otp.md` |
| **POWMAN** | — | 🟡 Partial | RP2350: `CHIP_RESET`, `SCRATCH0-7`, `BOOT0-3`, `WDSEL` with the `0x5afe` password; reset reasons in `CHIP_RESET`, `BOOTDIS`, other registers stored. Always-on timer (`RP2350AonTimer`, owned by `RP2350Powman`) with its alarm on IRQ 45, measured with `tests/hardware/aon_questions`: it survives every watchdog reboot except the POWMAN levels. A level selected in `WDSEL` is a chip-level reset: it also clears the watchdog scratch registers and REASON, and it needs CLOCKS or an earlier stage in PSM `WDSEL`. It clears PSM `WDSEL`, and `RESET_POWMAN`/`RESET_POWMAN_ASYNC` clear `SCRATCH` and `BOOT` as well. A watchdog reboot without a level does not change `CHIP_RESET`. Measured with `tests/hardware/reset_questions`; on hardware both POWMAN levels also lose SRAM, the model keeps it. Rescue/double-tap/brownout resets not modelled as sources |
| **HSTX, TRNG, SHA256** | — | 🔴 None |  |

## Technology Stack

- **Primary Language**: C# (for Renode peripherals)
- **Testing**: Robot Framework + Python + xUnit (C#)
- **Build System**: .NET SDK (for C#)
- **Board editor**: Python (aiohttp) and plain JavaScript, no build step

## Project Structure

```
.
├── boards/                    # Board configuration files
│   ├── raspberry_pico.repl   # Raspberry Pi Pico board definition
│   ├── raspberry_pico2.repl  # Raspberry Pi Pico 2 (RP2350A) board definition
│   ├── initialize_raspberry_pico.resc  # Initialization script
│   ├── initialize_custom_board.resc    # Custom RP2040 board, chooses the bootrom
│   ├── initialize_custom_rp2350_board.resc # Custom RP2350 board, chooses the bootrom
│   └── initialize_board.resc           # Common part: peripherals, board, bootrom, loadFirmware
├── bootroms/                  # Bootrom binaries of both chips
│   ├── rp2040/
│   └── rp2350/
├── cores/                     # MCU core definitions
│   ├── rp2040.repl           # RP2040 peripheral description
│   ├── rp2350a.repl          # RP2350A peripheral description (basic support)
│   ├── initialize_peripherals.resc     # Peripheral loading script (DLL mode)
│   ├── initialize_peripherals_source.resc # Source-mode peripheral loader
│   ├── load_firmware.py      # `loadFirmware`, `loadBootrom`, `bootFromFlash` monitor commands
│   └── load_peripherals.py   # DLL loader helper script
├── ci/                        # Image of the Linux CI jobs, see docs/ci.md
├── emulation/                 # C# peripheral implementations
│   ├── peripherals/          # Main peripheral implementations
│   │   ├── adc/              # ADC peripheral
│   │   ├── clocks/           # Clock system (XOSC, ROSC, PLL)
│   │   ├── dma/              # DMA controller
│   │   ├── gpio/             # GPIO and pads
│   │   ├── pio/              # PIO integration
│   │   ├── spi/              # SPI controllers
│   │   ├── resets/           # RESETS
│   │   ├── rtc/              # RTC of RP2040
│   │   ├── system/           # SYSINFO, SYSCFG, BUSCTRL, TBMAN, regulator of RP2040
│   │   ├── timer/            # Timers and watchdog
│   │   ├── uart/             # UART
│   │   └── ...
│   ├── externals/            # External device implementations
│   ├── tests/                # C# unit tests
│   │   └── peripherals/
│   │       ├── i2c/          # I2C unit tests
│   │       └── spi/          # SPI unit tests
│   ├── Peripherals.csproj    # .NET project file
│   ├── Peripherals.Tests.csproj # Unit test project
│   └── emulation.sln         # Visual Studio solution
├── tests/                     # Test suite
│   ├── testcases/            # Robot Framework integration tests
│   │   └── i2c/              # I2C peripheral tests
│   ├── unit/                 # Unit tests
│   │   └── i2c/              # I2C unit tests (Python/IronPython)
│   ├── pico-examples/        # Pico SDK examples (cloned)
│   ├── pico_examples_patches/# Patches for pico-examples
│   ├── tests.yaml            # RP2040 test list
│   ├── tests_rp2350.yaml     # RP2350 test list
│   └── requirements.txt      # Python dependencies
├── visualization/             # Board editor (Pico bench), nothing outside of this folder depends on it
│   ├── bench/                # Board editor that runs firmware in Renode: server.py, bridge.py (inside Renode), index.html, models.js (parts library), examples.js (boards of pico-examples), import.js (reads .repl and .resc)
│   └── requirements.txt
├── images/                    # Documentation images
├── output/                    # Everything the tests write (ignored): unit/, integration/, renode-test/, logs/ and snapshots/ of failed tests, profiling/
├── scripts/                   # Build and test scripts, only one runs at a time (repo_lock.py)
│   ├── setup_venv.sh         # Virtual environment setup
│   ├── build_peripherals.sh  # Builds Peripherals.dll
│   ├── build_pico_examples.sh# Build script for examples
│   ├── run_tests.sh          # Builds and runs integration tests
│   ├── run_single_test.sh    # The same for tests matching a pattern
│   ├── run_tests_quick.sh    # Smoke tests
│   ├── run_tests.py          # Parallel test runner used by the scripts above
│   ├── run_unit_tests.py     # C# and Renode unit tests (.sh and .bat wrappers)
│   ├── renode_test.sh        # renode-test with results in output/renode-test
│   ├── profile_test.py       # Profiling of one test
│   ├── renode_temp.py        # Runs a command with temporary files of Renode in tmp/renode
│   └── repo_lock.py          # Lock shared by the scripts
└── run_firmware.resc         # Quick firmware execution script
```

## Build and Test Commands

### Prerequisites

- **Renode Version**: 1.17.1 (highly coupled, use exactly this version)
- **.NET SDK**: 10.0, for building C# peripherals (Renode 1.17 runs on .NET 10)
- **Python 3**: For tests and the board editor

### Setup

```bash
# Setup Python virtual environment and install dependencies
./scripts/setup_venv.sh

# Or manually:
python3 -m venv venv
source venv/bin/activate
pip install -r tests/requirements.txt
```

### Building Peripherals DLL

Tests use a precompiled peripherals DLL by default and build it once per run. You can also build it manually:

```bash
# Build the peripherals DLL (one time). RenodePath points at the directory containing
# Infrastructure.dll (default /opt/renode; scripts/build_peripherals.sh derives it from `renode` on PATH)
dotnet build emulation/Peripherals.csproj -c Release -p:RenodePath=/path/to/renode

# The DLL will be created at:
# emulation/bin/Release/Peripherals.dll
```

**Note:** `cores/initialize_peripherals.resc` loads the precompiled DLL. For live source compilation during peripheral development, include `cores/initialize_peripherals_source.resc` instead.

### Running Tests

```bash
# Run all tests (builds pico-examples and runs test suite)
./scripts/run_tests.sh

# Run tests of one board only: rp2040, rp2350 or all (default)
./scripts/run_tests.sh --board rp2350

# Run tests matching a pattern
./scripts/run_single_test.sh blink --board rp2040

# Run with custom renode-test path
python3 scripts/run_tests.py -f tests/tests.yaml -f tests/tests_rp2350.yaml -e /path/to/renode-test

# Run with specific thread count
python3 scripts/run_tests.py -j 4
```

### Running Unit Tests

The project includes both C# unit tests and Renode-based unit tests with cross-platform support:

**Requirements:**
- .NET 6.0+ SDK (for C# unit tests, tested on .NET 10)
- Renode 1.17.1 (for Python unit tests)
- pico-examples built for both chips (for `tests/unit/boot`): `./scripts/build_pico_examples.sh && ./scripts/build_pico_examples.sh pico2`

**Quick start (all platforms):**
```bash
# Run all unit tests
python scripts/run_unit_tests.py

# Or on Linux/macOS:
./scripts/run_unit_tests.sh

# Or on Windows:
scripts\run_unit_tests.bat
```

**Run only C# unit tests:**
```bash
python scripts/run_unit_tests.py -c
```

**Run only Renode Python tests:**
```bash
python scripts/run_unit_tests.py -r
```

**Additional options:**
```bash
python scripts/run_unit_tests.py -v          # Verbose output
python scripts/run_unit_tests.py -h          # Show all options
```

### Running the PIO Benchmark

```bash
python3 benchmarks/run_benchmarks.py                     # All scenarios, host time / virtual time
python3 benchmarks/run_benchmarks.py bus -b /other/tree  # Compare with another built tree
```

Scenarios and models are defined in `benchmarks/run_benchmarks.py`, `benchmarks/scenario.py` runs inside Renode. Don't run anything else at the same time.

See [docs/i2c_unit_testing.md](docs/i2c_unit_testing.md) for detailed documentation on I2C unit testing.

### Using the Simulation

```bash
# Run with specific firmware
renode --console run_firmware.resc

# The same with temporary files in tmp/renode instead of /tmp, which a long or killed run can fill.
# Use it for every renode started by hand, the scripts do it themselves
python3 scripts/renode_temp.py renode --console run_firmware.resc

# Inside Renode console:
(monitor) $global.FIRMWARE=@your_firmware.elf
(monitor) include @run_firmware.resc

# Or for Raspberry Pico specifically:
(monitor) path add @/path/to/Renode_RP2040
(monitor) include @boards/initialize_raspberry_pico.resc
(monitor) loadFirmware @your_firmware.elf
(monitor) showAnalyzer sysbus.uart0
(monitor) start
```

## Code Style Guidelines

### C# Peripherals

1. **File Header**: All files must include the standard MIT license header:
```csharp
/**
 * filename.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */
```

2. **Namespace**: Use `Antmicro.Renode.Peripherals` namespace
3. **Base Classes**: Inherit from `RP2040PeripheralBase` for RP2040-specific peripherals
4. **Register Access**: Implement XOR/SET/CLEAR aliases using `ConnectionRegion` attributes. List write-one-to-clear bits in `WriteOneToClearMask`: the XOR and CLEAR aliases clear them, SET does not (measured on RP2350, `tests/hardware/clocks_questions`). The DMA is different: an alias writes the whole register back, so SET clears all set flags of `INTR` and CLEAR keeps the named one (`tests/hardware/dma_questions`)
5. **Interface Implementation**: Implement `IRP2040Peripheral` for standard RP2040 register behavior

### RESC Scripts (Renode Commands)

- Use `$ORIGIN` for relative paths within scripts
- Set default values with `?=` operator: `$variable?="default"`
- Use `$global.` prefix for global variables that should persist

### REPL Files (Platform Description)

- Reference other files with `using "path/to/file.repl"`
- Register peripherals at specific bus addresses using `@ sysbus 0xADDRESS`
- Connect IRQs with `->` syntax: `IRQ -> nvic0@IRQ_NUMBER`

## Testing Instructions

### Test Structure

Tests use **Robot Framework** with custom Renode keywords:

```robot
*** Settings ***
Suite Setup     Setup
Suite Teardown  Teardown
Test Timeout    270 seconds

*** Test Cases ***
Run successfully 'example' example
    Execute Command             include @${CURDIR}/example.resc
    Create LED Tester           sysbus.gpio.led
    Assert LED Is Blinking      testDuration=2  onDuration=0.25  tolerance=0.05
```

### Creating New Tests

1. Create a `.resc` script in `tests/testcases/<category>/<testname>/`
2. Create a `.robot` file with the same base name
3. Add the test to `tests/tests.yaml` (RP2040) or `tests/tests_rp2350.yaml` (RP2350) and to the table in `docs/tests.md`
4. If using pico-examples, add patches to `tests/pico_examples_patches/`

### CI

Linux jobs run in the image of `ci/Dockerfile`, which has Renode, .NET, Python packages and built pico-examples. Its tag is a hash of the files in `ci/image_tag.sh`, a change of any of them builds a new image. Details in `docs/ci.md`.

### Test Resources

- `tests/common.resource` - Shared keywords
- `tests/prepare.resc`, `tests/prepare_rp2350.resc` - Test initialization of a chip, both include `tests/prepare_common.resc`. Set `$platform_file` before to use a board of the test, don't load the bootrom or the firmware yourself
- `tests/testers/load_testers.resc` - LED tester and other utilities

## Key Architecture Details

### PIO Simulation

The PIO is written in C#. `ManagedPioEngine` (`rp_managed_pio.cs`, `RP2040ManagedPio` and `RP2350ManagedPio` only select the version) simulates the state machines behind `IPioEngine`, `PioBlock` (`pio_block.cs`) does the rest: time, DMA, interrupts, the other blocks. `tests/unit/pio/pio_connected_traces.txt` stores pin changes of random programs, a deliberate change of the timing needs new ones.

- **Synchronization**: PIO has no thread. A block is executed up to the current time on accesses to its registers and to the DMA, on changes of pins it reads and at the end of every quantum. Blocks that read pins or flags of each other run in turns (`RpPioPins.RunInTurns`), checked against a quantum of one cycle by `tests/unit/pio/pio_connected.robot` and `pio_rp2350.robot`. Flags for a neighbour carry the cycle in which they become visible
- **Pin interface**: `PioBlock` talks to the pins through `IPioPins`/`IPioBlock` (`pio_interfaces.cs`), implemented by `RpPioPins`. `IPioPins.Driven` reports pin changes with the system clock cycle, use it in devices that need exact times

### Peripheral Implementation Pattern

```csharp
public class RP2040XXX : RP2040PeripheralBase, IRP2040Peripheral
{
    public RP2040XXX(IMachine machine, ulong address) : base(machine, address)
    {
        registers = CreateRegisters();
        // Register XOR/SET/CLEAR aliases are handled by base class
    }

    private DoubleWordRegisterCollection CreateRegisters()
    {
        var registersMap = new Dictionary<long, DoubleWordRegister>();
        // Define registers here
        return new DoubleWordRegisterCollection(this, registersMap);
    }

    public override void Reset()
    {
        base.Reset();
        // Custom reset logic
    }
}
```

### SIO

- `RpSioBase` (`emulation/peripherals/sio/rp_sio_base.cs`) holds what both chips share: CPUID, GPIO, inter-core FIFOs (depth 8 on RP2040, 4 on RP2350), spinlocks and stored OUT/OE values. `RP2040SIO` adds per-core dividers and the 6-pin QSPI HI bank; `RP2350SIO` adds doorbells, per-core `PERI_NONSEC` (inert: interpolators/TMDS are not modelled) and erratum E2 (writes to `0x180-0x1fc` release the spinlock `0x80` below).
- SIO is a plain double-word peripheral: hardware has no XOR/SET/CLEAR aliases, and 8/16-bit writes replicate the value on all byte lanes (narrow reads return only the addressed lanes). RP2040 FIFO interrupts 15/16 reach both cores.
- FIFO_ST `WOF`/`ROE`: on RP2350 a write of any value clears both, measured with `tests/hardware/sio_questions`. RP2040 is not measured and stays write-one-to-clear as in its register table (the datasheet text says "writing any value").
- Unsettled by the datasheets, kept as documented assumptions of RP2040: a calculation with divisor 0 leaves QUOTIENT and REMAINDER unchanged, and `0x80000000 / -1` gives quotient `0x80000000`, remainder 0 (via 64-bit division in `sio_base.cs`). Every operand write starts a calculation, so "unchanged" means the result of the last operand write with a non-zero divisor: after 1000003/1000, writing dividend 10 and then divisor 0 gives quotient 0, remainder 10 (10/1000).
- Still not modelled: RP2350 interpolators, TMDS, RISC-V MTIME/soft IRQ, Secure/Non-secure banking, and GPIO32-47 behind `GPIO_HI_*`. Bits 24-31 of `GPIO_HI_*` are the pins of `gpio_qspi` (USB DP/DM, SCLK, SS, SD0-SD3): `GPIO_HI_IN` reads them after IE and INOVER, 0xc8000000 after reset, and `sysbus.sio BootselPressed true` pulls the pad of SS low like the button of the board (0xc0000000), weaker than an output and kept over a reset. HI_OUT and HI_OE drive QSPI pins with the SIO function. Divider calculation is immediate, not the datasheet's 8-cycle timing.
- `RpGpioBase` keeps the last level written by the selected function (`peripheralLevel`), also while the output is off, and applies OUTOVER, OEOVER and pad OD to it. A peripheral must not read its own output back from the pin, OUTOVER may change it. All pin state is guarded by `lock (State)`; function change callbacks run without it, because SIO takes its own lock first.

### Board Editor

The editor depends on the models, never the other way round. `emulation/`, `cores/`, `boards/`, `run_firmware.resc` and the tests have to work without the folder `visualization/`; `test_server.py` checks that they do not mention it.

- A model shows its state with events and read-only members that describe the device (`StateChanged`, `GetFramebuffer()`), not a picture of it. What is specific to the page (names of messages, polling, how long a segment must be driven to look lit) belongs to `bridge.py`.
- A model never uses the time of the host, for example to skip changes that are too fast to be seen. It would lose events and make results depend on the speed of the computer.
- A new device in the editor is one entry in `visualization/bench/models.js`, and one in `FACES` of `bridge.py` if it has a display.
- Tests: `python3 -m unittest discover -s visualization/bench`, `node --test visualization/bench/test_import.js`

### Emulation Accuracy

Renode uses optimizations that execute large numbers of instructions at once per core. This can cause accuracy issues for timing-sensitive scenarios. To improve accuracy:

```renode
emulation SetGlobalQuantum "0.000001"
```

## Security Considerations

1. **ELF Loading**: Simulation loads untrusted ELF files - ensure source is trusted
2. **Network**: `visualization/bench/server.py` is a local web server. It listens on the loopback interface only and checks Host and Origin, keep it so: it can run Renode scripts

### RP2350

- Peripherals shared with RP2040 use an abstract `Rp*Base` with `RP2040*`/`RP2350*` concrete classes (e.g. `RpGpioBase`, `RpTimerBase`, `RpXoscBase`, `RpPadsBase`). There are no aliases of old class names or chip-selecting `.repl` parameters for these splits.
- GPIO function tables in `rp_gpio_function.cs` are generated from pico-sdk headers by `generate_gpio_functions.py`, do not edit them by hand.
- Renode raises NOCP UsageFault for unknown coprocessors. `RP2350Coprocessors` scans memories on start and emulates RCP (p7), GPIO (p0) and DCP (p4, p5) instructions with address hooks; pre-opcode hooks can't skip instructions. `loadFirmware` reports the parts of an `.elf` that the startup copies to RAM (`AddCopiedCode`), so `__not_in_flash_func` code is hooked too. `Load` of a snapshot loses the hooks, they are added again at the next start of the machine.
- Both cores start in the bootrom (`loadFirmware` sets `VectorTableOffset 0` on both). Core 0 boots the flash image, which needs an IMAGE_DEF: load it with `loadFirmware` (.elf or .bin at `0x10000000`, flash erased to `0xff` first), because `sysbus LoadELF` damages the last block. A watchdog reboot goes through the bootrom again: a vector in SRAM/flash, an image in SRAM (`RAM_IMAGE`) or a POWMAN `BOOT0` vector starts, and the reboot reason is reported in POWMAN `CHIP_RESET` from POWMAN `WDSEL`. Blank flash or a pressed BOOTSEL (`sysbus.sio BootselPressed true`) ends in the USB code of the bootrom. `bootFromFlash true` after it (`$boot_from_flash=true` before `tests/prepare_rp2350.resc`) starts core 0 from the vector table in flash. Boot RAM is not initialised then, so boot info and the flash functions of the bootrom do not work. Core 1 waits in the bootrom until RCP salt is reported initialised (`mrc p7, #1, APSR_nzcv` returns RCP boolean true, N and C set), then follows the SDK FIFO launch sequence.
- The bootrom is stepping A4 (`bootroms/rp2350`, version byte 4 at `0x13`). Since A3 it checks its SAU, IDAU and MPU setup on both cores before anything else, so the cores are `RP2350CortexM` (IDAU of datasheet Table 943, configured again after every reset) with `RP2350NVIC` (reserved bits of `MPU_RNR`, `MPU_RLAR` and `SAU_RBAR` read as zeros, `MPU_RBAR_An`/`MPU_RLAR_An` select the region by `MPU_RNR`). With plain `CortexM`/`NVIC` core 1 spins in the bootrom forever. A failed check is logged as `rcp_panic at 0x...` and execution continues, hardware would stop. Only explicit panics are found: comparisons made by RCP instructions (canaries, `rcp_iequal`, step counters) always pass, so a wrong value there is silent.
- `bootrom0` of both chips is `RpBootrom`. Cores can still write to it, but every reset restores the image that `loadBootrom` has loaded. The RP2350 bootrom writes through a null pointer in BOOTSEL and relies on ROM ignoring it.
- Peripherals shared between chips take `IRPClocks` (implemented by `RP2040Clocks` and `RP2350Clocks`) instead of a concrete clocks class. RP2350 watchdog is `RP2350Watchdog` with `ticks: ticks` (`RP2350Ticks`, no TICK register, no RP2040-E1 doubling).
- Examples are built by `scripts/build_pico_examples.sh pico2` into `tests/pico-examples/build_pico2`, tests live in `tests/testcases/rp2350`, include `tests/prepare_rp2350.resc` and are listed in `tests/tests_rp2350.yaml`.

## Common Issues

1. **IronPython errors with .NET version**: Use Renode 1.17.1 `linux-portable.tar.gz` on Linux
2. **PIO sync issues**: Manual reevaluation may be needed - look at SPI/PIO interworking examples

## Development Workflow

Expected behaviour is checked on real hardware whenever possible. Every plan lists its open questions, measures them in step 1 with a program in `tests/hardware/` and marks each fact as measured, datasheet or assumption: see `.claude/skills/hardware-measurements/SKILL.md`.

1. Modify C# peripherals in `emulation/peripherals/`
2. Build with `dotnet build emulation/Peripherals.csproj` (optional for testing)
3. Add tests in `tests/testcases/`
4. Run `./scripts/run_tests.sh` to verify
5. Update `docs/peripherals/README.md` (and the short table in README.md) if needed. Details of one model go to its own page in `docs/peripherals/`

## License

MIT License - Copyright (c) 2024 Mateusz Stadnik
