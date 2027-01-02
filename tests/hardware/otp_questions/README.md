# otp_questions

Reads the OTP of RP2350: factory rows, ECC, permissions and registers after a reset. Two boards with RP2350B gave the same values in every run, except `INTR` at the start, see Q7.

**It never programs the OTP**, because that can not be undone. The only writes to the block are `SW_LOCK` of pages 0, 58-60, 62 and 63, which end with the next reset, and `INTR`. It does not write `SBPI_*`, `USR`, `CRT_KEY_*`, `DEBUGEN`, `ARCHSEL` or `BOOTDIS`, and calls `otp_access` of the bootrom only to read. Keep it so.

The raw output has the identifiers of the chip (`CHIPID`, `RANDID`). `decode.py` does not print them. Do not commit the raw output.

## Answers

| Question | Answer |
| :--- | :--- |
| Q1 Factory rows | `0x000-0x00b`, `0x010`, `0x011`, `0x018` (48), `0x036`, `0x037`, all with ECC. Locks, three copies in a row: `0xf80` = `0x3f3f3f`, `0xf81` = `0x151515`, `0xf83`, `0xf85` and `0xffd` = `0x040404`, `0xfff` = `0x141414`. All others are 0. In a word of `OTP_DATA` the row n is in bits 15:0 and n+1 in bits 31:16. `SW_LOCK`: page 0 is 5, pages 1, 2, 62 and 63 are 4, the others 0 |
| Q2 Blank row | 0 through all four windows, no fault. A narrow read returns its bytes of the word |
| Q3 `INFO_CRC` | CRC32 of the bytes `0x00-0x6b` of `OTP_DATA`, polynomial `0x04c11db7`, seed and final XOR all ones, **not reflected**. The datasheet says reflected |
| Q4 ECC | The code of the datasheet for every factory row. Lock rows are not ECC data, so they show what a wrong row gives. One wrong bit (`0x040404`, `0x151515`) is corrected in both windows: `0x0504`, `0x1505`. Two wrong bits (`0x3f3f3f`, `0x141414`) give a bus fault through the guarded window, and `0x3f37`, `0x1410` through the other one: the data bit that the lower 5 bits of the syndrome select is inverted, although the error can not be corrected |
| Q5 Addresses without data | After the 8 kB of both ECC windows: bus fault. `0x40124000-0x4012ffff`: the registers again, every 16 kB. `0x40120130` reads `0x3000` and `0x40120174` reads `0x4f545043` ("OTPC"), the datasheet does not name them |
| Q6 `SW_LOCK` | SEC = 1 can be read. SEC = 2 and 3: all ones without a fault, `INTR` bit 3 is set. Guarded: bus fault. Every write is ORed, also through the aliases: CLEAR with `0xf` gives `0xf`. The lock rows can be read with `SW_LOCK62` and 63 = 3 |
| Q7 Registers | `USR` 1, `DBG` `0xf7`, `BIST` `0x0fff0000`, `SBPI_STATUS` `0x801000`, `CRITICAL` 0, `KEY_VALID` **1** without any key, the others 0. `INTR` was `0x10` (a Non-secure read has failed) in some runs and 0 in others on both boards. Something before the program sets it, it is not known what |
| Q8 Bootrom | `otp_access` reads the same as the windows, and returns -4 for a locked page. `get_sys_info(CHIP_INFO)` returns 4 words, but not the `CHIPID`: the program starts after a rescue reset, probably before the bootrom has copied it |

All faults are precise bus faults, `CFSR` is `0x8200`.

Not measured: everything that programs (rows, hard locks, keys, critical flags), reads while `USR.DCTRL` is 0, writes to the read windows, and Non-secure accesses.

## Running

    RIG_HOST=<address> tests/hardware/run_on_rig.sh otp_questions a b a
