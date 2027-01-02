# RTC of RP2040

`RP2040Rtc` (`emulation/peripherals/rtc/rp2040_rtc.cs`) is `sysbus.rtc` at `0x4005c000`, interrupt 25 on both cores. RP2350 has no RTC, its time of day is the always-on timer in [POWMAN](powman.md). `pico_aon_timer` of the SDK uses the right one on each chip.

## What works

- Date and time with the lengths of months, leap years (`YEAR` % 4) and `FORCE_NOTLEAPYEAR`
- Seconds from `clk_rtc` / (`CLKDIV_M1` + 1). The RTC stops when `clk_rtc` stops, see [Clocks](clocks.md)
- Writes to `CTRL` and `MATCH_ENA` arrive after 2 periods of `clk_rtc`, `RTC_ACTIVE` and `MATCH_ACTIVE` follow them
- Reading `RTC_0` latches `RTC_1`
- The alarm with all its field enables, also repeating
- Reset by bit 15 of [RESETS](resets.md). `RESET_DONE` waits for `clk_rtc`

## Setting the time

The RTC starts from zeros and never takes the time of the host. A script can set and read it:

```
(monitor) sysbus.rtc SetDateTime 2024 2 29 4 12 34 56
(monitor) sysbus.rtc GetDateTime
2024-02-29 12:34:56
```

The arguments are year, month, day, day of the week (Sunday is 0), hour, minute and second.

## Limitations

**Does not work**

- Waking the chip from dormant mode

**Not measured**

There was no RP2040 to measure. The model follows the datasheet and `hardware_rtc` of the SDK. These points are assumptions:

- The first second after a start is a whole one, `LOAD` does not restart it
- The alarm is compared when the time changes, not when it is enabled. An alarm set for the current second does not fire
- `INTR` stays set for the second that matches, or until `MATCH_ENA` is cleared
- An alarm without any enabled field fires every second
- A new `CLKDIV_M1` works from the next second while the RTC runs
- `RESET_DONE` waits for `clk_rtc`, as it does for the clocks of other blocks on RP2350

## Tests

- `tests/unit/rtc`
- `tests/testcases/rtc`, `tests/testcases/timer/hello_aon_timer`
