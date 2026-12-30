# Monitor commands for pio_edge_timing.robot. They record the virtual time of every level change of a pin.
from System import Action, Boolean

edges = []


def _machine():
    return monitor.Machine


def mc_record_pin_edges(pin):
    machine = _machine()
    del edges[:]

    def on_change(level):
        edges.append(machine.ElapsedVirtualTime.TimeElapsed.TotalNanoseconds)
    machine["sysbus.gpio"].GetGpio(pin).AddStateChangedHook(Action[Boolean](on_change))


def _gaps():
    # The first gap contains the start of the program
    return [b - a for a, b in zip(edges, edges[1:])][1:]


def mc_pin_edges_count():
    print(len(edges))


def mc_pin_edges_shortest_gap_ns():
    print(min(_gaps()))


def mc_pin_edges_longest_gap_ns():
    print(max(_gaps()))


sampled = []


# A device that watches only the clock and reads the data pin on its rising edge
def mc_sample_pin_on_clock(clock, data):
    gpio = _machine()["sysbus.gpio"]
    del sampled[:]

    def on_clock(level):
        if level:
            sampled.append(1 if gpio.GetGpioState(data) else 0)
    gpio.GetGpio(clock).AddStateChangedHook(Action[Boolean](on_clock))


def mc_sampled_bits_count():
    print(len(sampled))


# Number of neighbouring samples with the same value
def mc_sampled_bits_repeated():
    print(len([1 for a, b in zip(sampled, sampled[1:]) if a == b]))


def mc_pin_is_watched(pin):
    print(1 if _machine()["sysbus.gpio"].IsPinWatched(pin) else 0)
