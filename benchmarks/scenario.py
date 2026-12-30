#
# scenario.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

# Executed inside Renode by run_benchmarks.py: runs one scenario on the loaded platform, measures the host time and
# checks that the simulated hardware really worked. Parameters come in the BENCHMARK environment variable.

import json
import os
import time

from System import Action, Boolean, Byte
from Antmicro.Renode.Core import EmulationManager

parameters = json.loads(os.environ["BENCHMARK"])
machine = list(EmulationManager.Instance.CurrentEmulation.Machines)[0]

PIO = 0x50200000
DMA = 0x50000000
SYSTEM_CLOCK = 150000000
# Slow models need fewer samples, in seconds
MAX_HOST_TIME = 5
# .NET replaces the code of a hot loop with an optimized one only after a while, until then the C# model is 2-4 times slower.
# In seconds of the host
MIN_WARMUP = 3


def execute(command):
    monitor.Parse(command)


def write(address, value):
    execute("sysbus WriteDoubleWord 0x%x 0x%x" % (address, value))


def run_for(seconds):
    execute('emulation RunFor "%.7f"' % seconds)


def set_pio_clock():
    # Without firmware nothing configures the clocks
    for name in ("pio0", "pio1", "piocpu0", "piocpu1"):
        try:
            pio = machine["sysbus." + name]
        except Exception:
            continue
        if hasattr(pio, "Frequency"):
            pio.Frequency = SYSTEM_CLOCK
        else:
            pio.PerformanceInMips = SYSTEM_CLOCK // 1000000


def halt_cores():
    execute("sysbus.cpu0 IsHalted true")
    execute("sysbus.cpu1 IsHalted true")
    set_pio_clock()
    # piosim resets its state when the emulation starts
    run_for(0.0002)


def start_square_wave(high_delay, low_delay, divider):
    halt_cores()
    write(0x40014014, 6)                        # GPIO2: PIO0
    write(PIO + 0x48, 0xe081)                   # set pindirs, 1
    write(PIO + 0x4c, 0xe001 | high_delay << 8) # set pins, 1
    write(PIO + 0x50, 0xe000 | low_delay << 8)  # set pins, 0
    write(PIO + 0xc8, divider << 16)
    write(PIO + 0xcc, 2 << 12 | 1 << 7)         # wrap 2 -> 1
    write(PIO + 0xdc, 1 << 26 | 2 << 5)         # one SET pin, GPIO2
    write(PIO, 1)


def start_clock_1mhz():
    start_square_wave(0, 0, 75)


def start_clock_30mhz():
    start_square_wave(1, 2, 1)


def start_bus_30mhz():
    # 8 data lines on GPIO2-9 and a clock on GPIO10, DMA sends 1 KiB of RAM in a loop
    halt_cores()
    for pin in range(2, 11):
        write(0x40014004 + 8 * pin, 6)
    for i in range(256):
        write(0x20000000 + 4 * i, sum(((4 * i + b) & 0xff) << (8 * b) for b in range(4)))
    write(PIO + 0x48, 0x6208)                   # out pins, 8  side 0 [2]
    write(PIO + 0x4c, 0xb142)                   # nop          side 1 [1]
    write(PIO + 0xcc, 1 << 12)
    write(PIO + 0xd0, 1 << 17 | 3 << 18)        # autopull, shift right
    # Pin directions, up to 5 pins in one SET
    write(PIO + 0xdc, 5 << 26 | 2 << 5)
    write(PIO + 0xd8, 0xe09f)
    write(PIO + 0xdc, 4 << 26 | 7 << 5)
    write(PIO + 0xd8, 0xe08f)
    write(PIO + 0xdc, 1 << 29 | 10 << 10 | 8 << 20 | 2)
    write(PIO + 0xd8, 0)
    # 32 bit, read increment, 1 KiB read ring, DREQ_PIO0_TX0
    write(DMA + 0x0, 0x20000000)
    write(DMA + 0x4, PIO + 0x10)
    write(DMA + 0x8, 0x7fffffff)
    write(DMA + 0xc, 1 | 2 << 2 | 1 << 4 | 10 << 6)
    write(PIO, 1)


def count_events(check):
    # Runs after the measurement, because the hooks take time
    count = [0]

    def on_event(_):
        count[0] += 1
    if check["source"] == "uart0":
        machine["sysbus.uart0"].CharReceived += Action[Byte](on_event)
    else:
        machine["sysbus.gpio"].GetGpio(check["source"]).AddStateChangedHook(Action[Boolean](on_event))
    run_for(check["time"])
    return count[0]


def describe_state():
    bus = machine["sysbus"]
    registers = (("CTRL", 0x0), ("FSTAT", 0x4), ("FDEBUG", 0x8), ("FLEVEL", 0xc), ("SM0_ADDR", 0xd4))
    return "cpu0 PC %s, cpu1 PC %s, PIO0 " % (machine["sysbus.cpu0"].PC, machine["sysbus.cpu1"].PC) + ", ".join(
        "%s 0x%08x" % (name, int(bus.ReadDoubleWord(PIO + offset))) for name, offset in registers)


def main():
    execute("emulation SetGlobalAdvanceImmediately true")
    execute('emulation SetGlobalQuantum "%s"' % parameters["quantum"])
    setup = parameters.get("setup")
    if setup:
        {"clock_1mhz": start_clock_1mhz, "clock_30mhz": start_clock_30mhz, "bus_30mhz": start_bus_30mhz}[setup]()
    start = time.time()
    run_for(parameters["warmup"])
    while time.time() - start < MIN_WARMUP:
        run_for(parameters["time"])

    samples = []
    for _ in range(parameters["samples"]):
        start = time.time()
        run_for(parameters["time"])
        samples.append(time.time() - start)
        if sum(samples) > MAX_HOST_TIME:
            break

    result = {"samples": samples}
    check = parameters["check"]
    result["events"] = count_events(check)
    result["valid"] = check["min"] <= result["events"] <= check["max"]
    if not result["valid"]:
        result["state"] = describe_state()
    with open(parameters["output"], "w") as output:
        output.write(json.dumps(result))


main()
