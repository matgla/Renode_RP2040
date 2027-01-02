# Monitor commands for pio_rp2350.robot
import random

CTRL, FSTAT, FDEBUG, FLEVEL, TXF, RXF, IRQ, IRQ_FORCE = 0x00, 0x04, 0x08, 0x0c, 0x10, 0x20, 0x30, 0x34
PADOUT, PADOE, CFGINFO, INSTR_MEM = 0x3c, 0x40, 0x44, 0x48
CLKDIV, EXECCTRL, SHIFTCTRL, ADDR, INSTR, PINCTRL = 0xc8, 0xcc, 0xd0, 0xd4, 0xd8, 0xdc
PUTGET, GPIOBASE, INTR, IRQ0_INTE, IRQ0_INTS = 0x128, 0x168, 0x16c, 0x170, 0x178
XOR, SET, CLEAR = 0x1000, 0x2000, 0x3000
PUT, GET = 1 << 15, 1 << 14

NOP = 0xa042
PUSH = 0x8020
PULL = 0x80a0
PREV, NEXT = 0x08, 0x18


def _bus():
    return monitor.Machine["sysbus"]


def _write(block, offset, value):
    _bus().WriteDoubleWord(0x50200000 + 0x100000 * block + offset, value)


def _read(block, offset):
    return int(_bus().ReadDoubleWord(0x50200000 + 0x100000 * block + offset))


def _wait(us=1):
    monitor.Parse('emulation RunFor "%.9f"' % (us * 1e-6))


def _reset(pins=range(30), block=0):
    for i in range(3):
        pio = monitor.Machine["sysbus.pio%d" % i]
        pio.Reset()
        pio.Frequency = 125000000
    for pin in pins:
        _select(pin, block)


def _select(pin, block):
    _bus().WriteDoubleWord(0x40038004 + 4 * pin, 0x56)      # input enabled, pull down, not isolated
    _bus().WriteDoubleWord(0x40028004 + 8 * pin, 6 + block)


def _load(block, program, sm=0, at=0, pinctrl=0, execctrl=0, shiftctrl=0, divider=1):
    for i, instruction in enumerate(program):
        _write(block, INSTR_MEM + 4 * (at + i), instruction)
    r = 0x18 * sm
    _write(block, CLKDIV + r, divider << 16)
    _write(block, EXECCTRL + r, execctrl | (at + len(program) - 1) << 12 | at << 7)
    _write(block, SHIFTCTRL + r, shiftctrl)
    _write(block, PINCTRL + r, pinctrl)
    _write(block, INSTR + r, at)
    _wait()


def _execute(block, instruction, sm=0):
    _write(block, INSTR + 0x18 * sm, instruction)
    _wait(0.1)


def _show(*values):
    print(" ".join("0x%x" % v if isinstance(v, (int, long)) else str(v) for v in values))


def mc_registers():
    """CFGINFO, FSTAT, INTR, GPIOBASE after the reset, then GPIOBASE with all bits written"""
    _reset()
    first = [_read(2, r) for r in (CFGINFO, FSTAT, INTR, GPIOBASE)]
    _write(2, GPIOBASE, 0xffffffff)
    _show(*(first + [_read(2, GPIOBASE)]))


def mc_flag_interrupts(block):
    """INTR and the interrupt line for each of the 8 flags"""
    _reset()
    line = monitor.Machine["sysbus.pio%d" % block].IRQ0
    result = []
    for flag in range(8):
        _write(block, IRQ0_INTE, 1 << (8 + flag))
        _execute(block, 0xc000 | flag)                      # irq set flag
        result.append(_read(block, INTR) >> 8 if line.IsSet and _read(block, IRQ0_INTS) == 1 << (8 + flag) else "no")
        _write(block, IRQ, 0xff)
        if line.IsSet:
            result.append("stuck")
    _show(*result)


def mc_put():
    """mov rxfifo[], isr: entries written with an index and with Y, read by the processor. FSTAT, FLEVEL and writes by the processor"""
    _reset()
    _load(0, [0], shiftctrl=PUT)
    for i, value in enumerate((3, 5, 9, 17)):
        _execute(0, 0xe020 | value)                         # set x, value
        _execute(0, 0xa0c1)                                 # mov isr, x
        if i < 2:
            _execute(0, 0x8018 | i)                         # mov rxfifo[i], isr
        else:
            _execute(0, 0xe044 | i)                         # set y, 4 + i: only 2 bits count
            _execute(0, 0x8010)                             # mov rxfifo[y], isr
    _write(0, PUTGET, 0x1234)
    _show(*([_read(0, PUTGET + 4 * i) for i in range(4)] + [_read(0, FSTAT) & 0x01010101, _read(0, FLEVEL)]))


