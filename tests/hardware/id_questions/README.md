# id_questions

Measures on RP2350 how a board is identified and the registers of the timer that `timer_questions` left out:

- the read-only commands of the flash: unique ID, SFDP, status registers, device ID (Q1-Q4)
- the chip ID of the bootrom function `get_sys_info` and its OTP rows (Q5)
- `TIMELR`/`TIMEHR`, `PAUSE`, `DBGPAUSE`, `LOCKED` and `SOURCE` of TIMER0 (Q6-Q9)

The flash gets no command that writes. No pins are driven. The pull-up of GPIO47 is enabled, because the
boards have a PSRAM on the bus of the flash with its chip select there. With the pull-down that is set after
a reset the PSRAM is selected, and both chips answer: single bits or whole answers were wrong then.

## Results

Measured on 2027-01-02 on both Pimoroni Pico Plus 2 boards of the rig (RP2350B, flash W25Q128JV), two runs on
board a and three on board b. All runs are complete. They differ only in the identifiers of the boards and in
the last digit of the ratios of Q9. The identifiers are not written here. RP2040 was not measured.

| Question | Answer [HW] |
|---|---|
| Q1 `0x4b` | After 4 dummy bytes the 8 bytes of the ID, then the same 8 bytes again (24 bytes read) |
| Q2 `0x5a` | `SFDP`, revision 1.5, one parameter header: table of 16 words at `0x80`. All other bytes are `0xff`. Dump below |
| Q3 `0x05`, `0x35`, `0x15` | `0x00`, `0x02` (QE) and `0x60` (the weakest drive strength). Each one is repeated as long as it is read |
| Q4 `0x90`, `0xab` | `0x90` with address 0: `ef 17 ef 17`, with address 1: `17 ef 17 ef`. `0xab` with 3 dummy bytes: `17 17 17 17`. JEDEC ID `0x9f`: `ef 40 18 00` |
| Q5 `get_sys_info` | Returns 4 words: flags 1, `package_sel` 0, `device_id` and `wafer_id`. The bootrom copies the OTP rows 0-3 to boot RAM at `0x400e03f8` when it boots, and the function reads them from there. After a normal boot `device_id` = CHIPID1:CHIPID0 and `wafer_id` = CHIPID3:CHIPID2. After a rescue reset the copy is missing: both words are random, and change a few bits between runs |
| Q5 OTP | `OTP_DATA` has one row in 16 bits, a word read gives two rows and a halfword read one. `OTP_DATA_RAW` has one row in 32 bits, with 6 bits of ECC above the data. The guarded windows read the same. All 8 RANDID rows are programmed |
| Q6 latch | `TIMELR` latches the high half. `TIMEHR` returns it also after a wrap, after a second read and after a write of the counter. The last `TIMELR` counts. Without a latch, and after a reset of the timer, `TIMEHR` is 0 (not the live value). It works with `PAUSE`, too |
| Q7 `PAUSE` | One bit, 0 after reset. The counter stops, `TIMELR` equals `TIMERAWL`. An alarm armed before or in the pause stays armed and fires after it. Writing the target into the paused counter fires the alarm at once. `INTF` works |
| Q7 `DBGPAUSE` | `0x7` after reset, 3 bits can be written. Core 0 halted by the debugger stops the counter with `DBG0` (bit 1), not with `DBG1` (bit 2) or bit 0. Core 1 was not halted |
| Q8 `LOCKED` | Only a reset of the timer clears it. It protects only the time: a write of `TIMEHW` is ignored. `ALARMn`, `ARMED`, `PAUSE`, `DBGPAUSE`, `SOURCE`, `INTR`, `INTE` and `INTF` can still be written, armed alarms fire. The datasheet says "disable write access to timer" |
| Q9 `SOURCE` | One bit. With 1 the counter counts `clk_sys`: 12 counts per tick with `clk_sys` = `clk_ref` and `CYCLES` = 12, 6 with `CLK_SYS_DIV` = 2. It needs no tick. A switch in a pause does not change the counter. An armed alarm follows the new speed, `PAUSE` works |

The ECC of the raw rows is the one that `picotool` calculates (`otp_calculate_ecc`), checked with all 8 rows.

### SFDP of the W25Q128JV

```
0x00: 53 46 44 50 05 01 00 ff 00 05 01 10 80 00 00 ff
0x80: e5 20 f9 ff ff ff ff 07 44 eb 08 6b 08 3b 42 bb
0x90: fe ff ff ff ff ff 00 00 ff ff 40 eb 0c 20 0f 52
0xa0: 10 d8 00 00 36 02 a6 00 82 ea 14 c9 e9 63 76 33
0xb0: 7a 75 7a 75 f7 a2 d5 5c 19 f7 4d ff e9 30 f8 80
```

## Run it

```bash
export RIG_HOST=<address>
tests/hardware/run_on_rig.sh id_questions a b
```

The output has the identifiers of the boards, do not publish it.

`main_pico.c` prints the same results on USB and UART, for a board without a debugger:

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/id_questions -DPICO_BOARD=pico2
cmake --build /tmp/id_questions
```

The parts that `measure.sh` reads with the debugger (`DBGPAUSE` with a halted core, boot RAM) are missing there.
