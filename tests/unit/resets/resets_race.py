# Two threads hold and release different blocks through the SET and CLEAR aliases, like two cores. Each
# checks its own bit, a lost write leaves it at the old value.
from System.Threading import Thread, ThreadStart


def mc_resets_race(base, first, second):
    resets = monitor.Machine["sysbus.resets"]
    lost = [0, 0]

    def core(index, bit):
        mask = 1 << bit
        for _ in range(20000):
            resets.WriteDoubleWordSet(0, mask)
            if not int(resets.ReadDoubleWord(0)) & mask:
                lost[index] += 1
            resets.WriteDoubleWordClear(0, mask)
            if int(resets.ReadDoubleWord(0)) & mask or not int(resets.ReadDoubleWord(8)) & mask:
                lost[index] += 1

    threads = [Thread(ThreadStart(lambda: core(0, int(first)))), Thread(ThreadStart(lambda: core(1, int(second))))]
    for t in threads:
        t.Start()
    for t in threads:
        t.Join()
    print("lost %d" % sum(lost))


def mc_resets_done_race(resets_base, done_bit, register):
    """One core releases all blocks, the other one waits for DONE of a block and writes its register at once.
    Prints how many of these writes are lost"""
    bus = monitor.Machine["sysbus"]
    resets = monitor.Machine["sysbus.resets"]
    mask = 1 << int(done_bit)
    register = int(register)
    rounds = 2000
    started, finished, lost = [0], [0], [0]

    def second_core():
        for i in range(1, rounds + 1):
            while started[0] < i:
                pass
            while not int(resets.ReadDoubleWord(8)) & mask:
                pass
            bus.WriteDoubleWord(register, 67)
            if int(bus.ReadDoubleWord(register)) != 67:
                lost[0] += 1
            finished[0] = i

    thread = Thread(ThreadStart(second_core))
    thread.Start()
    for i in range(1, rounds + 1):
        resets.WriteDoubleWord(0, 0xffffffff)
        started[0] = i
        resets.WriteDoubleWord(0, 0)
        while finished[0] < i:
            pass
    thread.Join()
    print("lost %d" % lost[0])