def mc_get():
    """mov osr, rxfifo[]: entries written by the processor of state machine 1"""
    _reset()
    _load(0, [0], sm=1, shiftctrl=GET)
    _load(0, [0x80a0], sm=0)
    values = [0x11111111, 0x22222222, 0x33333333, 0x44444444]
    for i, value in enumerate(values):
        _write(0, PUTGET + 0x10 + 4 * i, value)
    _write(0, PINCTRL + 0x18, 32 << 20)
    result = []
    for i in range(4):
        _execute(0, 0x8098 | i, 1)                          # mov osr, rxfifo[i]
        _execute(0, 0x6000, 1)                              # out pins, 32
        result.append(_read(0, PADOUT))
    _execute(0, 0xe042, 1)                                  # set y, 2
    _execute(0, 0x8090, 1)                                  # mov osr, rxfifo[y]
    _execute(0, 0x6000, 1)
    _show(*(result + [_read(0, PADOUT)]))


def _push(value):
    _execute(0, 0xe020 | value)                             # set x, value
    _execute(0, 0xa0c1)                                     # mov isr, x
    _execute(0, PUSH)


def _entries():
    _write(0, SHIFTCTRL, PUT)
    return [_read(0, PUTGET + 4 * i) for i in range(4)]


def _set_entries():
    _write(0, SHIFTCTRL, GET)
    for i in range(4):
        _write(0, PUTGET + 4 * i, 0x40 + i)


def mc_storage():
    """Entries after 6 words of which 3 are read, after one more word, after 6 words with FJOIN_RX and with FJOIN_TX"""
    _reset()
    _load(0, [0])
    _set_entries()
    _write(0, SHIFTCTRL, 0)
    for i in range(1, 7):
        _push(i)
        if 2 < i < 6:
            _read(0, RXF)
    result = _entries()
    _write(0, SHIFTCTRL, 0)
    _push(9)
    result += _entries()
    _write(0, SHIFTCTRL, 1 << 31)
    for i in range(1, 7):
        _push(16 + i)
    result += _entries()
    _set_entries()
    _write(0, SHIFTCTRL, 1 << 30)
    for i in range(1, 7):
        _write(0, TXF, 0x50 + i)
    _show(*(result + _entries()))


def mc_push_to_entries(mode):
    """PUSH of 6 words with FJOIN bits: FSTAT of the RX FIFO, FLEVEL, RXSTALL, stalled, RXF0, entries"""
    _reset()
    _load(0, [0])
    _set_entries()
    _write(0, SHIFTCTRL, mode)
    _write(0, FDEBUG, 0xffffffff)
    for i in range(1, 7):
        _push(i)
    _show(*([_read(0, FSTAT) & 0x101, _read(0, FLEVEL), _read(0, FDEBUG) & 1, _read(0, EXECCTRL) >> 31, _read(0, RXF)] + _entries()))


def mc_read_entries(mode, y):
    """Entries as the processor reads them"""
    _reset()
    _load(0, [0])
    _set_entries()
    _write(0, SHIFTCTRL, mode)
    _execute(0, 0xe040 | y)                                 # set y
    _show(*[_read(0, PUTGET + 4 * i) for i in range(4)])


def mc_inline_out_en():
    """Enables after MOV PINDIRS and OUT PINDIRS, levels after MOV PINS and OUT PINS of 2 and of 3. Bit 0 is the enable, all are 1 before"""
    _reset()
    _load(0, [0], pinctrl=4 << 26 | 4 << 20, execctrl=1 << 18)
    _write(0, SHIFTCTRL, 1 << 19)
    result = []
    for instruction, offset in ((0xa061, PADOE), (0x6084, PADOE), (0xa001, PADOUT), (0x6004, PADOUT)):
        for value in (2, 3):
            for i in (0xe08f, 0xe00f, 0xe020 | value, 0x8080, instruction):  # set pindirs, set pins, set x, pull noblock
                _execute(0, i)
            result.append(_read(0, offset))
    _show(*result)


