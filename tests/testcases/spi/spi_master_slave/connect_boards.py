#
# connect_boards.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

# connectBoards "master" "slave": wires of the default SPI pins between two machines.
# Works only with serial execution, the pins of the other machine are changed at once.
#
# The wires are connected when the master has set its CSn high. A slave takes a word from its TX FIFO when CSn
# goes low and loses it when CSn goes high, also without a clock (measured, tests/hardware/spi_questions), so the
# low CSn of a master that has just started would cost the first byte.

from Antmicro.Renode.Core import EmulationManager

RX, CSN, SCK, TX = 16, 17, 18, 19


def mc_connectBoards(master, slave):
    machines = dict((EmulationManager.Instance.CurrentEmulation[m], m) for m in EmulationManager.Instance.CurrentEmulation.Machines)
    master = machines[master]["sysbus.gpio"]
    slave = machines[slave]["sysbus.gpio"]
    for _ in range(5000):
        if master.GetGpioState(CSN):
            break
        monitor.Parse('emulation RunFor "0.00002"')
    else:
        raise Exception("The master has not set CSn high")
    for source, pin, target, input_pin in (
        (master, CSN, slave, CSN),
        (master, SCK, slave, SCK),
        (master, TX, slave, RX),
        (slave, TX, master, RX),
    ):
        source.GetGpio(pin).Connect(target, input_pin)
