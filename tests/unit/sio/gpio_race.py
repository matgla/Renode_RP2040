# Two threads change different pins of sysbus.gpio at the same time, one like a connected
# device (OnGPIO), one like SIO or PIO (bitsets). Each checks its own bit of the bitmap.
from System.Threading import Thread, ThreadStart


def mc_gpio_race():
    gpio = monitor.Machine["sysbus.gpio"]
    lost = [0, 0]

    def bit(pin):
        return (int(gpio.GetGpioStateBitmap()) >> pin) & 1

    def device():
        for i in range(100000):
            gpio.OnGPIO(5, i % 2 == 0)
            if bit(5) != (i + 1) % 2:
                lost[0] += 1

    def peripheral():
        # A pin with the NULL function has no output enable after reset (Q10), enable it as a peripheral would
        gpio.SetPinOutput(6, True)
        for i in range(100000):
            gpio.WritePin(6, i % 2 == 0)
            if bit(6) != (i + 1) % 2:
                lost[1] += 1

    threads = [Thread(ThreadStart(f)) for f in (device, peripheral)]
    for t in threads:
        t.Start()
    for t in threads:
        t.Join()
    print("lost %d" % sum(lost))
