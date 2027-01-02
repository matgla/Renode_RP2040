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

## On a board

The results are printed every 3 s on USB and UART0.

```bash
export PICO_SDK_PATH=/path/to/pico-sdk
cmake -S . -B /tmp/dcp_questions -DPICO_BOARD=pico2
cmake --build /tmp/dcp_questions
```
