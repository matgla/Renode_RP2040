# Monitor commands for pio_sticky.robot. The cases are the ones of tests/hardware/pio_sticky_questions: SM0 writes 5 with OUT_STICKY,
# then SM1 writes 10 to the same pins

PIO0 = 0x50200000
CTRL, TXF, PADOUT, PADOE, INSTR_MEM = 0x00, 0x10, 0x3c, 0x40, 0x48
CLKDIV, EXECCTRL, INSTR, PINCTRL = 0xc8, 0xcc, 0xd8, 0xdc

STICKY, WRAP, INLINE, SIDE_PINDIR = 1 << 17, 31 << 12, 1 << 18 | 31 << 19, 1 << 29
PINS, SIDE_1 = 4 << 26 | 4 << 20, 1 << 29
PULL, MOV_X_OSR, NOP = 0x80a0, 0xa027, 0xa042
MOV_PINS_X, MOV_DIRS_X, OUT_PINS, OUT_DIRS = 0xa001, 0xa061, 0x6000, 0x6080
ON = 1 << 31


def _set_pins(value):
    return 0xe000 | value


def _set_dirs(value):
    return 0xe080 | value


def _write(offset, value, sm=0):
    monitor.Machine["sysbus"].WriteDoubleWord(PIO0 + offset + (0x18 * sm if offset >= CLKDIV else 0), value)


def _read(offset):
    return int(monitor.Machine["sysbus"].ReadDoubleWord(PIO0 + offset))


def _cycles(count):
    monitor.Parse('emulation RunFor "%.9f"' % (count * 1e-8))


def _run(sm, instruction):
    _write(INSTR, instruction, sm)
    _cycles(20)


def _load(sm, value):
    _write(TXF + 4 * sm, value)
    _run(sm, PULL)
    _run(sm, MOV_X_OSR)


def _other(instruction, register=PADOUT):
    _run(1, instruction)
    return _read(register)


def _start(enabled=1, control=STICKY):
    pio = monitor.Machine["sysbus.pio0"]
    pio.Reset()
    pio.Frequency = 100000000
    for sm in range(2):
        _write(PINCTRL, PINS, sm)
    _write(INSTR_MEM, 0)                                    # jmp 0
    _write(EXECCTRL, WRAP | control)
    _write(CTRL, enabled)
    _cycles(20)


def _print(values):
    print(" ".join("%x" % v for v in values))


def mc_sticky_states():
    """SM0 stopped, running, stalled, with divider 1000, without OUT_STICKY"""
    result = []
    for enabled, divider, first, control in ((0, 1, 0, STICKY), (1, 1, 0, STICKY), (1, 1, PULL, STICKY), (1, 1000, 0, STICKY), (1, 1, 0, 0)):
        _start(0, control)
        _write(INSTR_MEM, first)
        _write(CLKDIV, divider << 16)
        _write(CTRL, enabled)
        _cycles(20)
        _run(0, _set_pins(5))
        result.append(_other(_set_pins(10)))
    _print(result)


def mc_sticky_instructions():
    """PADOUT after SET, MOV, OUT and a side-set of SM0, then PADOE after the same with directions"""
    result = []
    for register, other, instructions in ((PADOUT, _set_pins(10), (_set_pins(5), MOV_PINS_X, OUT_PINS, NOP | 1 << 12)),
                                          (PADOE, _set_dirs(10), (_set_dirs(5), MOV_DIRS_X, OUT_DIRS, NOP | 1 << 12))):
        for instruction in instructions:
            _start(1, STICKY | (SIDE_PINDIR if register == PADOE else 0))
            _load(0, 5)
            if instruction == NOP | 1 << 12:
                _write(PINCTRL, PINS | SIDE_1)
            _run(0, instruction)
            result.append(_other(other, register))
    _print(result)


def mc_sticky_last_write():
    """Two writes: pins and directions, directions and pins, GPIO0-1 and GPIO4-5, the other order. Then SET X"""
    result = []
    for writes in ((_set_pins(5), _set_dirs(3)), (_set_dirs(3), _set_pins(5))):
        _start()
        for instruction in writes:
            _run(0, instruction)
        result += [_other(_set_pins(10)), _other(_set_dirs(12), PADOE)]
    for writes in ((_set_pins(3), OUT_PINS), (MOV_PINS_X, _set_pins(3))):
        _start()
        _write(PINCTRL, 2 << 26 | 2 << 20 | 4)
        _write(PINCTRL, 8 << 20, 1)
        _load(0, 3)
        for instruction in writes:
            _run(0, instruction)
        _load(1, 0)
        result.append(_other(MOV_PINS_X))
    _start()
    _run(0, _set_pins(5))
    _run(1, _set_pins(10))
    _run(0, 0xe021)                                         # set x, 1
    result.append(_read(PADOUT))
    _print(result)


