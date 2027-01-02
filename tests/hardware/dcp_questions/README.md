# dcp_questions

Measures the double-precision coprocessor (DCP) of RP2350. The datasheet lists its instructions, but not their details. Nothing has to be
connected.

| Rows | Words |
|---|---|
| `bits_p4`, `bits_p5` | state after writing zeros and ones, to both instances |
| `state` | the 72 states that the instructions start from: `xm`, `ym`, the rest (two words each), then the operands of a write |
| name of an instruction | the state after it, then the words written or read |
| `recip`, `rsqrt` | approximations of `RYMR` and `RXMQ` for the 1024 values of the highest bits |
| name of a sequence of the SDK | results for special operands, from index `0x1000` on checksums of random ones, 128 for each word |
| `again`, `checksum` | checksums of the second and both rounds |

Everything runs twice. The rounds are the same if both `checksum` rows have the same words.

Then `dcp_access.c` measures who can use the DCP. It resets core 1. Instructions that fault are recorded and skipped:

| Rows | Words |
|---|---|
| `core0_access`, `core1_access` | `CPACR` and `NSACR` at the start. Core 1 is started twice |
| `core0_start`, `core1_state` | both instances at the start, for core 1 after its reset |
| `secure` | a read of p4, a read of p5 and a write of p4, for each the value, `CFSR` or `SFSR`, and `CFSR_NS`. Then both instances. The index is CP4 and CP5 of `CPACR`, plus `0x10` for unprivileged code |
| `nonsecure` | the same from the Non-secure state. The digits of the index are privileged, `CPACR`, `CPACR_NS` and `NSACR` |
| `cpacr_ns` | CP4 and CP5 of `CPACR_NS` as read back |
| `core0_state` | both instances of core 0 after core 1 wrote its own |
| `core1_checksum` | both rows `checksum` of core 1, while core 0 uses its instances |
| `both_errors` | wrong reads of core 0 during that time, and 1 if it did any |
| `cdp`, `cdp2`, `mcrr`, ... | one bit for each encoding, set if it does not fault |
| `cdp_changed`, ... | the same, set if it changes the state |
| `read_sums` | checksum of r2 and r3 after each encoding, for the ten forms |

## On a board

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/dcp_questions -DPICO_BOARD=pico2
cmake --build /tmp/dcp_questions
```
