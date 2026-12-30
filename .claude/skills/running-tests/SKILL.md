---
name: running-tests
description: How to build the peripherals DLL and run the tests of this repository (Robot unit tests, C# unit tests, integration tests on RP2040 and RP2350) and how to read the results. Use before running, adding or reviewing any test, and at the start of every step of a plan in plans/.
---

# Running tests

Run everything from the repository root.

## 1. Check the environment

    which renode-test && renode --version    # must be 1.17.1
    dotnet --version                         # must be 10.x

If either is wrong, the shell has an old PATH (common in VS Code). Open a new terminal,
or run `source ~/.bashrc`. With Renode 1.17.0 the DLL does not load and some I2C tests fail.

## 2. Build the DLL after every change in emulation/

    ./scripts/build_peripherals.sh     # takes RenodePath from the renode on PATH

The Robot tests load `emulation/bin/Release/Peripherals.dll`. `run_unit_tests.py` does
**not** rebuild it, so without this step you test the old code. A new .cs file must be
added to `emulation/Peripherals.csproj` and `cores/initialize_peripherals_source.resc`.

## 3. Run the smallest set that covers the change

| What | Command |
|---|---|
| One Robot suite | `renode-test tests/unit/sio/sio_rp2350_unit_tests.robot` |
| Selected tests of a suite | `renode-test <suite>.robot -f "*Doorbell*"` |
| All Robot unit tests, about 20 s | `python3 scripts/run_unit_tests.py -r` |
| C# unit tests | `python3 scripts/run_unit_tests.py -c` |
| All unit tests | `python3 scripts/run_unit_tests.py` |
| Integration tests by name | `./scripts/run_single_test.sh blink --board rp2350` |
| All integration tests | `./scripts/run_tests.sh --board rp2040` (or `rp2350`, `all`) |

- The integration scripts build the DLL and pico-examples first. `--skip-build` skips both,
  use it only when the DLL is current.
- The scripts in `scripts/` share one lock (`repo_lock.py`): a second one waits and prints what it
  waits for. Do not start them in parallel to save time. A direct `renode-test` or `dotnet build`
  does not take the lock.
- `tests/unit/boot` loads `hello_serial` of both chips. In a fresh clone build it first:
  `./scripts/build_pico_examples.sh && ./scripts/build_pico_examples.sh pico2`.
- All Robot unit tests together have a 120 s limit, set in `run_unit_tests.py`.

## 4. Read the result

- Logs: `output_unit_tests/renode_test.log`, `output_unit_tests/cs_test.log`, and
  `log.html` for details of the last `renode-test` run.
- **Skipped is not passed.** Tests tagged `robot:skip-on-failure` reproduce known bugs.
  A failure is reported as skipped and the exit code stays 0. This also hides setup
  errors, so check that "Original failure" is the expected assertion, e.g. `1 != 0`,
  and not an exception.
- A tagged test with status OK means that the bug is fixed: remove the tag.

## 5. Fixing a bug from a plan

1. The reproduction is in the repository, tagged, and fails for the right reason.
2. Fix the model, rebuild the DLL, run the suite.
3. Remove the `robot:skip-on-failure` tag in the same commit as the fix.
4. Run `python3 scripts/run_unit_tests.py`, then the integration tests the plan lists.

Bugs not fixed yet: `grep -rn "skip-on-failure" tests/unit`
