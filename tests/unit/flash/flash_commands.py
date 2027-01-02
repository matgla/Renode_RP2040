# flash_commands.py
#
# Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.

# Monitor commands that send bytes to the flash and print the answer. Bytes are written in hex.

SSI = 0x18000000
QSPI_SS_CTRL = 0x4001800C
QMI = 0x400D0000


def _write(address, value):
    monitor.Machine.SystemBus.WriteDoubleWord(address, value)


def _read(address):
    return monitor.Machine.SystemBus.ReadDoubleWord(address)


def _print(data):
    print(" ".join("%02x" % x for x in data))


def mc_ssi_start():
    """8-bit frames in both directions, as flash_do_cmd after flash_exit_xip"""
    _write(SSI + 0x08, 0)
    _write(SSI + 0x14, 2)
    _write(SSI + 0x00, 7 << 16)
    _write(SSI + 0x10, 1)
    _write(SSI + 0x08, 1)
    mc_ssi_select(0)


def mc_ssi_select(level):
    """flash_cs_force of pico-sdk: the output override of the chip select"""
    _write(QSPI_SS_CTRL, (3 if level else 2) << 8)


def mc_ssi_put(data):
    """At most 16 bytes, the SSI needs time to send them"""
    for byte in data.split():
        _write(SSI + 0x60, int(byte, 16))


def mc_ssi_get():
    _print([int(_read(SSI + 0x60)) for _ in range(_read(SSI + 0x24))])


def mc_qmi_command(data):
    _write(QMI, 0x01800005)
    answer = []
    for byte in data.split():
        _write(QMI + 4, int(byte, 16))
        answer.append(int(_read(QMI + 8)))
    _write(QMI, 0x01800000)
    _print(answer)


def mc_model_command(name, data):
    """Without a controller, for flash chips of other sizes"""
    flash = monitor.Machine[name]
    answer = [int(flash.Transmit(int(byte, 16))) for byte in data.split()]
    flash.FinishTransmission()
    _print(answer)
