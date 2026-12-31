# Monitor commands for the pwm integration tests. Records the Driven events of
# sysbus.pwm, which carry the system-clock cycle of every output edge. A pin
# hook would only see the end of the quantum: hello_pwm has a period of
# 4 cycles, far below the quantum.
drives = []


def _on_driven(pin, level, cycle):
    drives.append((int(pin), bool(level), int(cycle)))


def mc_record_pwm_drives():
    del drives[:]
    monitor.Machine['sysbus.pwm'].Driven += _on_driven


def mc_clear_pwm_drives():
    del drives[:]


def mc_stop_pwm_drives():
    monitor.Machine['sysbus.pwm'].Driven -= _on_driven


def _pin_edges(pin):
    return [(level, cycle) for p, level, cycle in drives if p == pin]


def mc_pwm_pin_edge_count(pin):
    print(len(_pin_edges(pin)))


def mc_pwm_pin_periods(pin):
    # All different distances between rising edges, in cycles of clk_sys
    rises = [cycle for level, cycle in _pin_edges(pin) if level]
    print(' '.join(str(p) for p in sorted(set(b - a for a, b in zip(rises, rises[1:])))))


def mc_pwm_pin_duty(pin):
    # High fraction between the first and the last recorded edge of the pin
    edges = _pin_edges(pin)
    if len(edges) < 2:
        print(0)
        return
    high = 0
    level, previous = edges[0]
    for new_level, cycle in edges[1:]:
        if level:
            high += cycle - previous
        level, previous = new_level, cycle
    total = edges[-1][1] - edges[0][1]
    print(float(high) / total if total else 0)
