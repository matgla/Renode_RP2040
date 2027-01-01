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
