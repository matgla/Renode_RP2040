# Both cores reset and start a PIO block all the time, each its own. Each block reads the pin of the other one, and a DMA
# channel feeds the first. Cores are used and not threads of this script, because only they stop the virtual time in a write.
from Antmicro.Renode.Peripherals.CPU import RegisterValue

RESETS = 0x4000c000
PIOS = [0x50200000, 0x50300000]


def setup(index):
    base = PIOS[index]
    yield RESETS + 0x2000, 1 << (10 + index)
    yield RESETS + 0x3000, 1 << (10 + index)
    # set pindirs, 1; set pins, 1; set pins, 0; in pins, 1; push noblock; pull noblock
    for i, instruction in enumerate([0xe081, 0xe001, 0xe000, 0x4001, 0x8000, 0x8080]):
        yield base + 0x48 + 4 * i, instruction
    yield base + 0xcc, 0x5080  # wrap 5 -> 1
    # One SET pin: GPIO2 or GPIO3, IN reads the pin of the other block
    yield base + 0xdc, 0x04000000 | (2 + index) << 5 | (3 - index) << 15
    yield base, 1


def mc_resets_pio_cores():
    bus = monitor.Machine["sysbus"]
    bus.WriteDoubleWord(0x40014014, 6)
    bus.WriteDoubleWord(0x4001401c, 7)
    # 0: adds r6, #1; mov r0, r7; 1: ldmia r0!, {r1, r2}; cmp r1, #0; beq 0b; str r2, [r1]; b 1b
    for i, word in enumerate([0x46383601, 0x2900c806, 0x600ad0fa, 0xe7fa]):
        bus.WriteDoubleWord(0x20000000 + 4 * i, word)
    # Words to TXF0 of PIO0, paced by it
    bus.WriteDoubleWord(0x50000000, 0x20000000)
    bus.WriteDoubleWord(0x50000004, PIOS[0] + 0x10)
    bus.WriteDoubleWord(0x50000008, 0x7fffffff)
    bus.WriteDoubleWord(0x5000000c, 0x9)
    for core in range(2):
        table = 0x20001000 + 0x1000 * core
        for i, (address, value) in enumerate(setup(core)):
            bus.WriteDoubleWord(table + 8 * i, address)
            bus.WriteDoubleWord(table + 8 * i + 4, value)
        cpu = monitor.Machine["sysbus.cpu%d" % core]
        cpu.PerformanceInMips = 125
        cpu.SetRegister(6, RegisterValue.Create(0, 32))
        cpu.SetRegister(7, RegisterValue.Create(table, 32))
        cpu.SP = RegisterValue.Create(0x20040000, 32)
        cpu.PC = RegisterValue.Create(0x20000000, 32)
        cpu.IsHalted = False


def mc_resets_pio_result():
    # Number of resets of each core, and how far the blocks are behind each other in cycles
    counts = [int(monitor.Machine["sysbus.cpu%d" % core].GetRegister(6).RawValue) for core in range(2)]
    cycles = [int(monitor.Machine["sysbus.pio%d" % i].Cycle) for i in range(2)]
    print("enough %s close %s (%s %s)" % (min(counts) > 10000, abs(cycles[0] - cycles[1]) < 200, counts, cycles))
