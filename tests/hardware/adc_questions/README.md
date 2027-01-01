# adc_questions

Measures ADC behaviour that the datasheets do not settle: `READY`, `DIV` below 96 and with a fraction,
`EN` and `START_MANY` cleared in a conversion, `AINSEL` with `RROBIN`, thresholds, DMA requests, and the
aliases of `FCS` and `FIFO`.

RP2350 was measured on two Pico Plus 2 boards (`CPUID` 0x411fd210, RP2350B), several times on each,
each time after a rescue reset. Flags and levels were the same, times differed by less than 1 cycle
of `clk_adc`. RP2040 is not measured.

Times are in cycles of `clk_adc`. An access to a register of the ADC takes 6-8 of them itself, so the
absolute times are not more exact than that. Periods are averages of 64 samples.

| Question | RP2350 |
|---|---|
| After a reset | `CS` 0, `FCS` 0x100, `INTR` 1, because `THRESH` is 0 |
| `START_ONCE` | reads 0 also during the conversion |
| One conversion | `RESULT`, the FIFO and the next `AINSEL` change together after about 96, `READY` is seen about 5 later |
| `START_ONCE` with `DIV` set | starts at once, the divider is ignored |
| `DIV.INT` = 0 | a sample every 96, also with `FRAC` != 0 |
| `DIV.INT` != 0 | the divider ticks every 1 + `INT` + `FRAC`/256. A tick starts a conversion if the previous one started at least 97 cycles before. `DIV` 1: 98, 50: 102, 50.5: 103, 94: 190, 95: 192, 96: 97, 200.5: 201.5 |
| Start of the divider | it runs from the write to `DIV`, also with `START_MANY` = 0 and `EN` = 0. `START_MANY` waits for the next tick |
| Write to `DIV` while running | restarts the divider, and a conversion starts at once |
| `START_MANY`, between conversions | `READY` = 1 |
| `EN` = 0 in a conversion | `READY` = 0, the conversion is lost, `START_MANY` stays and works again after `EN` = 1 |
| `START_ONCE` with `EN` = 0 | ignored, also after `EN` = 1 |
| `EN` and `START_ONCE` in one write, `EN` was 0 | the start is lost, `READY` = 1 without a sample |
| `START_ONCE` in a conversion | ignored |
| `START_MANY` = 0 in a conversion | the conversion ends normally and its sample goes to the FIFO |
| `AINSEL` changed in a conversion | no effect on its result, the input is sampled at the start |
| `RROBIN` | the next set bit above `AINSEL`, with wrap-around, also after `START_ONCE` |
| `AINSEL` and `RROBIN`, all bits set | read back 0xf and 0x1ff |
| `AINSEL` 9-15 (no input) | `RESULT` is 3-6, like a grounded input |
| Temperature input with `TS_EN` = 0 | a floating value (0x234-0x25d), not 0 |
| `THRESH` = 0 | `INTR` = 1 also with an empty FIFO |
| `THRESH` = 9 | `INTR` = 0 with a full FIFO |
| Interrupt | 35. `INTF` raises it with `INTE` = 0 |
| Read of the empty FIFO | sets `UNDER` and returns an old sample, in this test the oldest of the last 8 |
| `FCS.EN` = 0 | the samples stay in the FIFO and can be read |
| `SHIFT` | works when a sample is written to the FIFO, not when it is read |
| Write to `FIFO`, also through an alias | does nothing |
| Read of `FIFO` at +0x2000 | does **not** take the sample |
| 8-bit read of `FIFO` + 1 | bits 15:8, takes the sample |
| `UNDER` and the aliases of `FCS` | XOR and CLEAR clear it when they name it, SET never does |
| 8-bit write of 5 to `FCS` + 3 | the value is copied to all byte lanes: `EN` = 1, `ERR` = 1, `UNDER` cleared |
| DMA, `THRESH` = 1-4 | the DMA takes every sample at once. **`THRESH` does not delay the request**, 3 samples are moved with `THRESH` = 4 |
| DMA, samples that wait before the channel starts | are moved |
| DMA, `FCS.EN` = 0 | waiting samples are moved |
| DMA, `THRESH` = 0 | requests also with an empty FIFO, the DMA reads old samples and `UNDER` is set |

The inputs are not driven and no wires are needed. `clk_sys` and `clk_adc` run from XOSC, `clk_adc` is
divided by 15 (3 on RP2040) to make it slow against the program.

## On a board without a debugger

The results are printed every 3 s on USB and UART0, times in cycles of `clk_sys`.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/adc_questions -DPICO_BOARD=pico    # or pico2
cmake --build /tmp/adc_questions                      # adc_questions.uf2
```

## From SRAM with a debugger

It does not touch the flash. One file runs on both chips.

```bash
arm-none-eabi-gcc -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding -nostdlib -T ram.ld \
    main_ram.c adc_questions.c -lgcc -o ram.elf
./measure.sh "$PWD/ram.elf" > result.txt    # RP2350 with a CMSIS-DAP probe
python3 decode.py result.txt
```
