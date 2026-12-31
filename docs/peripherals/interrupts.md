# Interrupts

Every core has its own `NVIC` of Renode, `sysbus.nvic0` and `sysbus.nvic1`.

## Connected interrupts

| Source | RP2040 | RP2350 | Cores |
| :--- | :--- | :--- | :--- |
| Timer | 0-3 | 0-3 (`timer0`), 4-7 (`timer1`) | only core 0 |
| PIO | 7-10 | — | both |
| DMA | 11, 12 | 10-13 | both |
| GPIO | 13 | 21 | each core has its own |
| SIO FIFO | 15, 16 | 25 | RP2040: both cores get both, RP2350: each core has its own |
| SIO doorbell | — | 26 | each core has its own |
| Clocks (resus) | 17 | 30 | both |
| SPI | 18, 19 | — | only core 0 |
| UART | 20 | 33, 34 | only core 0 |
| I2C | 23, 24 | — | only core 0 |
| PLL lost lock | — | 42, 43 | both |
| PWM wrap | 4 | 8 (`IRQ0`), 9 (`IRQ1`) | both |

## Limitations

**Do not work**

- Interrupts of the [ADC](adc.md)
- GPIO of the QSPI pins, XIP and SSI on RP2040
- Everything that has no model: USB, RTC

**Differ from the hardware**

- Interrupts of the timers, UART, SPI and I2C reach only core 0. If core 1 enables them in its NVIC, nothing happens. This affects alarms of the SDK created on core 1

To send an interrupt to both cores, connect it in the `.repl` file of your board:

```
timer:
    IRQ1 -> nvic0@1 | nvic1@1
```
