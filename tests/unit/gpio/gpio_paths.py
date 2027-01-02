# Monitor commands for the GPIO suites: whole tables of pin settings, compared with the path of a pin written down here
# a second time. Sources: Q2-Q11 of tests/hardware/gpio_questions, measured on RP2350; the ISO latch of the output and the
# RP2040 only bits of STATUS are from the datasheets.
#     output   function -> OUTOVER, OEOVER -> ISO latch -> OD -> pad
#     input    pad -> IE -> INFROMPAD -> INOVER -> function
#     irq      INFROMPAD -> IRQOVER -> INTR -> INTE, INTF -> INTS
# Every command prints "<cases> cases, <different> different", after the first difference.
import itertools
from System.Threading import Thread, ThreadStart

PIN = 7
NULL, SIO = 0x1f, 5
PDE, PUE, IE, OD, ISO = 0x4, 0x8, 0x40, 0x80, 0x100
PULLS = (0, PDE, PUE, PDE | PUE)
LEVEL_LOW, LEVEL_HIGH, EDGE_LOW, EDGE_HIGH = 1, 2, 4, 8
GPIO_IN, GPIO_OUT = 0xd0000004, 0xd0000010


class Chip:
    def __init__(self):
        self.gpio = monitor.Machine["sysbus.gpio"]
        self.bus = monitor.Machine["sysbus"]
        self.rp2350 = "RP2350" in str(self.gpio)
        self.io = 0x40028000 if self.rp2350 else 0x40014000
        self.pads = 0x40038000 if self.rp2350 else 0x4001c000
        self.intr = self.io + (0x230 if self.rp2350 else 0xf0)
        self.bank = 24 if self.rp2350 else 16
        self.out_over, self.oe_over = (12, 14) if self.rp2350 else (8, 12)
        self.gpio_oe = 0xd0000030 if self.rp2350 else 0xd0000020

    def write(self, address, value):
        self.bus.WriteDoubleWord(address, value)

    def read(self, address):
        return int(self.bus.ReadDoubleWord(address))

    def control(self, function, outover=0, oeover=0, inover=0, irqover=0, pin=PIN):
        self.write(self.io + 8 * pin + 4, function | outover << self.out_over | oeover << self.oe_over
                   | inover << 16 | irqover << 28)

    def status(self, pin=PIN):
        return self.read(self.io + 8 * pin)

    def pad(self, value, pin=PIN):
        self.write(self.pads + 4 + 4 * pin, 0x12 | value)

    def sio(self, out, oe, pin=PIN):
        # The order keeps a pin that is being released from driving the new level for a moment
        for address, value in ((GPIO_OUT, out), (self.gpio_oe, oe))[::1 if oe else -1]:
            self.write(address, value << pin)

    def level(self, pin=PIN):
        return int(bool(self.gpio.GetGpioState(pin)))

    def input(self, pin=PIN):
        return self.read(GPIO_IN) >> pin & 1

    def events(self, pin=PIN):
        return self.read(self.intr + pin // 8 * 4) >> pin % 8 * 4 & 0xf

    def clear_edges(self):
        self.write(self.intr, 0xffffffff)

    # kind: 0 INTE, 1 INTF, 2 INTS
    def interrupt(self, core, kind):
        return self.intr + self.bank * (1 + 3 * core + kind)


class Result:
    def __init__(self):
        self.cases = 0
        self.different = 0

    def check(self, case, actual, expected):
        self.cases += 1
        if actual != expected:
            self.different += 1
            if self.different == 1:
                print("%s: %s expected, %s got" % (case, expected, actual))

    def show(self):
        print("%d cases, %d different" % (self.cases, self.different))


def _override(value, level):
    return (level, 1 - level, 0, 1)[value]


def _pulled(pulls, level):
    """Without a pull the model keeps the level (D6), with both the pad does (Q8)"""
    return {PDE: 0, PUE: 1}.get(pulls, level)


def _edges(before, after):
    return 0 if before == after else EDGE_HIGH if after else EDGE_LOW


def _raw(level):
    return LEVEL_HIGH if level else LEVEL_LOW


def mc_gpio_output_table():
    """Function output x OUTOVER x OEOVER x OD: level of the pad and STATUS"""
    chip, result = Chip(), Result()
    for function, out, oe, outover, oeover, od, pull in itertools.product(
            (NULL, SIO), (0, 1), (0, 1), range(4), range(4), (0, OD), (PDE, PUE)):
        chip.sio(out, oe)
        chip.pad(IE | od | pull)
        chip.control(function, outover, oeover)
        from_out, from_oe = (out, oe) if function == SIO else (0, 0)
        to_pad, to_oe = _override(outover, from_out), _override(oeover, from_oe)
        pad = to_pad if to_oe and not od else _pulled(pull, None)
        status = to_pad << 9 | to_oe << 13 | pad << 17 | pad << 26
        if not chip.rp2350:
            status |= from_out << 8 | from_oe << 12 | pad << 19 | pad << 24
        case = "function %d out %d oe %d outover %d oeover %d od %d pull %d" % (function, out, oe, outover, oeover, od, pull)
        result.check(case, (chip.level(), hex(chip.status())), (pad, hex(status)))
    result.show()


def mc_gpio_input_table():
    """Level of the pad x IE x INOVER x IRQOVER: GPIO_IN, INTR, INTS and the interrupt of both cores"""
    chip, result = Chip(), Result()
    lines = (chip.gpio.IRQ0, chip.gpio.IRQ1)
    for pad, ie, inover, irqover, events in itertools.product((0, 1), (0, IE), range(4), range(4), (LEVEL_LOW, LEVEL_HIGH)):
        # Each core enables the other level, so one of them always has the interrupt
        enabled = (events, (LEVEL_LOW | LEVEL_HIGH) ^ events)
        chip.pad(ie)
        chip.gpio.OnGPIO(PIN, bool(pad))
        chip.control(SIO, 0, 0, inover, irqover)
        for core in (0, 1):
            chip.write(chip.interrupt(core, 0), enabled[core] << 4 * PIN)
        chip.clear_edges()
        from_pad = 1 if pad and ie else 0
        raw = _raw(_override(irqover, from_pad))
        actual = [chip.level(), chip.input(), chip.events()]
        expected = [pad, _override(inover, from_pad), raw]
        for core in (0, 1):
            actual += [chip.read(chip.interrupt(core, 2)) >> 4 * PIN, bool(lines[core].IsSet)]
            expected += [raw & enabled[core], bool(raw & enabled[core])]
        result.check("pad %d ie %d inover %d irqover %d inte %s" % (pad, ie, inover, irqover, enabled), actual, expected)
    result.show()


def mc_gpio_edge_table():
    """Every change of one of IE, IRQOVER, INOVER and the pad: an edge only when the level after IRQOVER changes"""
    chip, result = Chip(), Result()
    values = ((0, 1), (0, IE), range(4), range(4))

    def apply(pad, ie, irqover, inover):
        chip.gpio.OnGPIO(PIN, bool(pad))
        chip.pad(ie)
        chip.control(SIO, 0, 0, inover, irqover)

    def interrupt_level(pad, ie, irqover, inover):
        return _override(irqover, 1 if pad and ie else 0)

    for state in itertools.product(*values):
        for field in range(4):
            for value in values[field]:
                changed = state[:field] + (value,) + state[field + 1:]
                apply(*state)
                chip.clear_edges()
                apply(*changed)
                before, after = interrupt_level(*state), interrupt_level(*changed)
                result.check("pad, ie, irqover, inover %s -> %s" % (state, changed), chip.events(),
                             _raw(after) | _edges(before, after))
    result.show()


def mc_gpio_pull_table():
    """All changes between no pull, up, down and both, on a released pin that was low or high"""
    chip, result = Chip(), Result()
    for level, before, after in itertools.product((0, 1), PULLS, PULLS):
        chip.pad(IE | before)
        chip.sio(level, 1)
        chip.control(SIO)
        chip.sio(level, 0)
        first = _pulled(before, level)
        chip.clear_edges()
        case = "level %d pulls %d -> %d" % (level, before, after)
        result.check(case + ", before", (chip.level(), chip.events()), (first, _raw(first)))
        chip.pad(IE | after)
        second = _pulled(after, first)
        result.check(case, (chip.level(), chip.events()), (second, _raw(second) | _edges(first, second)))
    result.show()


def mc_gpio_isolation_table():
    """RP2350: output, output enable, pulls and IE change while ISO = 1. Nothing is seen until ISO = 0, then all at once"""
    chip, result = Chip(), Result()
    changes = []
    chip.gpio.GetGpio(PIN).AddStateChangedHook(lambda level: changes.append(int(bool(level))))
    states = list(itertools.product((0, 1), (0, 1), PULLS, (0, IE)))
    # together: the pad fields change in the write that clears ISO
    for before, after, together in itertools.product(states, states, (False, True)):
        out, oe, pulls, ie = before
        # A known low level, for the states that keep it
        chip.pad(IE)
        chip.control(SIO)
        chip.sio(0, 1)
        chip.pad(ie | pulls)
        chip.sio(out, oe)
        level = out if oe else _pulled(pulls, 0)
        seen = 1 if level and ie else 0
        chip.pad(ie | pulls | ISO)
        chip.clear_edges()
        del changes[:]
        new_out, new_oe, new_pulls, new_ie = after
        chip.sio(new_out, new_oe)
        if not together:
            chip.pad(new_ie | new_pulls | ISO)
        case = "out, oe, pulls, ie %s -> %s, together %s" % (before, after, together)
        result.check(case + ", isolated", (chip.level(), chip.input(), chip.events(), list(changes)),
                     (level, seen, _raw(seen), []))
        chip.pad(new_ie | new_pulls)
        new_level = new_out if new_oe else _pulled(new_pulls, level)
        new_seen = 1 if new_level and new_ie else 0
        result.check(case, (chip.level(), chip.input(), chip.events(), list(changes)),
                     (new_level, new_seen, _raw(new_seen) | _edges(seen, new_seen), [] if level == new_level else [new_level]))
    result.show()


def mc_gpio_output_over_device():
    """A device has driven the pin high. An output that starts to drive takes the pin over, whatever enables it"""
    chip, result = Chip(), Result()

    def start(pad, oeover=0):
        chip.control(NULL)
        chip.pad(pad)
        chip.sio(0, 1)
        chip.gpio.OnGPIO(PIN, True)
        chip.control(SIO, 0, oeover)
        return chip.level()

    before = start(IE, 2)
    chip.control(SIO)
    result.check("OEOVER", (before, chip.level()), (1, 0))
    before = start(IE | OD)
    chip.pad(IE)
    result.check("OD", (before, chip.level()), (1, 0))
    if chip.rp2350:
        before = start(IE | ISO)
        chip.pad(IE)
        result.check("ISO", (before, chip.level()), (1, 0))
    result.show()


def _program_pio(chip, block, program, control, pinctrl, divider=1):
    base = 0x50200000 + block * 0x100000
    chip.write(base, 0)
    for address, instruction in enumerate(program):
        chip.write(base + 0x48 + 4 * address, instruction)
    chip.write(base + 0xc8, divider << 16)
    chip.write(base + 0xcc, len(program) - 1 << 12)
    chip.write(base + 0xdc, pinctrl)
    for instruction in control:
        chip.write(base + 0xd8, instruction)


def mc_gpio_pio_race():
    """A PIO toggles a pin, while another thread changes INTE of it. Every edge has to be in INTR (G9)"""
    chip, result = Chip(), Result()
    edge = (EDGE_LOW | EDGE_HIGH) << 4 * PIN
    inte = chip.interrupt(0, 0)
    chip.pad(IE)
    monitor.Machine["sysbus.pio0"].Frequency = 125000000
    # set pins, 1 [3] / set pins, 0 [3]: a period of 8 cycles
    _program_pio(chip, 0, (0xe301, 0xe300), (0xe081, 0), 1 << 26 | PIN << 5)
    chip.control(6)
    monitor.Parse('emulation RunFor "0.00001"')
    chip.write(0x50200000, 1)
    monitor.Parse('emulation RunFor "0.00001"')
    stop = [False]
    writes = [0, 0]

    def core():
        # The pin gets watched and unwatched, its neighbour keeps its own bit
        while not stop[0]:
            chip.write(inte + 0x2000, edge | 1)
            chip.write(inte + 0x3000, edge)
            writes[0] += 1
            if chip.read(inte) != 1:
                writes[1] += 1

    thread = Thread(ThreadStart(core))
    thread.Start()
    try:
        for i in range(300):
            chip.clear_edges()
            monitor.Parse('emulation RunFor "0.000001"')
            result.check("run %d" % i, chip.events() & (EDGE_LOW | EDGE_HIGH), EDGE_LOW | EDGE_HIGH)
    finally:
        stop[0] = True
        thread.Join()
    result.check("INTE written in a loop, at least once per run", writes[0] >= 300, True)
    result.check("INTE lost", writes[1], 0)
    result.show()


def mc_gpio_pio_reads_inverted_pin():
    """PIO0 changes GPIO2, PIO1 waits for it and answers on GPIO3. With INOVER it sees the other level in the same cycle"""
    chip, result = Chip(), Result()
    blocks = [monitor.Machine["sysbus.pio%d" % i] for i in (0, 1)]
    for quantum in ("0.0001", "0.000000008"):
        monitor.Parse('emulation SetGlobalQuantum "%s"' % quantum)
        for level, inover in itertools.product((0, 1), range(4)):
            for block in blocks:
                block.Reset()
                block.Frequency = 125000000
            for pin in (2, 3):
                chip.pad(IE, pin)
            chip.control(6, inover=inover, pin=2)
            chip.control(7, pin=3)
            # set pins, !level [31] / set pins, level / jmp 2
            _program_pio(chip, 0, (0xff00 | 1 - level, 0xe000 | level, 2), (0xe081, 0xe000 | 1 - level, 0), 1 << 26 | 2 << 5)
            # wait !seen gpio 2 / wait seen gpio 2 / set pins, 1 / jmp 3
            seen = _override(inover, level)
            _program_pio(chip, 1, (0x2002 | (1 - seen) << 7, 0x2002 | seen << 7, 0xe001, 3), (0xe081, 0xe000, 0), 1 << 26 | 3 << 5)
            monitor.Parse('emulation RunFor "0.000001"')
            drives = []

            def on_drive(block, cycle, levels, enables):
                drives.append((int(block), int(cycle), int(levels) >> 2 + int(block) & 1))

            pins = blocks[0].Pins
            pins.Driven += on_drive
            chip.write(0x50300000, 1)
            chip.write(0x50200000, 1)
            monitor.Parse('emulation RunFor "0.000002"')
            pins.Driven -= on_drive
            case = "quantum %s level %d inover %d" % (quantum, level, inover)
            answers = [cycle for block, cycle, value in drives if block == 1 and value == 1]
            if inover >= 2:
                # The forced level never changes, one of both waits does not end
                result.check(case, answers, [])
                continue
            changes = [cycle for block, cycle, value in drives if block == 0 and value == level]
            # WAIT GPIO sees a pin 3 cycles after its change (tests/unit/pio/pio_input_latency.robot), SET follows
            result.check(case, [b - a for a, b in zip(changes, answers)], [4])
    result.show()


def _dump(chip):
    """All registers of IO_BANK0 and PADS_BANK0, the inputs of SIO and the levels of the pads"""
    registers = [chip.read(chip.io + offset) for offset in range(0, chip.intr - chip.io + 10 * chip.bank, 4)]
    registers += [chip.read(chip.pads + offset) for offset in range(0, 0xcc if chip.rp2350 else 0x84, 4)]
    registers.append(chip.read(GPIO_IN))
    registers += [chip.level(pin) for pin in range(30)]
    registers += [int(bool(chip.gpio.IRQ0.IsSet)), int(bool(chip.gpio.IRQ1.IsSet))]
    return registers


stored = []


def mc_gpio_store():
    stored[:] = _dump(Chip())
    print("%d values" % len(stored))


def mc_gpio_compare():
    """Compares all registers and levels with those of gpio_store"""
    result = Result()
    for i, (actual, expected) in enumerate(zip(_dump(Chip()), stored)):
        result.check("value %d" % i, hex(actual), hex(expected))
    result.show()


USED = (0, 1, 2, 3, 6, 7, 8, 9)


def mc_gpio_use_all_stages():
    """GPIO0-3 and 6-9 (4 and 5 are looped back on RP2040): driven by SIO, a device, overrides and pulls, with edges, enabled and forced interrupts and, on RP2350, ISO"""
    chip = Chip()
    for pin in USED:
        chip.pad(IE, pin)
    chip.write(GPIO_OUT, 0x45)
    chip.write(chip.gpio_oe, 0x47)
    chip.control(SIO, pin=0)
    chip.control(SIO, outover=1, pin=1)                         # driven high by OUTOVER
    chip.control(SIO, inover=1, irqover=1, pin=2)               # high, both inputs see 0
    chip.gpio.OnGPIO(3, True)
    chip.control(SIO, irqover=3, pin=8)
    chip.pad(IE | PUE, 8)
    chip.pad(IE | PUE, 9)
    chip.pad(IE | PUE | PDE, 9)                                 # bus keeper, high
    chip.control(SIO, pin=6)
    chip.pad(IE | OD | PDE, 6)                                  # OD wins over the output
    chip.control(SIO, oeover=3, outover=3, pin=7)
    if chip.rp2350:
        chip.pad(IE | ISO, 0)
        chip.pad(IE | PUE | ISO, 7)
        chip.write(GPIO_OUT, 0x44)                              # GPIO0 stays high
        chip.control(SIO, pin=7)                                # so does GPIO7
        chip.pad(PDE | ISO, 7)
    chip.write(chip.interrupt(0, 0), 0x8000)                    # EDGE_HIGH of GPIO3
    chip.write(chip.interrupt(1, 1), 0x1)
    chip.write(chip.interrupt(2, 0), 0x20000)
    print(" ".join(str(chip.level(pin)) for pin in USED))


def mc_gpio_continue():
    """The state of gpio_use_all_stages still works: latches open, interrupts are cleared, a device and the overrides act"""
    chip, result = Chip(), Result()
    if chip.rp2350:
        result.check("GPIO0 and GPIO7 isolated", (chip.level(0), chip.level(7)), (1, 1))
        chip.pad(IE, 0)
        chip.pad(PDE, 7)
        result.check("ISO = 0", (chip.level(0), chip.level(7)), (0, 0))
    result.check("IRQ0", bool(chip.gpio.IRQ0.IsSet), True)
    chip.clear_edges()
    result.check("IRQ0 cleared", bool(chip.gpio.IRQ0.IsSet), False)
    chip.gpio.OnGPIO(3, False)
    chip.gpio.OnGPIO(3, True)
    result.check("edge of the device", (bool(chip.gpio.IRQ0.IsSet), chip.events(3)), (True, LEVEL_HIGH | EDGE_LOW | EDGE_HIGH))
    chip.write(GPIO_OUT, 0x42)
    result.check("OUTOVER and INOVER", (chip.level(1), chip.level(2), chip.input(2), chip.events(2)), (0, 0, 1, LEVEL_HIGH | EDGE_HIGH))
    result.check("bus keeper", chip.level(9), 1)
    chip.pad(IE | PDE, 9)
    result.check("pull-down", chip.level(9), 0)
    chip.pad(IE | PDE, 6)
    result.check("OD = 0", chip.level(6), 1)
    result.show()
