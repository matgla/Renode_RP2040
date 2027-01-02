# dma_bus_questions

Measures what the datasheets leave open about the transfers of the DMA: clocks per word, the order with `HIGH_PRIORITY`, `FIFO_LEVELS` and bus
errors. No wires are needed. The DMA itself takes the times, a channel copies the counter of a PWM slice. The processor sleeps meanwhile.

Measured on a Pico H and a Pico 2 H by OyasanBa2, from SRAM, `clk_sys` 12 MHz. Three rounds gave the same values on both boards.

| Question | RP2040 | RP2350 |
|---|---|---|
| Clocks per word, SRAM, ROM, PIO and DMA registers (`speed_*`) | 1 | 1 |
| From SRAM to SRAM two banks further (`speed_ram_to_second_bank`) | 1.5 | 1 |
| Read and write in the same bank (`speed_scratch_to_scratch`) | 2 | 2 |
| Read from PWM, UART, TIMER, IO_BANK0 | 3 | 3 |
| Write to PWM, from PWM to PWM | 4, 7 | 4, 7 |
| Order with `HIGH_PRIORITY` (`order_*`) | As in the datasheet: one word of every channel with `HIGH_PRIORITY`, then one of a single other channel | The same, but that other one is left out if the last channel with `HIGH_PRIORITY` is channel 0 or directly follows another one |
| Registers after a read error at word n (`read_sram_end_*`) | Addresses and count of word n | The same |
| Registers after a write error at word n (`write_sram_end_*`) | Two words further | One word further |
| Words before the error (`words_before_*`) | All are written | All are written |
| Start while an error flag is set (`start_*`) | `BUSY` is 1, nothing moves until the flag is cleared | The same |
| SIO, PPB and unused addresses (`read_*`, `write_*`) | Bus error | Bus error |
| Write to the ROM, access to SPI0 held in reset | No error | No error |

With `HIGH_PRIORITY` in channels 1 and 2 of RP2350 the other channels wait until both have finished, with channels 0 and 2 they go on. The rule
explains all 80 rows `order_*`, it is not in the datasheet. Measured with four channels without requests, not with more.

The model gives the same order, errors and the clocks of AHB and APB. Not simulated: waiting for the same bank of the SRAM, `FIFO_LEVELS`
(always 0) and the bus error of POWMAN. The rows `order_*`, `share_*` and `levels_*` can't be compared with the simulator, because it moves many
words at the same virtual time. `DmaBusTests.cs` compares the order.

## On a board

The program runs from SRAM. The results are printed on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/dma_bus_questions -DPICO_BOARD=pico2    # or pico
cmake --build /tmp/dma_bus_questions                       # dma_bus_questions.uf2
```

Hold BOOTSEL, connect the board and copy `dma_bus_questions.uf2` to it.
