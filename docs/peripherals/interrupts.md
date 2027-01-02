# Interrupts

Every core has its own `NVIC` of Renode, `sysbus.nvic0` and `sysbus.nvic1`.

## Connected interrupts

| Source | RP2040 | RP2350 | Cores |
| :--- | :--- | :--- | :--- |
| Timer | 0-3 | 0-3 (`timer0`), 4-7 (`timer1`) | only core 0 |
| PIO | 7-10 | 15-20 | both |
| DMA | 11, 12 | 10-13 | both |
| GPIO | 13 | 21 | each core has its own |
| GPIO of the QSPI pins | 14 | 23 | each core has its own |
| SIO FIFO | 15, 16 | 25 | RP2040: both cores get both, RP2350: each core has its own |
| SIO doorbell | — | 26 | each core has its own |
| Clocks (resus) | 17 | 30 | both |
| SPI | 18, 19 | 31, 32 | both |
| UART | 20, 21 | 33, 34 | both |
| ADC | 22 | 35 | both |
| I2C | 23, 24 | 36, 37 | both |
| RTC | 25 | — | both |
| POWMAN, always-on timer | — | 45 | both |
| PLL lost lock | — | 42, 43 | both |
| PWM wrap | 4 | 8 (`IRQ0`), 9 (`IRQ1`) | both |

### GPIO interrupt registers

For GPIO `INTR`, plain, XOR and CLEAR writes clear only the named edge events; SET clears nothing. `INTE`, `INTF` and `INTR` updates are serialized with pin-edge latching. The alias behavior is measured on RP2350 (Q7) and assumed to be the same on RP2040. `DORMANT_WAKE` `INTE`/`INTF`/`INTS` work as those of the cores, without an interrupt line. RP2350 `IRQSUMMARY` has the secure halves; the non-secure ones read 0 (Q12).

## Limitations

**Do not work**

- XIP and SSI on RP2040
- Everything that has no model: USB, power states of POWMAN (44)
- NMI: the masks in [SYSCFG](system.md) of RP2040 are only stored

**Differ from the hardware**

- Interrupts of the timers reach only core 0. If core 1 enables them in its NVIC, nothing happens. This affects alarms of the SDK created on core 1

To send an interrupt to both cores, connect it in the `.repl` file of your board:

```
timer:
    IRQ1 -> nvic0@1 | nvic1@1
```
