# OD must make the pin watched. Raw PIO edges are latched only when they
# actually reach the pad; WritePin below leaves the OD-disabled pin low.
def mc_gpio_od_edges(intr_offset):
    gpio = monitor.Machine["sysbus.gpio"]
    watched = 1 if gpio.IsPinWatched(5) else 0
    gpio.LatchEdges(0x20, 0)
    gpio.SetPinOutput(5, True)
    gpio.WritePin(5, False)
    value = int(gpio.ReadDoubleWord(int(intr_offset)))
    print("watched %d edges %d" % (watched, value & 0xC00000))
