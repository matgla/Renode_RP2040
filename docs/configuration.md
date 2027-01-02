# Configuration

## Variables of run_firmware.resc

Set them before `include @run_firmware.resc`:

| Variable | Default | Use |
| :--- | :--- | :--- |
| `$global.FIRMWARE` | none, required | ELF or BIN file to run |
| `$platform_file` | `boards/raspberry_pico.repl` | description of the board |
| `$bootrom_file` | `bootroms/rp2040/b2.elf` | bootrom of the chip |
| `$machine_name` | `rasbperry_pico` | name of the machine in the console |
| `$count_core_accesses` | `false` | `true`: the [performance counters](peripherals/system.md#performance-counters) count accesses of the cores, which makes the cores slower |

For RP2350 set `$platform_file` and `$bootrom_file`, see [Raspberry Pico 2](#raspberry-pico-2).

## Your own board

Describe the devices connected to the Pico in a `.repl` file, for example `my_board.repl` in the root of the repository:

```
using "boards/raspberry_pico.repl"

led1: Miscellaneous.LED @ gpio 0

gpio:
    0 -> led1@0
```

The [board editor](board_editor.md) can write this file for you.

Then set the file before the script is included:

```
$platform_file=@my_board.repl
$global.FIRMWARE=@my_firmware.elf
include @run_firmware.resc
```

More examples: [a clock with a 7-segment display](../boards/raspberry_clock.repl), [a button](../tests/testcases/button/raspberry_pico_with_button.repl), [I2C devices](../tests/testcases/i2c/bus_scan/raspberry_pico_with_i2c_devices.repl), [redirected SPI pins](../tests/testcases/pio/clocked_input/raspberry_pico_with_redirected_spi.repl).

In your own scripts include `boards/initialize_custom_board.resc` instead of `run_firmware.resc`. For RP2350 include `boards/initialize_custom_rp2350_board.resc`. They load the board and the bootrom, but no firmware: use `loadFirmware @my_firmware.elf` after them.

## Raspberry Pico 2

The firmware is started by the [bootrom](peripherals/boot.md), as on the chip:

```
path add @path/to/Renode_RP2040
include @boards/initialize_raspberry_pico2.resc
loadFirmware @my_firmware.elf
showAnalyzer sysbus.uart0
start
```

Or with `run_firmware.resc`:

```
$platform_file=@boards/raspberry_pico2.repl
$bootrom_file=@bootroms/rp2350/bootrom-combined.bin
$global.FIRMWARE=@my_firmware.elf
include @run_firmware.resc
start
```

Use `loadFirmware` and not `sysbus LoadELF`, which damages the block the bootrom looks for. The bootrom rejects firmware without an IMAGE_DEF. Enter `bootFromFlash true` after `loadFirmware` to start core 0 directly from the vector table in flash. Boot info and the flash functions of the bootrom do not work then.

## Peripherals without firmware

All peripherals behind [RESETS](peripherals/resets.md) are in reset after loading and after `machine Reset`, and can not be read or written. Firmware releases what it needs. In a script that accesses them without firmware release them first:

```
sysbus.resets ReleaseAll
```

## Accuracy

Renode executes many instructions of one core at once. If your firmware depends on exact timing between cores or devices, use a smaller quantum. The simulation gets slower:

```
emulation SetGlobalQuantum "0.000001"
```

## Many boards

Boards can be connected with the GPIOConnector of Renode, as in the [MSPC Board Simulation](https://github.com/matgla/mspc-south-bridge/).

## Building the peripherals

`scripts/build_peripherals.sh` finds Renode on `PATH`. To use another one:

```bash
RenodePath=/path/to/renode_1.17.1-portable ./scripts/build_peripherals.sh
```

While you work on the peripherals, include `cores/initialize_peripherals_source.resc` in place of `cores/initialize_peripherals.resc`. The C# files are compiled at each start then, without the DLL.
