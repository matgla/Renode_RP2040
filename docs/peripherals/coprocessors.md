# Coprocessors of RP2350

Renode has only the FPU of Cortex-M33. The others are emulated by `RP2350Coprocessors` (`emulation/peripherals/cpu/rp2350_coprocessors.cs`), which finds their instructions in memory when the machine starts and replaces them with hooks. RP2040 has no coprocessors.

| Coprocessor | State |
| :--- | :--- |
| GPIO (p0) | ✅ all operations, for GPIO0-29 |
| Double precision, DCP (p4, p5) | ✅ all instructions, both instances of each core |
| Redundancy, RCP (p7) | 🟡 accepted, checks always pass |
| FPU (p10, p11) | ✅ by Renode |

## DCP

The model is `RP2350DoubleCoprocessor` (`emulation/peripherals/cpu/rp2350_dcp.cs`). The datasheet lists the instructions without rounding, approximations and the values left in the registers, so they were measured on RP2350 with `tests/hardware/dcp_questions`. The model gives the same output for the whole program: every instruction from up to 72 states, both tables of approximations, special operands and checksums of 270336 random operations with the sequences of the SDK.

- Rounding is to the nearest, to even from the middle
- Denormals are zeros, as operands and as results
- A new NaN is negative (`0xfff80000_00000000`), the payload of a NaN operand is kept
- Conversions to integers are limited to their range, a NaN gives the largest integer
- Unknown instructions, also all `CDP2` and `MCRR2`, do not fault and change nothing. Unknown reads return 0

p4 is the instance of the current security state. p5 is the Non-secure instance, only for Secure code. Without access in `CPACR`, or in `NSACR` and `CPACR_NS` for Non-secure code, an instruction gives a UsageFault (NOCP). A reset of a core clears both of its instances.

## Limitations

**Do not work**

- Checks of the RCP: a wrong canary does not stop the core. Canaries read 0

**Differ from the hardware**

- Code that the startup of an `.elf` file copies to RAM (`__not_in_flash_func`) is known from the file loaded with `loadFirmware`. Other code copied to RAM after the start, also by a `.bin` file, is not: the first execution of such an instruction gives a fault with a warning, the next ones work
- Instructions take no additional time
- The access in `CPACR` and `NSACR` is checked only for the DCP, not for p0 and p7
- A DCP instruction that `NSACR` forbids sets NOCP in the Non-secure `CFSR`, on the chip in the Secure one

## Tests

- `emulation/tests/peripherals/cpu/RP2350DoubleCoprocessorTests.cs`: instructions of the DCP with states measured on hardware, arithmetic compared with the host
- `tests/unit/dcp/dcp_rp2350_unit_tests.robot`: access from both security states and cores, reset
- `tests/testcases/rp2350/dcp/hello_dcp`
- `tests/testcases/rp2350/blink` and the other RP2350 tests, the SDK uses the GPIO coprocessor and the RCP