def mc_join_bits():
    """FJOIN bits after FJOIN_RX and FJOIN_TX are written alone and together with FJOIN_RX_PUT or FJOIN_RX_GET"""
    _reset()
    result = []
    for value in (1 << 31, 1 << 31 | PUT, 1 << 30 | GET, PUT | GET):
        _write(0, SHIFTCTRL, value)
        result.append(_read(0, SHIFTCTRL))
    _show(*result)


def mc_in_count():
    """IN PINS, MOV from PINS and WAIT PIN with IN_COUNT of 5 and all of 8 pins high, IN base 2"""
    _reset()
    _load(0, [NOP], pinctrl=8 << 20 | 2 << 15, shiftctrl=5)
    _execute(0, 0xa08b)                                     # mov exec, ~null: jmp, nothing
    _write(0, PINCTRL, 10 << 20 | 2 << 15)
    _execute(0, 0xa06b)                                     # mov pindirs, ~null
    _execute(0, 0xa00b)                                     # mov pins, ~null
    _execute(0, 0xa0c3)                                     # mov isr, null
    _execute(0, 0x4008)                                     # in pins, 8
    _execute(0, PUSH)
    _execute(0, 0xa0c0)                                     # mov isr, pins
    _execute(0, PUSH)
    result = [_read(0, RXF), _read(0, RXF)]
    for pin in (4, 5):
        _execute(0, 0x20a0 | pin)                           # wait 1 pin
        result.append(_read(0, EXECCTRL) >> 31)
    _show(*result)


def mc_mov_pindirs():
    """Output enables after MOV PINDIRS from X = 21, inverted and reversed, with 5 OUT pins from GPIO3"""
    _reset()
    _load(0, [NOP], pinctrl=5 << 20 | 3)
    _execute(0, 0xe035)                                     # set x, 21
    result = []
    for instruction in (0xa061, 0xa069, 0xa071):
        _execute(0, instruction)
        result.append(_read(0, PADOE))
    _show(*result)


def mc_wait_jmppin():
    """Which of GPIO30, 31, 0 and 1 WAIT 1 JMPPIN + 0..3 waits for, with JMP_PIN = 30 (input levels come from outside of the chip)"""
    _reset()
    _load(0, [NOP], execctrl=30 << 24)
    result = []
    for pin in (0, 1):
        for other in (0, 1):
            _execute(0, 0x20e0 | 2 + other)                 # wait 1 jmppin + 2, 3
            stalled = _read(0, EXECCTRL) >> 31
            monitor.Machine["sysbus.gpio"].OnGPIO(pin, True)
            _wait(0.1)
            result.append("%d%d" % (stalled, _read(0, EXECCTRL) >> 31))
            monitor.Machine["sysbus.gpio"].OnGPIO(pin, False)
            _write(0, CTRL, 0x10)
            _wait(0.1)
    print(" ".join(result))


def mc_neighbour_flags(block):
    """Flags of all blocks after IRQ PREV SET 1, IRQ NEXT SET 2 and IRQ SET 3 in a block, then after they are cleared"""
    _reset()
    for instruction in (0xc000 | PREV | 1, 0xc000 | NEXT | 2, 0xc003):
        _execute(block, instruction)
    result = [_read(i, IRQ) for i in range(3)]
    for instruction in (0xc040 | PREV | 1, 0x20c0 | NEXT | 2, 0x20c3): # irq prev clear 1, wait 1 irq next 2, wait 1 irq 3
        _execute(block, instruction)
    _show(*(result + [_read(i, IRQ) for i in range(3)]))


def mc_status_flag(block):
    """MOV from STATUS with STATUS_SEL = IRQ: flag 6 of this, of the previous and of the next block, set in each of the blocks"""
    _reset()
    result = []
    for source in (0, 1, 2):
        _write(block, EXECCTRL, 2 << 5 | source << 3 | 6)
        seen = ""
        for other in range(3):
            _write(other, IRQ_FORCE, 1 << 6)
            _wait(0.1)
            _execute(block, 0xa0c5)                         # mov isr, status
            _execute(block, PUSH)
            seen += "1" if _read(block, RXF) == 0xffffffff else "0"
            _write(other, IRQ, 1 << 6)
            _wait(0.1)
        result.append(seen)
    print(" ".join(result))


