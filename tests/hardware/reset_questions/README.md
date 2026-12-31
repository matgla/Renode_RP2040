# reset_questions

Measures what a reboot by the watchdog leaves in the registers of RP2350, for each level of
POWMAN `WDSEL`. Two Pico Plus 2 boards gave the same values:

| POWMAN `WDSEL` | none | `RESET_PSM` | `RESET_SWCORE` | `RESET_POWMAN` | `RESET_POWMAN_ASYNC` |
|---|---|---|---|---|---|
| `CHIP_RESET` `HAD_*` | unchanged | bit 28 | bit 24 | bit 23 | bit 22 |
| `CHIP_RESET` `DOUBLE_TAP` | kept | kept | kept | kept | kept |
| POWMAN `WDSEL` | kept | kept | kept | 0 | 0 |
| POWMAN `SCRATCH`, `BOOT` | kept | kept | kept | 0 | 0 |
| `REASON`, watchdog `SCRATCH` | kept | 0 | 0 | 0 | 0 |
| PSM `WDSEL` | kept | 0 | 0 | 0 | 0 |
| SRAM | kept | kept | kept | lost | lost |

- The datasheet says that POWMAN `SCRATCH` and `BOOT` survive the POWMAN levels. They do not.
- A level has no effect when PSM `WDSEL` selects only stages after CLOCKS (`0x01ffffc0`): the
  result is the one of "none".
- `BOOTDIS.NEXT` stays set after a reboot without a level, and the vector in the watchdog scratch
  registers boots.
- The watchdog needs its tick (TICKS `WATCHDOG`) also for `TRIGGER`. Without it the selected
  stages stay in reset: PSM `DONE` reads `0x007fffff` when only the processors are selected. With
  the stages of the SDK the debugger can not attach until a rescue reset.

## Running

It needs a CMSIS-DAP probe and OpenOCD with RP2350 support. The flash is not changed.

```bash
arm-none-eabi-gcc -mcpu=cortex-m33 -mthumb -O2 -ffreestanding -nostdlib -Wl,-e,entry -T ram.ld \
    main_ram.c -o ram.elf
./measure.sh "$PWD/ram.elf"
```

`struct results` in `main_ram.c` is stored by a program started by the watchdog vector, so it is
filled (`done` is `0x600dd00d`) only when the watchdog scratch registers survived. The other
registers are read by the debugger after the bootrom has run.
