# Coprocessors of RP2350

Renode has only the FPU of Cortex-M33. The others are emulated by `RP2350Coprocessors` (`emulation/peripherals/cpu/rp2350_coprocessors.cs`), which finds their instructions in memory when the machine starts and replaces them with hooks. RP2040 has no coprocessors.

| Coprocessor | State |
| :--- | :--- |
| GPIO (p0) | ✅ all operations, for GPIO0-29 |
| Double precision, DCP (p4) | ❌ only the check done by the SDK at start |
| Redundancy, RCP (p7) | 🟡 accepted, checks always pass |
| FPU (p10, p11) | ✅ by Renode |

## Limitations

**Do not work**

- Double precision arithmetic of the DCP: instructions are skipped with a warning and the results are wrong. The SDK uses the DCP for `double` by default. Build your firmware with `pico_set_double_implementation(<target> compiler)`
- Checks of the RCP: a wrong canary does not stop the core. Canaries read 0

**Differ from the hardware**

- Code that the startup of an `.elf` file copies to RAM (`__not_in_flash_func`) is known from the file loaded with `loadFirmware`. Other code copied to RAM after the start, also by a `.bin` file, is not: the first execution of such an instruction gives a fault with a warning, the next ones work
- Instructions take no additional time
- The Secure and Non-secure access to coprocessors is not checked

## Tests

- `tests/testcases/rp2350/blink` and the other RP2350 tests, the SDK uses the GPIO coprocessor and the RCP
