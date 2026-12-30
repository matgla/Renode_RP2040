# ssi_unit_tests.py
#
# Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.

import clr

from Antmicro.Renode.Core.Structure import NullRegistrationPoint
from Antmicro.Renode.Peripherals.SPI import ISPIPeripheral
from System import Action, Delegate
from System.Reflection import BindingFlags
from System.Threading import Thread, ThreadStart

SSIENR = 0x08
SER = 0x10
BAUDR = 0x14
RXFLR = 0x24
DMACR = 0x4C
DR0 = 0x60


def _run(action, timeout):
    """Runs the action on another thread, like an access from another core. Returns (thread, finished in time)"""
    thread = Thread(ThreadStart(action))
    thread.IsBackground = True
    thread.Start()
    return thread, thread.Join(timeout)


class SlowFlash(ISPIPeripheral):
    """Another core writes the next word when the first one is being transferred"""

    def __init__(self, ssi):
        self.ssi = ssi
        self.writer = None
        self.interrupted = False

    def Transmit(self, data):
        if self.writer is None:
            self.writer, self.interrupted = _run(lambda: self.ssi.WriteDoubleWord(DR0, 0x22), 300)
        return data

    def FinishTransmission(self):
        pass

    def Reset(self):
        pass


def _prepare():
    machine = monitor.Machine
    ssi = machine["sysbus.xip_ssi"]
    ssi.Unregister(machine["sysbus.xip_ssi.xip_flash"])
    flash = SlowFlash(ssi)
    ssi.Register(flash, NullRegistrationPoint.Instance)
    ssi.WriteDoubleWord(SSIENR, 0)
    ssi.WriteDoubleWord(BAUDR, 2)
    ssi.WriteDoubleWord(0, 7 << 16)
    ssi.WriteDoubleWord(SER, 1)
    ssi.WriteDoubleWord(SSIENR, 1)
    method = ssi.GetType().GetMethod("TransferClock", BindingFlags.NonPublic | BindingFlags.Instance)
    return ssi, flash, Delegate.CreateDelegate(clr.GetClrType(Action), ssi, method)


def mc_ssi_write_during_transfer():
    """Prints if the write got into the middle of a transfer, then the received words"""
    ssi, flash, transfer_clock = _prepare()
    ssi.WriteDoubleWord(DR0, 0x11)
    transfer_clock()
    flash.writer.Join()
    transfer_clock()
    words = [int(ssi.ReadDoubleWord(DR0)) for _ in range(ssi.ReadDoubleWord(RXFLR))]
    print("%s %s" % (flash.interrupted, words))


def mc_ssi_access_during_dreq():
    """Prints if registers can be accessed by another thread while DREQ is signalled"""
    ssi, flash, transfer_clock = _prepare()
    results = []
    ssi.DmaStreamDreq.AddStateChangedHook(
        lambda _: results.append(_run(lambda: ssi.ReadDoubleWord(RXFLR), 2000)[1]))
    ssi.WriteDoubleWord(DMACR, 1)
    ssi.WriteDoubleWord(DR0, 0x11)
    transfer_clock()
    print(len(results) > 0 and all(results))
