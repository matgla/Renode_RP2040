# System blocks

Small blocks that identify the chip and configure the system. The models are in `emulation/peripherals/system`.

| Block | RP2040 | RP2350 | Name |
| :--- | :--- | :--- | :--- |
| SYSINFO | `0x40000000` | `0x40000000` | `sysbus.sysinfo` |
| SYSCFG | `0x40004000` | `0x40008000` | `sysbus.syscfg` |
| BUSCTRL | `0x40030000` | `0x40068000` | `sysbus.busctrl` |
| TBMAN | `0x4006c000` | `0x40160000` | `sysbus.tbman` |
| VREG_AND_CHIP_RESET | `0x40064000` | in [POWMAN](powman.md) | `sysbus.vreg` |

## Identification

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `CHIP_ID` | `0x20002927`, B2 | `0x30004927`, A4 as the bootrom |
| `PACKAGE_SEL` | — | 1, RP2350A |
| `PLATFORM` of SYSINFO | 2 | 0 |
| `GITREF` | `0xe0c912e8` | `0x5a09d5a2` |
| `PLATFORM` of TBMAN | 1 | 1 |

`rp2040_chip_version()` and `rp2350_chip_version()` of the SDK work. The values of SYSINFO are parameters in the `.repl` file, so a board can have another chip:

```
sysinfo:
    chipId: 0x20004927
    packageSel: 0
```

It changes only the identification, not the number of pins.

## What works

- `PROC_CONFIG` of SYSCFG shows a halted core: `cpu1 IsHalted true` is the same as a halt by a debugger. A core in reset by the [PSM](watchdog.md) or sleeping is not halted
- NMI masks of RP2040, see [Interrupts](interrupts.md#nmi)
- `BUS_PRIORITY` is stored, `BUS_PRIORITY_ACK` is always 1
- [Performance counters](#performance-counters) of BUSCTRL
- `CHIP_RESET` of RP2040:

| Reset | `CHIP_RESET` | `VREG`, `BOD` |
| :--- | :--- | :--- |
| Start of the simulation, `machine Reset` | `HAD_POR` | reset |
| `sysbus.vreg PressRun`, the RUN pin | `HAD_RUN` | reset |
| `sysbus.vreg RescueReset`, a debugger | `HAD_PSM_RESTART` and `PSM_RESTART_FLAG` | reset |
| Watchdog | not changed | reset |

- `VREG` keeps the voltage of `vreg_set_voltage()`, `ROK` is 1 while the regulator is enabled
- [RESETS](resets.md) resets BUSCTRL and SYSCFG. In reset they read their reset values and lose writes. SYSINFO and TBMAN have nothing to reset

## Performance counters

Four counters count accesses of the cores and of the DMA to one port each: ROM, XIP, every bank of SRAM, APB, the fast peripherals and, on RP2350, SIO. They stop at `0xffffff`, a write clears them. RP2350 has also the stalls of the APB, 2 cycles for a read and 3 for a write.

By default only the DMA is counted. Accesses of the cores need a hook of Renode, which makes the cores much slower: a loop with one load in four instructions took 8 times longer. Firmware that selects an event without it gets a warning in the log, `pico_rand` on RP2040 does that, too.

To count the accesses of the cores, set `$count_core_accesses` before the script of the board:

```
$count_core_accesses=true
$global.FIRMWARE=@my_firmware.elf
include @run_firmware.resc
```

It works with every script in `boards/`. In a running simulation use the property:

```
sysbus.busctrl CountCoreAccesses true
```

The hook is set only while an event is selected and, on RP2350, `PERFCTR_EN` is 1. Until then the cores run at full speed. It is the one of `cpu0 EnableProfiling` and of other commands that trace memory accesses, only one of them works at a time.

## Limitations

**Do not work**

- Input synchronisers, `DBGFORCE`, `AUXCTRL`, bus priority, voltage and brownout are only stored
- Contested accesses, and stalls other than those of the APB, count 0: there is no contention in the model

**Differ from the hardware**

- Accesses of the cores are counted only on request, see above
- Fetched instructions are not counted. On the chip they are, one access for each word, so the counters of the bank with the program are higher there
- A memory selected in `MEMPOWERDOWN` still works, a warning is logged. On the chip it reads 0 until it is powered up again, and keeps its contents
- The DMA may count transfers up to 1024 clock cycles ahead of the program

## Hardware accuracy

Measured on two RP2350B with [`tests/hardware/sysblocks_questions`](../../tests/hardware/sysblocks_questions/README.md). They are of stepping A2, `CHIP_ID` of A4 has the revision from the datasheet and the other fields as measured.

RP2040 was not measured. Its registers are assumed to follow the same rules. `CHIP_ID` is from the SDK and the datasheet. `PLATFORM` and `GITREF` are from [rp2040js](https://github.com/wokwi/rp2040js), which read them from a chip, the register table has 0 for `PLATFORM`. The reasons in `CHIP_RESET` follow the datasheet, `machine Reset` as power-on is a decision of the model.

## Tests

- `tests/unit/system` on both chips
- `tests/hardware/sysblocks_questions`
