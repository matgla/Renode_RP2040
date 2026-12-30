# Configuration

## Variables of run_firmware.resc

Set them before `include @run_firmware.resc`:

| Variable | Default | Use |
| :--- | :--- | :--- |
| `$global.FIRMWARE` | none, required | ELF file to run |
| `$platform_file` | `boards/raspberry_pico.repl` | description of the board |
| `$machine_name` | `rasbperry_pico` | name of the machine in the console |
| `$visualization_file` | `visualization` | working directory of the [visualization](visualization.md) |

`run_firmware.resc` is for RP2040 boards only.

## Your own board

Describe the devices connected to the Pico in a `.repl` file, for example `my_board.repl` in the root of the repository:

```
using "boards/raspberry_pico.repl"

led1: Miscellaneous.LED @ gpio 0

gpio:
    0 -> led1@0
```

Then set the file before the script is included:

```
$platform_file=@my_board.repl
$global.FIRMWARE=@my_firmware.elf
include @run_firmware.resc
```

More examples: [a clock with a 7-segment display](../boards/raspberry_clock.repl), [a button](../tests/testcases/button/raspberry_pico_with_button.repl), [I2C devices](../tests/testcases/i2c/bus_scan/raspberry_pico_with_i2c_devices.repl), [redirected SPI pins](../tests/testcases/pio/clocked_input/raspberry_pico_with_redirected_spi.repl).

In your own scripts include `boards/initialize_custom_board.resc` instead of `run_firmware.resc`. It loads the board and the bootrom, but no firmware.

## Raspberry Pico 2

Core 0 of RP2350 starts from the vector table in flash, the bootrom does not start the firmware yet:

```
path add @path/to/Renode_RP2040
include @boards/initialize_raspberry_pico2.resc
sysbus LoadELF @my_firmware.elf
sysbus.cpu0 InitVectorTableOffset 0x10000000
sysbus.cpu0 VectorTableOffset 0x10000000
showAnalyzer sysbus.uart0
start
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