def mc_gpio_base():
    """GPIO levels (from SIO) with one program at GPIOBASE 0 and 16, then what IN PINS reads"""
    _reset()
    gpio = monitor.Machine["sysbus.gpio"]
    result = []
    _load(0, [NOP], pinctrl=3 << 26 | 2 << 5 | 2 << 15)
    _execute(0, 0xe087)                                     # set pindirs, 7
    _execute(0, 0xe005)                                     # set pins, 5
    result.append(int(gpio.GetGpioStateBitmap()))
    _write(0, GPIOBASE, 16)
    _wait(0.1)
    result.append(int(gpio.GetGpioStateBitmap()))
    _execute(0, 0xa0c0)                                     # mov isr, pins
    _execute(0, PUSH)
    result.append(_read(0, RXF) & 7)
    _write(0, GPIOBASE, 0)
    _wait(0.1)
    result.append(int(gpio.GetGpioStateBitmap()))
    _show(*result)


drives = []


def _on_drive(block, cycle, levels, enables):
    drives.append((int(cycle), int(block), int(levels), int(enables)))


def mc_neighbour_start(block):
    """Blocks toggle a pin each and are started, restarted or stopped by one write to CTRL of a block.
    Prints how many cycles the first edges are apart, then the enabled state machines after a stop"""
    _reset([])
    for i in range(3):
        _select(i, i)
        _load(i, [0xe001, 0xe000], pinctrl=1 << 26 | i << 5, divider=10)
        _execute(i, 0xe081)
    pins = monitor.Machine["sysbus.pio0"].Pins
    del drives[:]
    pins.Driven += _on_drive
    # Enable state machine 0 in this block and in both neighbours, restart their dividers
    _write(block, CTRL, 1 << 26 | 1 << 24 | 1 << 20 | 1 << 16 | 1 << 8 | 1)
    _wait(1)
    pins.Driven -= _on_drive
    first = [min(c for c, b, levels, _ in drives if b == i and levels) for i in range(3)]
    enabled = [_read(i, CTRL) for i in range(3)]
    _write(block, CTRL + SET, 1 << 25 | 1 << 24 | 1 << 20)   # disable wins, only in the next block
    print("%s %s %s" % ([c - first[block] for c in first], enabled, [_read(i, CTRL) for i in range(3)]))


def mc_forced_irq_wakes():
    """ADDR of a state machine that waits for a flag, before and after another one sets it with an instruction written to SMx_INSTR"""
    _reset()
    _load(0, [0x20c0, 0x0001], sm=0)                         # wait 1 irq 0 / jmp 1
    _write(0, CTRL, 1)
    _wait(0.1)
    before = _read(0, ADDR)
    _write(0, INSTR + 0x18, 0xc000)
    _wait(0.1)
    _show(before, _read(0, ADDR))


OUT_NULL, AUTOPULL = 0x6060, 1 << 17


def _stalled(instruction, threshold, divider=1000):
    """State machine 0 is stalled, the OSR is full and the TX FIFO is empty"""
    _reset()
    _load(0, [instruction, 0x0001], shiftctrl=AUTOPULL | (threshold & 31) << 25, divider=divider)
    _write(0, TXF, 1)
    _write(0, CTRL, 1)
    _wait(20)


def mc_refill(threshold, *counts):
    """OUT NULL, n written to SMx_INSTR for each n. 2 if the OSR is refilled at once, 1 if in the next cycle of the divider, 0 if not at all"""
    result = []
    for count in counts:
        _stalled(0x20c0, threshold)                          # wait 1 irq 0
        _write(0, TXF, 2)
        _wait(20)
        _write(0, INSTR, OUT_NULL | count & 31)
        at_once = _read(0, FLEVEL) & 15 == 0
        _wait(20)
        result.append(2 if at_once else int(_read(0, FLEVEL) & 15 == 0))
    _show(*result)


def mc_refill_empty():
    """A word arrives while the OSR is empty: TX level at once and after a cycle of the divider"""
    _stalled(0x20c0, 16)
    _write(0, INSTR, OUT_NULL)
    _wait(20)
    _write(0, TXF, 2)
    first = _read(0, FLEVEL) & 15
    _wait(20)
    _show(first, _read(0, FLEVEL) & 15)