def mc_sticky_inline():
    """INLINE_OUT_EN: an enabled write, a not enabled one, SM1 writes again. SET, then a not enabled write. The first for directions"""
    _start(1, STICKY | INLINE)
    _load(0, ON | 5)
    _run(0, MOV_PINS_X)
    result = [_other(_set_pins(10))]
    _load(0, 3)
    _run(0, MOV_PINS_X)
    result += [_read(PADOUT), _other(_set_pins(9))]
    _start(1, STICKY | INLINE)
    _load(0, 3)
    _run(0, _set_pins(5))
    result.append(_other(_set_pins(10)))
    _run(0, MOV_PINS_X)
    result.append(_other(_set_pins(9)))
    _start(1, STICKY | INLINE)
    _load(0, ON | 5)
    _run(0, MOV_DIRS_X)
    result.append(_other(_set_dirs(10), PADOE))
    _load(0, 3)
    _run(0, MOV_DIRS_X)
    result.append(_other(_set_dirs(9), PADOE))
    _print(result)


def mc_sticky_registers():
    """OUT_STICKY cleared, set again. Set after the write. PINCTRL moved to GPIO8, SM1 writes 0. SM_RESTART. CLKDIV_RESTART. Stopped"""
    _start()
    _run(0, _set_pins(5))
    _write(EXECCTRL, WRAP)
    result = [_other(_set_pins(10))]
    _write(EXECCTRL, WRAP | STICKY)
    _cycles(20)
    result.append(_read(PADOUT))
    _start(1, 0)
    _run(0, _set_pins(5))
    _run(1, _set_pins(10))
    _write(EXECCTRL, WRAP | STICKY)
    _cycles(20)
    result.append(_read(PADOUT))
    _start()
    _run(0, _set_pins(5))
    _write(PINCTRL, PINS | 8 << 5 | 8)
    _cycles(20)
    result += [_read(PADOUT), _other(_set_pins(0))]
    for control in (1 | 1 << 4, 1 | 1 << 8, 0):
        _start()
        _run(0, _set_pins(5))
        _write(CTRL, control)
        _cycles(20)
        result.append(_other(_set_pins(10)))
    _print(result)


def mc_sticky_priority():
    """Both are sticky: SM1 writes first, SM0 writes first. Only SM1 is sticky"""
    result = []
    for order, control in (((1, 0), STICKY), ((0, 1), STICKY), ((1, 0), 0)):
        _start(3, control)
        _write(EXECCTRL, WRAP | STICKY, 1)
        for sm in order:
            _run(sm, _set_pins(10 if sm else 5))
        result.append(_read(PADOUT))
    _print(result)


def _values():
    """Bit n: PADOUT is n in one of 8 cycles"""
    seen = 0
    for _ in range(8):
        _cycles(1)
        seen |= 1 << _read(PADOUT)
    return seen


def mc_sticky_cycles():
    """SM1 writes 10 in every cycle and in every second one. SM0 holds 0 and has a side-set of GPIO0 in every cycle, in every second one,
    then the same with SET PINS 0 in the instruction with the side-set"""
    monitor.Parse('emulation SetGlobalQuantum "0.00000001"')
    result = []
    for second in (_set_pins(10), NOP):
        _start(0)
        _write(INSTR_MEM + 4, _set_pins(10))
        _write(INSTR_MEM + 8, second)
        _write(EXECCTRL, 2 << 12 | 1 << 7, 1)
        _run(1, 1)
        _write(CTRL, 3)
        _run(0, _set_pins(5))
        result.append(_values())
    side = 3 << 11
    for first, second in ((NOP | side, NOP | side), (NOP | side, NOP), (_set_pins(0) | side, _set_pins(0) | side), (_set_pins(0) | side, NOP)):
        _start(0)
        _write(INSTR_MEM + 4, first)
        _write(INSTR_MEM + 8, second)
        _write(PINCTRL, PINS | 2 << 29)
        _write(EXECCTRL, STICKY | 1 << 30 | 2 << 12 | 1 << 7)
        _run(0, _set_pins(0))
        _run(0, 1)
        _write(CTRL, 1)
        _cycles(20)
        result.append(_values())
    _print(result)
