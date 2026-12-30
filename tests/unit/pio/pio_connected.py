# Monitor commands for pio_connected.robot
import random
import zlib

drives = []


def _on_drive(block, cycle, levels, enables):
    drives.append((int(cycle), int(block), int(levels), int(enables)))


def _instruction(rng):
    delay = rng.choice((0, 0, 0, 1, 2, 5)) << 8
    kind = rng.randrange(10)
    if kind < 3:
        return 0xe000 | delay | rng.randrange(16)                                   # set pins
    if kind == 3:
        return 0x2000 | delay | rng.randrange(2) << 7 | rng.randrange(8)            # wait gpio
    if kind == 4:
        return 0x2020 | delay | rng.randrange(2) << 7 | rng.randrange(4)            # wait pin
    if kind == 5:
        return 0x00c0 | delay | rng.randrange(8)                                    # jmp pin
    if kind == 6:
        return 0x0040 | delay | rng.randrange(8)                                    # jmp x--
    if kind == 7:
        return rng.choice((0xa000, 0xa008)) | delay                                 # mov pins, (~)pins
    if kind == 8:
        return 0x4000 | delay | rng.randrange(1, 5)                                 # in pins
    return rng.choice((0xa026, 0xa001, 0xa0c3, 0xe023)) | delay                     # mov x, isr; mov pins, x; mov isr, null; set x


def _run(seed, quantum, connected):
    """Two blocks with random programs that read the pins of each other, PIO0 drives GPIO0-3 and PIO1 GPIO4-7"""
    rng = random.Random(seed)
    machine = monitor.Machine
    bus = machine["sysbus"]
    blocks = [machine["sysbus.pio%d" % i] for i in range(2)]
    pins = blocks[0].Pins
    pins.ConnectBlocks = connected
    monitor.Parse('emulation SetGlobalQuantum "%s"' % quantum)
    for i, block in enumerate(blocks):
        block.Reset()
        block.Frequency = 125000000
        base = 0x50200000 + i * 0x100000
        for pin in range(4):
            bus.WriteDoubleWord(0x40014004 + 8 * (4 * i + pin), 6 + i)
        bus.WriteDoubleWord(base + 0xdc, 4 << 26 | 4 * i << 5)
        bus.WriteDoubleWord(base + 0xd8, 0xe08f)
        bus.WriteDoubleWord(base + 0xd8, 0xe000)
    monitor.Parse('emulation RunFor "0.0000008"')
    start = blocks[0].Cycle
    del drives[:]
    pins.Driven += _on_drive
    for i in range(2):
        base = 0x50200000 + i * 0x100000
        for address in range(8):
            bus.WriteDoubleWord(base + 0x48 + 4 * address, _instruction(rng))
        for machine_id in range(2):
            registers = base + 0xc8 + 0x18 * machine_id
            bus.WriteDoubleWord(registers, rng.choice((1, 1, 2, 3)) << 16 | rng.choice((0, 0, 128)) << 8)
            bus.WriteDoubleWord(registers + 4, rng.randrange(8) << 24 | 7 << 12)
            bus.WriteDoubleWord(registers + 0x14, 4 << 26 | rng.randrange(8) << 15 | 4 * i << 5 | 4 << 20 | 4 * i)
            bus.WriteDoubleWord(registers + 0x10, rng.randrange(8))
        if rng.randrange(3) == 0:
            bus.WriteDoubleWord(base + 0x38, rng.randrange(256))                    # INPUT_SYNC_BYPASS
        bus.WriteDoubleWord(base, 0x333)                                            # restart also the clock dividers
    monitor.Parse('emulation RunFor "0.000008"')
    pins.Driven -= _on_drive
    trace = sorted((cycle - start, block, levels, enables) for cycle, block, levels, enables in drives)
    bus.WriteDoubleWord(0x50200000, 0)
    bus.WriteDoubleWord(0x50300000, 0)
    return trace


def mc_compare_connected_pio(first, count, connected=1):
    """Compares a long quantum with a quantum of one cycle, where the order of changes comes from the time. Prints the number of programs, of pin changes and of programs with a difference"""
    changes = 0
    different = []
    for seed in range(first, first + count):
        expected = _run(seed, "0.000000008", False)
        actual = _run(seed, "0.0001", bool(connected))
        changes += len(expected)
        if expected != actual:
            different.append(seed)
            if len(different) == 1:
                i = next((n for n, (a, b) in enumerate(zip(expected, actual)) if a != b), min(len(expected), len(actual)))
                print("seed %d, change %d: %s expected, %s got" % (seed, i, expected[i:i + 3], actual[i:i + 3]))
    print("%d programs, %d changes, %d different" % (count, changes, len(different)))


def _checksum(seed):
    trace = _run(seed, "0.0001", True)
    text = " ".join("%d,%d,%x,%x" % change for change in trace)
    return "%d %d %08x" % (seed, len(trace), zlib.crc32(text.encode()) & 0xffffffff)


def mc_write_pio_traces(path, count):
    """Stores the number of pin changes and the checksum of all of them, for every program"""
    with open(path, "w") as output:
        for seed in range(count):
            output.write(_checksum(seed) + "\n")


def mc_check_pio_traces(path):
    """Compares with the stored traces, prints the number of programs and of those with a difference"""
    with open(path) as stored:
        expected = stored.read().splitlines()
    different = [line for seed, line in enumerate(expected) if _checksum(seed) != line]
    if different:
        print("first different, seed, changes and checksum: " + different[0])
    print("%d programs, %d different" % (len(expected), len(different)))
