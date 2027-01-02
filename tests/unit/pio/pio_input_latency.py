# Monitor commands for pio_input_latency.robot
drives = []


def _on_drive(block, cycle, levels, enables):
    drives.append((int(cycle), int(levels) >> 2 & 1))


def _run(program, bypass, divider):
    """Runs the program in PIO0, it drives and reads GPIO2"""
    machine = monitor.Machine
    bus = machine["sysbus"]
    pio = machine["sysbus.pio0"]
    pio.Reset()
    pio.Frequency = 125000000
    rp2350 = "RP2350" in str(machine["sysbus.gpio"])
    if rp2350:
        # IE = 1 and ISO = 0, as gpio_set_function does: after a reset the pad of RP2350 is isolated and its input is off
        bus.WriteDoubleWord(0x4003800c, 0x56)
    bus.WriteDoubleWord(0x40028014 if rp2350 else 0x40014014, 6)
    for address, instruction in enumerate(program):
        bus.WriteDoubleWord(0x50200048 + 4 * address, instruction)
    bus.WriteDoubleWord(0x50200038, 4 if bypass else 0)
    bus.WriteDoubleWord(0x502000c8, divider << 16)
    bus.WriteDoubleWord(0x502000cc, 2 << 24 | 31 << 12)         # JMP pin
    bus.WriteDoubleWord(0x502000d0, 0)                          # IN shifts left
    bus.WriteDoubleWord(0x502000dc, 1 << 26 | 2 << 15 | 2 << 5) # one SET pin and IN base
    bus.WriteDoubleWord(0x502000d8, 0xe081)                     # set pindirs, 1
    bus.WriteDoubleWord(0x502000d8, 0)                          # jmp 0
    monitor.Parse('emulation RunFor "0.000001"')
    del drives[:]
    pio.Pins.Driven += _on_drive
    bus.WriteDoubleWord(0x50200000, 0x111)
    monitor.Parse('emulation RunFor "0.000005"')
    pio.Pins.Driven -= _on_drive
    return bus.ReadDoubleWord(0x50200020) & 1


# The argument is the address of the first instruction
READERS = {
    "in": lambda a: [0x4001, 0x8020, a + 2],                    # in pins, 1 / push
    "mov": lambda a: [0xa020, 0x4021, 0x8020, a + 3],           # mov x, pins / in x, 1 / push
    # jmp pin 3 / set x, 0 / jmp 4 / set x, 1 / in x, 1 / push
    "jmp_pin": lambda a: [0x00c0 | a + 3, 0xe020, a + 4, 0xe021, 0x4021, 0x8020, a + 6],
}
WAITS = {
    "wait_gpio": lambda level: 0x2002 | level << 7,
    "wait_pin": lambda level: 0x2020 | level << 7,
    "wait_jmppin": lambda level: 0x2060 | level << 7,           # RP2350
}


def _visible_after(instruction, level, bypass, divider):
    start = [0xff00 | 1 - level, 0xe000 | level]                # set pins, !level [31] / set pins, level
    if instruction in WAITS:
        _run(start + [WAITS[instruction](level), 0xe000 | 1 - level, 4], bypass, divider)
        changed, waited = [cycle for cycle, _ in drives][-2:]
        return (waited - changed) // divider - 1
    read = [_run([start[0], start[1] | delay << 8] + READERS[instruction](2), bypass, divider) for delay in range(6)]
    first = read.index(level)
    if read != [1 - level] * first + [level] * (6 - first):
        raise Exception("levels read after 1-6 cycles: %s" % read)
    return first + 1


def mc_pin_visible_after(instruction, bypass, divider=1):
    """Cycles of the state machine after which the instruction sees that the program has changed the pin, for 1 and 0"""
    print("%d %d" % tuple(_visible_after(instruction, level, bypass, divider) for level in (1, 0)))