def mc_written_instruction_ignores_divider():
    """EXEC_STALLED before and right after the awaited event: WAIT IRQ, PULL, OUT with an empty OSR"""
    result = []
    for instruction, offset, value in ((0x20c1, IRQ_FORCE, 2), (PULL, TXF, 2), (OUT_NULL, TXF, 2)):
        _stalled(0x20c0, 32)
        _write(0, INSTR, OUT_NULL)                           # empties the OSR
        _wait(20)
        _write(0, INSTR, instruction)
        _wait(20)
        result.append(_read(0, EXECCTRL) >> 31)
        _write(0, offset, value)
        result.append(_read(0, EXECCTRL) >> 31)
    _show(*result)


MOV_EXEC_X, OUT_EXEC = 0xa081, 0x60e0


def mc_stalled_exec():
    """PULL and PULL [3] with an empty FIFO: in the program, by MOV EXEC and by OUT EXEC. EXEC_STALLED, then the cycles of the divider
    from the word to the PUSH two instructions later, compared with the first PULL"""
    result = []
    times = []
    for instruction, word in ((PULL, 0), (PULL | 3 << 8, 0), (MOV_EXEC_X, PULL), (MOV_EXEC_X, PULL | 3 << 8), (OUT_EXEC, PULL), (OUT_EXEC, PULL | 3 << 8)):
        _reset()
        # pull / mov x, osr or nop / instruction / mov isr, null / push / jmp 5
        _load(0, [PULL, NOP if instruction == OUT_EXEC else 0xa027, instruction, 0xa0c3, PUSH, 0x0005], divider=1000)
        _write(0, TXF, word)
        _write(0, CTRL, 1)
        _wait(160)
        stalled = _read(0, EXECCTRL) >> 31
        _write(0, CTRL, 0x101)                               # the divider starts again
        _write(0, TXF, 5)
        time = 0
        while _read(0, FSTAT) & 1 << 8 and time < 100:
            _wait(1)
            time += 1
        times.append(time)
        result.append("%d:%d" % (stalled, round((time - times[0]) / 8.0)))
    _show(*result)


def mc_resume_after_irq_wait(threshold, drain):
    """Error handling of pio_i2c of pico-examples: ADDR during IRQ WAIT, after the TX FIFO is drained and after a jump to 8 is written.
    Then the flag is cleared, 0x99 is written to the FIFO and OUT X, 32 at address 8 takes a word"""
    _reset()
    _load(0, [NOP, 0xc020, 0x0002, 0x0003, NOP, NOP, NOP, NOP, 0x6020, 0xa0c1, PUSH, 0x000b], shiftctrl=AUTOPULL | (threshold & 31) << 25)
    _write(0, TXF, 0x10)
    _write(0, CTRL, 1)
    _wait(1)
    for i in range(1, 4):
        _write(0, TXF, i)
    _wait(1)
    result = [_read(0, ADDR)]
    while drain and not _read(0, FSTAT) & 1 << 24:
        _write(0, INSTR, OUT_NULL)                           # no time in between, like the loop of the processor
    result.append(_read(0, ADDR))
    _execute(0, 0x0008)
    result.append(_read(0, ADDR))
    _write(0, IRQ, 1)
    _wait(1)
    _write(0, TXF, 0x99)
    _wait(1)
    _show(*(result + [_read(0, RXF)]))


def mc_move_words(block):
    """DMA from memory to a TX FIFO, the program adds nothing and sends the words back, another channel stores them"""
    _reset()
    _load(block, [PULL, 0xa0c7, PUSH])                       # pull / mov isr, osr / push
    _write(block, CTRL, 1)
    bus = _bus()
    base = 0x50200000 + 0x100000 * block
    for i in range(32):
        bus.WriteDoubleWord(0x20001000 + 4 * i, 0x01010101 * i)
        bus.WriteDoubleWord(0x20002000 + 4 * i, 0xffffffff)
    for channel, source, target, request, increments in ((1, base + RXF, 0x20002000, 8 * block + 4, 1 << 6),
                                                         (0, 0x20001000, base + TXF, 8 * block, 1 << 4)):
        registers = 0x50000000 + 0x40 * channel
        for i, value in enumerate((source, target, 32, request << 17 | channel << 13 | increments | 2 << 2 | 1)):
            bus.WriteDoubleWord(registers + 4 * i, value)
    _wait(20)
    print("%d words" % sum(int(bus.ReadDoubleWord(0x20002000 + 4 * i)) == 0x01010101 * i for i in range(32)))


