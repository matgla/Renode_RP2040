# pio_questions

Measures after how many cycles of the system clock a PIO program sees a pin that it has set itself. A `SET PINS` is executed
in cycle 0 and `IN PINS` in cycle 1 to 8, with the input synchronizer and with the synchronizer bypassed. GPIO25 is driven,
nothing else than the LED should be connected to it.

Bit n of a result is the level read in cycle n + 1.

| Measured | rise | fall | RP2350 | RP2040 |
|---|---|---|---|---|
| Synchronizer enabled | 0xf8 | 0x07 | visible from cycle 4 | visible from cycle 4 |
| Synchronizer bypassed | 0xfe | 0x01 | visible from cycle 2 | visible from cycle 2 |

RP2350: two Pimoroni Pico Plus 2 (CPUID 0x411fd210), run 5 times from SRAM on each, all with the same result. The chip was just
reset, so `clk_sys` came from the ring oscillator.

RP2040: Pico H, measured by OyasanBa2 with another program, that also checked other instructions
([pull request 38](https://github.com/matgla/Renode_RP2040/pull/38#issuecomment-8232612175)). `MOV` from `PINS` and `WAIT PIN` are the
same as `IN PINS`. `JMP PIN` and `WAIT GPIO` see the pin one cycle earlier: from cycle 3, or 1 with the synchronizer bypassed. It does
not matter which instruction changes the pin. This program measures only `IN PINS`, so the difference is not checked on RP2350.

Both PIO models give these values, checked by `tests/unit/pio/pio_input_latency.robot`.

## On a board without a debugger

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/pio_questions -DPICO_BOARD=pico2    # or pico
cmake --build /tmp/pio_questions                       # pio_questions.uf2
```

## From SRAM with a debugger

It does not touch the flash. One file runs on both chips.

```bash
arm-none-eabi-gcc -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding -nostdlib -T ram.ld \
    main_ram.c pio_questions.c -o ram.elf
```

Reset and halt the chip, load `ram.elf`, set PC to `0x20010000` and resume. `ram_results` at `0x20020000` holds
`struct pio_results`, its `done` is `0x600dd00d` at the end.
