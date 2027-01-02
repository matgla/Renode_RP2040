# PIO

The PIO is written in C# (`RP2040ManagedPio` and `RP2350ManagedPio`), it works without a native library. The blocks are named `sysbus.pio0`, `sysbus.pio1` and on RP2350 `sysbus.pio2`. The first seconds are 2-4 times slower, until
.NET optimizes the code, see [Benchmark](#benchmark).

## Compatibility

| | RP2040 | RP2350 |
| :--- | :--- | :--- |
| `sysbus.pio0` | `0x50200000`, interrupts 7 and 8 | `0x50200000`, interrupts 15 and 16 |
| `sysbus.pio1` | `0x50300000`, interrupts 9 and 10 | `0x50300000`, interrupts 17 and 18 |
| `sysbus.pio2` | not in the chip | `0x50400000`, interrupts 19 and 20 |
| DMA requests | 0-15 | 0-23 |
| Flags and state machines of the neighbours, `GPIOBASE`, RX FIFO as registers, new instructions | not in the chip | ✅ |

## How it works

Cycles in which no state machine executes anything are skipped, so a waiting PIO costs almost nothing.

Many PIO cycles are executed at one moment of the virtual time, at most one global quantum. A device that needs exact times has to use the cycle number
instead of the virtual time: every pin change is reported by the event `IPioPins.Driven` as (block, system clock cycle, output levels, output enables).

Every pin change that somebody reacts to is delivered one by one, this is the slowest part of fast signals. Changes of a pin without listeners are merged: only
the last level and the edge flags in `INTR` are updated after a batch of cycles. A listener is a connection in a `.repl` file, a hook on the GPIO, an enabled interrupt,
a subscriber of `IPioPins.Driven` or a program in the other PIO that reads pins. Everything that can't be ruled out counts as a listener, see `RpGpioBase.IsPinWatched`.

DMA transfers paced by a PIO are prepared before a batch of cycles: the model gets up to 256 words of every FIFO and moves them in the cycle in which the DMA would.
The last word of a transfer always goes through the DMA model, so interrupts and chaining are not affected. `sysbus.pio0 DmaStreams false` goes back to single transfers.

PIO blocks don't have threads of their own. A block is executed up to the current time before every access to its registers (with the exact time of the core),
before a change of a pin that its program reads and at the end of every quantum. A core sees the right state of the PIO also in the middle of a quantum, but changes
that nobody asked about (pins, interrupts, DMA requests) are delivered at the end of the quantum at the latest.
The PIO is also executed before every access to the registers of the DMA and before a start of its channels, so words are neither moved before the start of a channel
nor missing when a core checks the progress.

A block that reads pins or (on RP2350) flags of another block gets their changes in the right cycle, whatever the quantum is. Blocks that read something of each other are simulated in turns,
each of them up to the cycle in which the other may change something, so such programs are slower the more often they do anything.

`sysbus.pio0 StartTrace "file"` writes every change of the pin outputs with its system clock number.

## Limitations

**Do not work**

- RP2350: GPIO30-47, the model of the GPIO does not have them. `GPIOBASE` works for GPIO16-29
- RP2350: separation of blocks with a different security setting in `ACCESSCTRL`, they always reach their neighbours

**Differ from the hardware**

- RP2350: a word that arrives during the delay of an instruction while the OSR is empty is taken at once, not in the next cycle of the clock divider
- RP2040: when autopull refills the OSR after an `OUT` of more bits than the threshold, and if an instruction written to `SMx_INSTR` that stalls waits for the clock divider, was measured on RP2350 only. RP2040 keeps the behaviour of the datasheet
- A stalled state machine that gets its word right after `CLKDIV_RESTART` goes on one cycle of the clock divider earlier than RP2350 (`tests/hardware/pio_exec_questions`)
- A reset of a PIO by RESETS clears its instruction memory, RP2350 keeps it (`tests/hardware/pio_sticky_questions`)
- `OUT_STICKY` was measured on RP2350 only, RP2040 is assumed to be the same
- A core that reads pins driven by a PIO through `SIO` sees them as they were after the last execution of the block
- A device that measures the virtual time instead of using `IPioPins.Driven` sees many changes at the same time

## Tests

- `tests/unit/pio`
- `tests/testcases/pio` and `tests/testcases/rp2350/pio`
- `tests/hardware/pio_questions`, a program that measures the real chip, and `tests/hardware/pio_rp2350_questions` for the new functions of RP2350, `tests/hardware/pio_exec_questions` for stalled `EXEC` instructions, `tests/hardware/pio_sticky_questions` for `OUT_STICKY`

## Benchmark

`benchmarks/run_benchmarks.py` measures how many times slower than real time the PIO is simulated, lower is better. It needs built pico-examples and `Peripherals.dll`.

```bash
# All scenarios
python3 benchmarks/run_benchmarks.py

# Only the scenarios with these names, compared with another built tree
python3 benchmarks/run_benchmarks.py clock_30mhz bus -b /path/to/other/Renode_RP2040
```

Every scenario also checks that the pins (or UART) work, a broken model fails instead of being fast.

In CI a pull request is compared with `main` on the same machine, the table is in the summary of the workflow run. A slowdown over 20% is only a warning.
Results of `main` are collected with charts on the `benchmark-history` branch.
