# sio_questions

Measures SIO behaviour that the datasheets do not settle:

- which writes to `FIFO_ST` clear `WOF` and `ROE`,
- the result of the RP2040 divider for a division by zero and for `0x80000000 / -1`.

| Question | RP2350 | RP2040 |
|---|---|---|
| `FIFO_ST` write | any value clears both flags, a read clears nothing (Pico Plus 2) | not measured |
| Divider | the chip has none | not measured |

## On a board without a debugger

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/sio_questions -DPICO_BOARD=pico    # or pico2
cmake --build /tmp/sio_questions                      # sio_questions.uf2
```

## From SRAM with a debugger

It does not touch the flash. One file runs on both chips.

```bash
arm-none-eabi-gcc -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding -nostdlib -T ram.ld \
    main_ram.c sio_questions.c -o ram.elf
```

Reset and halt the chip (on RP2350 with the rescue reset, a system reset keeps words in the
FIFOs), load `ram.elf`, set PC to `0x20010000` and resume. `ram_results` at `0x20020000`
holds `struct sio_results`, its `done` is `0x600dd00d` at the end.
