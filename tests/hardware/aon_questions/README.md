# aon_questions

Measures the always-on timer in POWMAN of RP2350 (datasheet 12.10). It writes only the registers of the timer, never the ones of power states or regulators, and drives no pins. The flash is not changed.

Measured on 2027-01-02 on both Pimoroni Pico Plus 2 boards of the rig (RP2350B, `CPUID` 0x411fd210), twice on each. Flags and values of registers are equal in all runs, only times differ.

| Question | Answer [HW] |
|---|---|
| Q1 After a rescue reset | `TIMER` and `READ_TIME` are 0, the timer is stopped and no `USING_*` is set. LPOSC divider 32 + 0xc49c/65536, XOSC divider 12000. |
| Q2 Start | `RUN` loads `SET_TIME`, before that `READ_TIME` stays 0. The first start selects LPOSC, `USING_LPOSC` comes about 0.1 ms later. |
| Q2 LPOSC | 1000 ticks take 1.15 s (board a) and 1.17 s (board b): the oscillator runs at about 28.4 and 28.0 kHz without calibration. |
| Q2 XOSC | 100 ticks take 100 ms. The clock is `clk_ref`, also divided: with `clk_ref` / 2 the ticks are twice as long. Dividers 6000 and 12.5 are exact. A new divider works at once while the timer runs. |
| Q2 Change of the source | 1.1 ms while it runs, back to LPOSC 0.3-1.1 ms. It works also on a stopped timer. |
| Q2 Phase of the tick | The divider runs freely. `RUN` and `CLEAR` do not restart it: stopped 300 us after a tick and started 100 us later, the next tick comes after 594 us. |
| Q2 Stop | `RUN` = 0 keeps the time and the `USING_*` bit. |
| Q2 GPIO sources without a signal | `USE_GPIO_1KHZ`: `USING_GPIO_1KHZ` and no ticks. `USE_GPIO_1HZ`: `USING_GPIO_1HZ` next to `USING_XOSC`, and the counter passes the end of a second without waiting (900 to 1200 in 300 ms). |
| Q3 `SET_TIME` while running | The register changes, the time does not. Writing `RUN` = 1 once more does not load it. |
| Q3 `CLEAR` | 0 at once, running or stopped, reads back as 0, `SET_TIME` is kept. Together with a start the load wins. |
| Q4 Alarm | Fires when the time is equal to or after `ALARM_TIME`, also when it is enabled late and when the timer is stopped. |
| Q4 Flags | `INTR.TIMER` is `TIMER.ALARM`, not a second flag. It is a level while the alarm is enabled: writing 1 to `ALARM` has no lasting effect until `ALARM_ENAB` = 0 or `ALARM_TIME` is later. `ALARM_ENAB` = 0 does not clear it. Writes to `INTR` and a 0 in `ALARM` change nothing. |
| Q4 Aliases of `ALARM` | `CLEAR` and `XOR` clear it, `SET` does not. |
| Q4 `ALARM_TIME` while enabled | Writable, works at once. |
| Q4 Interrupt | IRQ 45 follows `INTS.TIMER` = (`INTR` & `INTE`) \| `INTF`. IRQ 44 does not change. |
| Q5 Password | Without it the write is lost and `BADPASSWD` is set. `INTE` and `INTF` need none. |
| Q6 `READ_TIME` | No latch, `UPPER` and `LOWER` are live. The 64-bit counter wraps to 0. |
| Q7 Resets | The timer, its alarm and `INTE` survive a reboot by the watchdog without a level, with `RESET_PSM` and with `RESET_SWCORE`. `RESET_POWMAN`, `RESET_POWMAN_ASYNC` and a rescue reset clear and stop it. |

Not measured: signals on the pins of `EXT_TIME_REF`, `PWRUP_ON_ALARM`, the RUN pin and the RTC of RP2040 (the rig has none).

## Running

```bash
RIG_HOST=address tests/hardware/run_on_rig.sh aon_questions a b b a
```

`measure.sh` runs the program for Q1-Q6, then starts the timer from the debugger and resets the chip for Q7.

On a board without a debugger the results of Q1-Q6 are printed on USB and UART0:

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/aon_questions -DPICO_BOARD=pico2
cmake --build /tmp/aon_questions
```