def _instruction(rng):
    delay = rng.choice((0, 0, 0, 1, 2, 5)) << 8
    kind = rng.randrange(12)
    flag = rng.choice((PREV, NEXT, 0)) | rng.randrange(3)
    if kind < 3:
        return 0xe000 | delay | rng.randrange(8)                                    # set pins
    if kind == 3:
        return 0x2040 | delay | rng.randrange(2) << 7 | flag                        # wait irq
    if kind in (4, 5, 6):
        return 0xc000 | delay | rng.choice((0, 0, 1, 2)) << 5 | flag                # irq set, wait, clear
    if kind == 7:
        return 0xa025 | delay                                                       # mov x, status
    if kind == 8:
        return 0xa001 | delay                                                       # mov pins, x
    if kind == 9:
        return 0x0020 | delay | rng.randrange(8)                                    # jmp !x
    if kind == 10:
        return 0x2000 | delay | rng.randrange(2) << 7 | rng.randrange(9)            # wait gpio
    return 0x00c0 | delay | rng.randrange(8)                                        # jmp pin


def _connected_run(seed, quantum, connected):
    """Three blocks with random programs that use flags and pins of each other, PIOn drives GPIO3n to 3n+2"""
    rng = random.Random(seed)
    _reset([])
    blocks = [monitor.Machine["sysbus.pio%d" % i] for i in range(3)]
    pins = blocks[0].Pins
    pins.ConnectBlocks = connected
    monitor.Parse('emulation SetGlobalQuantum "%s"' % quantum)
    with_pins = rng.randrange(2)
    for i in range(3):
        for pin in range(3):
            _select(3 * i + pin, i)
        _write(i, PINCTRL, 3 << 26 | 3 * i << 5)
        _write(i, INSTR, 0xe087)
        _write(i, INSTR, 0xe000)
    _wait(0.8)
    start = blocks[0].Cycle
    del drives[:]
    pins.Driven += _on_drive
    for i in range(3):
        for address in range(8):
            instruction = _instruction(rng)
            while not with_pins and (instruction >> 5 == 0x2000 >> 5 or instruction & 0xe060 == 0x2000 or instruction & 0xe0e0 == 0x00c0):
                instruction = _instruction(rng)
            _write(i, INSTR_MEM + 4 * address, instruction)
        for sm in range(2):
            r = 0x18 * sm
            _write(i, CLKDIV + r, rng.choice((1, 1, 2, 3)) << 16 | rng.choice((0, 0, 128)) << 8)
            _write(i, EXECCTRL + r, rng.randrange(9) << 24 | 7 << 12 | 2 << 5 | rng.randrange(3) << 3 | rng.randrange(3))
            _write(i, PINCTRL + r, 3 << 26 | 3 * i << 5 | 3 << 20 | 3 * i)
            _write(i, INSTR + r, rng.randrange(8))
    _write(1, CTRL, 7 << 24 & ~(1 << 25) | 3 << 20 | 3 << 16 | 0x303)                # all blocks at once
    _wait(8)
    pins.Driven -= _on_drive
    flags = [_read(i, IRQ) for i in range(3)]
    trace = sorted((cycle - start, block, levels, enables) for cycle, block, levels, enables in drives)
    return trace, flags


def mc_compare_connected_flags(first, count, connected=1):
    """Compares a long quantum with a quantum of one cycle. Prints the number of programs, of pin changes and of programs with a difference"""
    changes = 0
    different = []
    for seed in range(first, first + count):
        expected = _connected_run(seed, "0.000000008", False)
        actual = _connected_run(seed, "0.0001", bool(connected))
        changes += len(expected[0])
        if expected != actual:
            different.append(seed)
            if len(different) == 1:
                i = next((n for n, (a, b) in enumerate(zip(expected[0], actual[0])) if a != b), min(len(expected[0]), len(actual[0])))
                print("seed %d, change %d: %s expected, %s got, flags %s %s" % (seed, i, expected[0][i:i + 3], actual[0][i:i + 3], expected[1], actual[1]))
    print("%d programs, %d changes, %d different" % (count, changes, len(different)))
