# dma_questions

Measures what a write through the XOR, SET and CLEAR aliases does to the write-one-to-clear flags of
the DMA: `INTR`, `INTS0`, and `READ_ERROR` and `WRITE_ERROR` of a channel. The datasheets do not
settle it. Two Pico Plus 2 boards (RP2350) gave the same values, RP2040 is not measured:

| Write | `INTR`, `INTS0` | `READ_ERROR`, `WRITE_ERROR` |
|---|---|---|
| 0, or the register without the flag and `AHB_ERROR` | kept | kept |
| 1 to the flag | cleared | cleared |
| 1 to bit 31 (`AHB_ERROR`) | kept | cleared |
| SET, the flag | cleared | cleared |
| XOR or CLEAR, the flag | **kept** | cleared |
| XOR, SET or CLEAR, another bit | **cleared** | cleared |

An alias reads the register, changes the bits and writes everything back. The flags that are set are
written as 1 and cleared, a flag that the alias has changed to 0 stays. The error flags are always
cleared, because `AHB_ERROR` is written back as 1. XOSC, ROSC and PLL work differently, see
[clocks_questions](../clocks_questions/README.md).

## With a debugger

RP2350 with a CMSIS-DAP probe and OpenOCD. The program runs from SRAM, the flash is not changed.

```bash
./measure.sh
```

## On a board without a debugger

The program runs from SRAM. The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/dma_questions -DPICO_BOARD=pico2    # or pico
cmake --build /tmp/dma_questions                       # dma_questions.uf2
```

Hold BOOTSEL, connect the board and copy `dma_questions.uf2` to it.
