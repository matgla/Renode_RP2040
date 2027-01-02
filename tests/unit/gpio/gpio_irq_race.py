# Race two SET aliases of PROC0_INTE0. Each write must preserve the bits written
# by the other thread when both read-modify-write operations overlap.
from System.Threading import Thread, ThreadStart


def mc_gpio_irq_race(inte_offset):
    gpio = monitor.Machine["sysbus.gpio"]
    mask = 0x20000001
    lost = 0

    def make_setter(bit):
        def set_bit():
            # Let both threads reach the read-modify-write at about the same time.
            Thread.Sleep(1)
            gpio.WriteDoubleWordSet(int(inte_offset), bit)
        return set_bit

    for _ in range(200):
        gpio.WriteDoubleWord(int(inte_offset), 0)
        threads = [Thread(ThreadStart(make_setter(bit))) for bit in (1, 0x20000000)]
        for thread in threads:
            thread.Start()
        for thread in threads:
            thread.Join()
        value = int(gpio.ReadDoubleWord(int(inte_offset)))
        if value & mask != mask:
            lost += 1
    print("lost %d" % lost)


def mc_gpio_ctrl_race(ctrl_offset):
    gpio = monitor.Machine["sysbus.gpio"]
    mask = (1 << 16) | (1 << 28)
    lost = 0

    def make_setter(bit):
        def set_bit():
            Thread.Sleep(1)
            gpio.WriteDoubleWordSet(int(ctrl_offset), bit)
        return set_bit

    for _ in range(200):
        gpio.WriteDoubleWord(int(ctrl_offset), 6)
        threads = [Thread(ThreadStart(make_setter(bit))) for bit in (1 << 16, 1 << 28)]
        for thread in threads:
            thread.Start()
        for thread in threads:
            thread.Join()
        value = int(gpio.ReadDoubleWord(int(ctrl_offset)))
        if value & mask != mask:
            lost += 1
    print("lost %d" % lost)
