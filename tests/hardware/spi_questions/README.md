# spi_questions

Measures SPI behaviour that the datasheets do not settle: the gaps between frames, the receive
timeout, `SSE` cleared in a frame, `CPSR` = 0, idle levels, narrow writes and aliases of `DR`,
the slave mode, and the TI and Microwire frame formats (Q6-Q10 of the generalization plan).

RP2350 was measured on a Pico Plus 2 (`CPUID` 0x411fd210), twice, each time after a rescue
reset. The registers were the same, the measured times differed by at most 2 cycles. The final
Q6-Q10 run was repeated on both boards twice (`run1_a` through `run4_b`); all four runs completed
and restored the board firmware, and the scalar format results were identical. Polling traces can
differ by a sample, so their edge sequence and scalar results are used for expectations. RP2040 is
not measured.

`n` is the number of bits of a frame, times are in periods of SCK.

| Question | RP2350 |
|---|---|
| One frame, all modes | `n` + 1 from CSn low to CSn high and `BSY` = 0. The first edge of SCK is at 1 with `SPH` = 0 and at 0.5 with `SPH` = 1 |
| Frames back to back, `SPH` = 0 | one every `n` + 1.5, CSn is high for 0.5 between them |
| Frames back to back, `SPH` = 1 | one every `n`, CSn stays low |
| Received word | in the FIFO when its last bit is captured, not at the end of the frame |
| TX | the first bit comes 0.5 after CSn low, low after the last bit |
| Output enable of TX, master | only from CSn low to the end of `BSY`. It stays on between frames back to back |
| Idle | CSn high, SCK = `SPO`, also with `SSE` = 0 |
| `SSE` = 0, a word in the TX FIFO | `BSY` = 1, the frame starts with `SSE` = 1 |
| `SSE` cleared in a frame | the frame is lost at once, the other words stay in the FIFOs and are sent after `SSE` = 1 |
| `CPSR` = 0 | divides by 256 |
| `CPSR`, bit 0 | reads 0 |
| `RTRIS` | 32 after the end of `BSY` when the RX FIFO is not empty |
| Read of `DR` | does not restart the timeout and does not clear `RTRIS` while a word is left. The read that empties the FIFO does both |
| `ICR` = 2 with a word in the FIFO | clears `RTRIS`, it is set again after 32 |
| 8-bit write to `DR` or `DR` + 1 | the value is replicated, one word is written |
| 8-bit read of `DR` + 1 | bits 15:8, takes the word |
| Aliases of `DR` | a read, and a write through SET, XOR or CLEAR, take one word from the RX FIFO |
| Aliases of `ICR` | SET and XOR clear the named bit, CLEAR does nothing (`ICR` reads 0) |
| Slave, `SPH` = 0, CSn held low | only the first frame is received and sent. CSn has to go high between frames |
| Slave, `SPH` = 1, CSn held low | all frames |
| Slave, empty TX FIFO | sends zeros |
| Slave, CSn high in the middle of a frame | the frame is lost, the next one is right |
| Slave, CSn low without a clock | takes a word from the TX FIFO at once. The word is lost when CSn goes high, also in the middle of a frame |
| Slave, output enable of TX | only while CSn is low and `SOD` = 0 |
| Q6, TI master | Idle SCK/FSS/TX = 0, TX released; FSS high for one SCK period, then data with TX changed on rising edges and RX sampled on falling edges. SPO/SPH do not affect TI. |
| Q6, TI back-to-back | The next FSS pulse overlaps the previous LSB; 8-bit frames start every 8 periods. A single 8-bit frame ends after about 9.5 periods. |
| Q6, TI, last bit | TX keeps it after the falling edge that samples it: until the next rising edge, or to the end of the last frame. There TX is released and its level stays. |
| Q7, TI slave | Received `0xa5`, sent `0x96`; an empty TX FIFO sends zeros. |
| Q7, TI slave, last bit | With a next frame TX keeps it until the next rising edge. Without one TX is 0 half a period after the falling edge, still enabled, and released one period later. |
| Q8, Microwire master | 8 control bits, one wait clock, then DSS + 1 data bits. RX forced high gives `0xff` (8 bits) or `0xffff` (16 bits). A single 8+8-bit frame ends after about 18 periods; back-to-back control follows directly after data. |
| Q9, Microwire slave | Received control `0xa5`; after the wait clock sent TX `0x96`. TX is released during control/wait. |
| Q8, output enable of TX | The master releases TX on the rising edge of the wait clock, 9 periods after FSS low. |
| Q10, FRF = 3 | Reserved and undefined, not measured. The model keeps Motorola with a warning as its documented default. |

SPI0 is on GPIO16-19. The pads are isolated and their outputs disabled, so nothing outside of the
chip is driven and no wires are needed. The levels are read from `GPIOx_STATUS`, the inputs of the
slave are set with `INOVER`. Edges are found by polling, their time is known to about 0.1 period.
RP2040 has no isolation, only the outputs are disabled there.

## On a board without a debugger

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/spi_questions -DPICO_BOARD=pico    # or pico2
cmake --build /tmp/spi_questions                      # spi_questions.uf2
```

## From SRAM with a debugger

It does not touch the flash. One file runs on both chips.

```bash
arm-none-eabi-gcc -mcpu=cortex-m0plus -mthumb -O2 -ffreestanding -nostdlib -T ram.ld \
    main_ram.c spi_questions.c -lgcc -o ram.elf
./measure.sh "$PWD/ram.elf" > result.txt    # RP2350 with a CMSIS-DAP probe
python3 decode.py result.txt
```
