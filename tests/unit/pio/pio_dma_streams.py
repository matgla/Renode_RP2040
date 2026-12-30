# Monitor commands for pio_dma_streams.robot
import zlib

drives = []


def _bus():
    return monitor.Machine["sysbus"]


def _write(address, value):
    _bus().WriteDoubleWord(address, value)


def mc_start_pio_dma(size, ring, streams):
    """SM0 drives GPIO0-7 with bytes sent by the DMA, SM1 reads them back and the DMA stores them"""
    pio, dma, source, target = 0x50200000, 0x50000000, 0x20000000, 0x20010000
    machine = monitor.Machine
    machine["sysbus.piocpu0"].DmaStreams = streams != 0
    pins = machine["sysbus.piocpu0"].Pins
    del drives[:]

    def on_drive(block, cycle, levels, enables):
        drives.append((int(cycle), int(levels), int(enables)))
    pins.Driven += on_drive

    for i in range(1024):
        _write(source + 4 * i, (i * 0x9e3779b9) & 0xffffffff)
        _write(target + 4 * i, 0)
    for pin in range(8):
        _write(0x40014004 + 8 * pin, 6)
    _write(pio + 0x48, 0x6008 | 0x100)          # out pins, 8 [1]
    _write(pio + 0x4c, 0x4008)                  # in pins, 8
    _write(pio + 0x50, 0xa042)                  # nop
    _write(pio + 0xc8, 0x00018000)              # SM0: divider 1.5
    _write(pio + 0xcc, 0)
    _write(pio + 0xd0, 1 << 17 | 1 << 19)       # autopull of 32 bits, shift right
    _write(pio + 0xdc, 5 << 26)                 # SET pins for the directions
    _write(pio + 0xd8, 0xe09f)
    _write(pio + 0xdc, 3 << 26 | 5 << 5)
    _write(pio + 0xd8, 0xe087)
    _write(pio + 0xdc, 8 << 20)
    _write(pio + 0xd8, 0)
    _write(pio + 0xe0, 0x00018000)              # SM1: the same speed
    _write(pio + 0xe4, 2 << 12 | 1 << 7)        # wrap 2 -> 1
    _write(pio + 0xe8, 1 << 16 | 1 << 18)       # autopush of 32 bits, shift right
    _write(pio + 0xf0, 1)                       # jmp 1

    control = 1 | size << 2 | ring << 6
    # Channel 2 is started by the end of channel 0
    _write(dma + 0x80, source + 0x800)
    _write(dma + 0x84, pio + 0x10)
    _write(dma + 0x88, 77)
    _write(dma + 0x90, control | 1 << 4 | 2 << 11 | 0 << 15)
    _write(dma + 0x40, pio + 0x24)
    _write(dma + 0x44, target)
    _write(dma + 0x48, 600)
    _write(dma + 0x4c, control | 1 << 5 | 1 << 10 | 1 << 11 | 5 << 15)
    _write(dma + 0x00, source)
    _write(dma + 0x04, pio + 0x10)
    _write(dma + 0x08, 500)
    _write(dma + 0x0c, control | 1 << 4 | 2 << 11 | 0 << 15)
    _write(pio, 3)


def mc_pio_dma_result():
    """Everything visible: pin changes with cycles, stored data, registers of DMA and PIO"""
    memory = [int(_bus().ReadDoubleWord(0x20010000 + 4 * i)) for i in range(1024)]
    registers = [int(_bus().ReadDoubleWord(a)) for a in
                 [0x50000000 + 0x40 * c + r for c in range(3) for r in (0x0, 0x4, 0x10)] + [0x50000400, 0x50200004, 0x5020000c]]
    changes = [(cycle - drives[0][0], levels, enables) for cycle, levels, enables in drives]
    print("drives %d %08x memory %d %08x registers %s" % (
        len(changes), zlib.crc32(repr(changes).encode()) & 0xffffffff, len([w for w in memory if w != 0]),
        zlib.crc32(repr(memory).encode()) & 0xffffffff, " ".join("%x" % r for r in registers)))
