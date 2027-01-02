# OTP of RP2350

`RP2350OTP` (`emulation/peripherals/otp/rp2350_otp.cs`) is `sysbus.otp` at `0x40120000`, its interrupt is 38 on both cores. RP2040 has no such block.

The array has 4096 rows of 24 bits. It is as on a new chip at every start: the factory rows are programmed, the others are 0.

## What works

- The four read windows:

| Window | Address | Content | Locked page |
| :--- | :--- | :--- | :--- |
| `OTP_DATA` | `0x40130000` | two corrected rows in a word | reads all ones |
| `OTP_DATA_RAW` | `0x40134000` | 24 bits of one row | reads all ones |
| `OTP_DATA_GUARDED` | `0x40138000` | as `OTP_DATA` | bus fault |
| `OTP_DATA_RAW_GUARDED` | `0x4013c000` | as `OTP_DATA_RAW` | bus fault |

- ECC: one wrong bit is corrected, a guarded read of a row with two is a bus fault. Inverted rows (bit repair by polarity)
- The factory rows: `CHIPID`, `RANDID`, `ROSC_CALIB`, `LPOSC_CALIB`, `NUM_GPIOS`, `INFO_CRC` and the locks of pages 0, 1, 2, 62 and 63
- Programming with `otp_access` of the bootrom. A bit can only be set
- Locks: `SW_LOCK0-63`, the hard locks in the rows `PAGEn_LOCK0` and `PAGEn_LOCK1`, the access keys, and the RMA flag. Secure and Non-secure code have their own locks
- `CRITICAL` and `KEY_VALID` from the rows, `BOOTDIS`, `DEBUGEN` with its lock, and the interrupts
- `get_sys_info` and `pico_get_unique_board_id` return the `chipId`

Hard locks, keys and critical flags are read from the rows at a reset, as on the chip. A reset clears the software locks and keeps the rows.

## Configuration

Parameters in the `.repl` file, all of them are optional:

| Parameter | Default | Content |
| :--- | :--- | :--- |
| `chipId` | `0x2350a4c123456789` | `CHIPID0-3`, the unique ID of the board |
| `randIdLow`, `randIdHigh` | constants | `RANDID0-3`, `RANDID4-7` |
| `roscCalib` | 11000 | kHz |
| `lposcCalib` | 32768 | Hz |
| `numGpios` | 30 | 48 for RP2350B |
| `persistentFile` | none | a file that keeps the rows between runs of Renode |

Without `persistentFile` nothing is saved. With it the rows are loaded from the file when the platform is created, and every programming is saved at once. Tests should not use it, they would depend on each other.

Commands:

- `sysbus.otp LoadRows @file` loads rows and resets the block, so the locks and flags of the file work at once. Rows that are not in the file do not change
- `sysbus.otp SaveRows @file` saves all rows that are not 0
- `sysbus.otp ChipId 0xfedcba9876543210` programs another `CHIPID` and its `INFO_CRC`. The bootrom copies it to boot RAM when it boots, so set it before the firmware starts
- `sysbus.otp GetRow 0x400` returns a row without checking the locks

A line of the file is `row value` with 24 bits, or `row ecc value` with 16 bits that are encoded. `#` starts a comment:

```
0x400 ecc 0x6548   # "He"
0x410 0x6c6548
```

## Measured on the chip

Reads, software locks and the values after a reset were measured on two RP2350B boards with `tests/hardware/otp_questions`. Nothing was programmed there, because it can not be undone. Programming, hard locks of other pages, keys, critical flags and the RMA flag follow the datasheet and the code of the bootrom.

The chip differs from the datasheet here, the model follows the chip:

- `INFO_CRC` is a CRC32 that is not reflected
- An unguarded read of a row with two wrong bits is not reported, and one more bit can be wrong in the result. This is why `hello_otp` prints `yello from OTP` in the simulation
- All aliases of `SW_LOCK` OR the written value, so CLEAR also locks
- `KEY_VALID` is 1 on a chip without keys
- The registers repeat every 16 kB below `0x40130000`

## Limitations

**Do not work**

- SBPI instructions other than the ones of `otp_access`. They log a warning
- Selecting RISC-V cores with `ARCHSEL` or `BOOT_ARCH`. The value is stored with a warning, the Arm cores go on
- Effects of the debug flags, debug keys and glitch detector flags. They are only visible in the registers
- BIST, power-down with `USR.PD`

**Differ from the hardware**

- Programming takes no time
- Every reset by the watchdog resets the OTP. On the chip only when PSM `WDSEL` selects it, as the SDK does
- Which registers Non-secure code can use is an assumption: locks, flags and `DEBUGEN` can be read, SBPI, keys and interrupts give a bus fault
- The consistency check of guarded reads always passes
- Secure boot and boot from OTP were not tried, see [Boot](boot.md)

## Tests

- `tests/unit/otp`
- `emulation/tests/peripherals/otp`, the code of a row
- `tests/testcases/rp2350/otp`, `tests/testcases/rp2350/system/unique_board_id`
