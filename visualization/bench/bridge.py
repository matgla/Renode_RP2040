#
# bridge.py
#
# Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

# Runs inside Renode (IronPython) and connects the machine with bench/server.py.
# One TCP connection on the loopback interface carries one JSON object per line.
#
# to the server:   {"t": "hello", "token", "uarts"}, {"t": "led", "name", "on"},
#                  {"t": "seg", "name", "digits"}, {"t": "uart", "name", "data"},
#                  {"t": "pins", "pins": {"uart0": {"tx": mask, "rx": mask}, "i2c0": {"sda", "scl"}}},
#                  {"t": "face", "name", ...} (content of a display, see FACES), {"t": "time", "v"}
# from the server: {"t": "button", "name", "down"}, {"t": "uart", "name", "data"},
#                  {"t": "set", "calls": [[name, method, arguments]]}, {"t": "reset"}, {"t": "pause", "on"}
#
# Bytes of a UART are sent as lists of numbers.

import clr
import json
import re

clr.AddReference("Infrastructure")
clr.AddReference("System.Net.Sockets")

from System import Array, Byte, Convert, Enum
from System.Collections.Generic import KeyNotFoundException
from System.IO import StreamReader
from System.Net.Sockets import TcpClient
from System.Text import Encoding
from System.Threading import Monitor as Lock
from System.Threading import Thread, ThreadStart

from Antmicro.Renode.Core import EmulationManager
from Antmicro.Renode.Peripherals.I2C import II2CPeripheral
from Antmicro.Renode.Peripherals.Miscellaneous import LED, Button
from Antmicro.Renode.Peripherals.UART import IUART

FLUSH_MS = 20
# A display is judged over at least this much virtual time, enough for a multiplexed one
DISPLAY_WINDOW_S = 0.02
# Share of its time slot for which a segment must be driven to look lit. With a half,
# two digits shown one after the other in one window are never merged
LIT_SHARE = 0.5

FACE_POLL_MS = 60

first_settings = []


def mc_benchSettings(path):
    with open(str(path)) as f:
        first_settings.extend(json.load(f))


def oled_face(p):
    return {"on": bool(p.IsDisplayOn), "inverted": bool(p.IsInverted), "data": Convert.ToBase64String(p.GetFramebuffer())}


def lcd_face(p):
    return {"on": bool(p.IsDisplayEnabled), "light": bool(p.IsBacklightOn),
            # as codes, a text with characters above 0x7f cannot be a str here
            "lines": [[ord(c) for c in l] for l in p.GetDisplayContent()],
            # 8 shapes of 8 rows, for codes 0-7
            "custom": [int(b) for b in p.GetCustomCharacters()]}


def alnum_face(p):
    return {"on": bool(p.IsDisplayEnabled), "blink": int(p.CurrentBlinkRate), "dim": int(p.CurrentDimmingLevel),
            "chars": [int(p.GetRowData(2 * i)) | int(p.GetRowData(2 * i + 1)) << 8 for i in range(4)]}


FACES = {"SSD1306": oled_face, "LCD1602_I2C": lcd_face, "HT16K33": alnum_face}


def named_peripherals(machine):
    """Peripherals by name, each one once. A silenced range of addresses is a peripheral without a name."""
    found = {}
    for p in machine.GetRegisteredPeripherals():
        try:
            found[str(machine.GetLocalName(p.Peripheral))] = p.Peripheral
        except KeyNotFoundException:
            pass
    return found


class Display:
    """Collects how long each segment of each digit was driven, as an eye would do."""

    def __init__(self, bench, name, peripheral):
        self.bench = bench
        self.name = name
        self.low = bool(peripheral.CommonAnode)
        self.cells = [bool(c) for c in peripheral.Cells]
        self.segments = [bool(s) for s in peripheral.Segments]
        self.last = self.start = bench.now()
        self.shown = None
        self.clear()
        peripheral.StateChanged += self.changed

    def clear(self):
        self.lit = [[0.0] * len(self.segments) for _ in (self.cells or [0])]

    def advance(self):
        now = self.bench.now()
        dt = now - self.last
        self.last = now
        if dt <= 0:
            return
        for d, times in enumerate(self.lit):
            # a common cathode is selected by a low level, a common anode by a high one
            if self.cells and self.cells[d] != self.low:
                continue
            for s, level in enumerate(self.segments):
                if level != self.low:
                    times[s] += dt

    def changed(self, _, cells, segments):
        Lock.Enter(self.bench.lock)
        try:
            self.advance()
            self.cells = [bool(c) for c in cells]
            self.segments = [bool(s) for s in segments]
        finally:
            Lock.Exit(self.bench.lock)

    def poll(self):
        self.advance()
        window = self.last - self.start
        if window < DISPLAY_WINDOW_S:
            return None
        needed = window / len(self.lit) * LIT_SHARE
        digits = [[t > needed for t in times] for times in self.lit]
        self.start = self.last
        self.clear()
        if digits == self.shown:
            return None
        self.shown = digits
        return {"t": "seg", "name": self.name, "digits": digits}


class Bench:
    def __init__(self, machine, port, token):
        self.machine = machine
        self.lock = object()
        self.leds = {}
        self.uart_output = {}
        self.client = TcpClient("127.0.0.1", port)
        self.client.NoDelay = True
        self.stream = self.client.GetStream()

        self.buttons = {}
        self.pressed = set()
        for button in machine.GetPeripheralsOfType[Button]():
            self.buttons[str(machine.GetLocalName(button))] = button
        self.uarts = {}
        for uart in machine.GetPeripheralsOfType[IUART]():
            self.uarts[str(machine.GetLocalName(uart))] = uart

        for led in machine.GetPeripheralsOfType[LED]():
            name = str(machine.GetLocalName(led))
            self.leds[name] = bool(led.State)
            led.StateChanged += self.led_handler(name)
        self.find_pin_functions()
        for name in self.uarts:
            self.uarts[name].CharReceived += self.uart_handler(name)
        peripherals = named_peripherals(machine)
        self.models = dict((n, p) for n, p in peripherals.items() if isinstance(p, II2CPeripheral) or n == "adc")
        self.displays = [Display(self, n, p) for n, p in peripherals.items() if p.GetType().Name == "SegmentDisplay"]

        self.faces = [(n, FACES[p.GetType().Name], p) for n, p in self.models.items() if p.GetType().Name in FACES]
        self.settings = []
        self.set(first_settings)
        machine.MachineReset += self.after_reset

        # Last, because the page shows the board as running from now on. An error above is reported by the server
        self.send({"t": "hello", "token": token, "uarts": sorted(self.uarts)})
        for target in (self.write_loop, self.read_loop):
            thread = Thread(ThreadStart(target))
            thread.IsBackground = True
            thread.Start()

    def now(self):
        return self.machine.ElapsedVirtualTime.TimeElapsed.TotalSeconds

    def send(self, message):
        data = Encoding.UTF8.GetBytes(json.dumps(message) + "\n")
        self.stream.Write(data, 0, data.Length)

    def set(self, calls):
        """Calls setters of the models and remembers them, because a reset brings the defaults back."""
        for name, method, arguments in calls:
            if not re.match(r"Set[A-Z]\w*$", method):
                raise ValueError("Not a setter: " + method)
            getattr(self.models[name], method)(*[str(a) if isinstance(a, type(u"")) else a for a in arguments])
            # with several arguments the first one is a channel
            key = (name, method, arguments[0] if len(arguments) > 1 else None)
            self.settings = [s for s in self.settings if s[0] != key] + [(key, [name, method, arguments])]

    def after_reset(self, _):
        self.set([call for _, call in self.settings])
        # a reset releases them, but the user still holds them
        for name in list(self.pressed):
            self.buttons[name].Press()

    def find_pin_functions(self):
        # RpGpioFunction lives in Peripherals.dll, so it is taken from the method that uses it
        self.gpio = self.machine["sysbus.gpio"]
        kind = self.gpio.GetType().GetMethod("GetFunctionBitmask").GetParameters()[0].ParameterType
        blocks = [(name, ("tx", "rx")) for name in self.uarts]
        names = named_peripherals(self.machine)
        blocks += [(name, ("sda", "scl")) for name in ("i2c0", "i2c1") if name in names]
        self.pin_functions = {}
        for name, ways in blocks:
            self.pin_functions[name] = dict((w, Enum.Parse(kind, "%s_%s" % (name.upper(), w.upper()))) for w in ways)

    def selected_pins(self):
        """Pins on which the firmware selected the functions of each UART and I2C."""
        pins = {}
        for name, functions in self.pin_functions.items():
            pins[name] = dict((way, int(self.gpio.GetFunctionBitmask(f))) for way, f in functions.items())
        return pins

    def led_handler(self, name):
        def handler(_, state):
            Lock.Enter(self.lock)
            try:
                self.leds[name] = bool(state)
            finally:
                Lock.Exit(self.lock)

        return handler

    def uart_handler(self, name):
        def handler(byte):
            Lock.Enter(self.lock)
            try:
                self.uart_output.setdefault(name, []).append(int(byte))
            finally:
                Lock.Exit(self.lock)

        return handler

    def write_loop(self):
        sent_leds = {}
        sent_time = -1
        sent_pins = None
        sent_faces = {}
        rounds = 0
        try:
            while True:
                messages = []
                Lock.Enter(self.lock)
                try:
                    for name, on in self.leds.items():
                        if sent_leds.get(name) != on:
                            sent_leds[name] = on
                            messages.append({"t": "led", "name": name, "on": on})
                    for name, data in self.uart_output.items():
                        messages.append({"t": "uart", "name": name, "data": data})
                    self.uart_output = {}
                    messages += [m for m in [d.poll() for d in self.displays] if m]
                finally:
                    Lock.Exit(self.lock)
                if rounds % (FACE_POLL_MS // FLUSH_MS) == 0:
                    for name, read, peripheral in self.faces:
                        face = read(peripheral)
                        if sent_faces.get(name) != face:
                            sent_faces[name] = face
                            messages.append(dict(face, t="face", name=name))
                rounds += 1
                pins = self.selected_pins()
                if pins != sent_pins:
                    sent_pins = pins
                    messages.insert(0, {"t": "pins", "pins": pins})
                now = round(self.now(), 1)
                if now != sent_time:
                    sent_time = now
                    messages.append({"t": "time", "v": now})
                for message in messages:
                    self.send(message)
                Thread.Sleep(FLUSH_MS)
        except Exception as e:
            print("Bench connection closed: %s" % e)

    def read_loop(self):
        reader = StreamReader(self.stream)
        while True:
            try:
                line = reader.ReadLine()
            except Exception:
                return
            if line is None:
                return
            try:
                self.handle(json.loads(line))
            except Exception as e:
                print("Bench command failed: %s: %s" % (line, e))

    def handle(self, message):
        kind = message["t"]
        if kind == "button":
            button = self.buttons[message["name"]]
            if message["down"]:
                self.pressed.add(message["name"])
                button.Press()
            else:
                self.pressed.discard(message["name"])
                button.Release()
        elif kind == "uart":
            uart = self.uarts[message["name"]]
            for value in message["data"]:
                uart.WriteChar(Byte(value))
        elif kind == "set":
            self.set(message["calls"])
        elif kind == "reset":
            self.machine.RequestReset()
        elif kind == "pause":
            emulation = EmulationManager.Instance.CurrentEmulation
            if message["on"]:
                emulation.PauseAll()
            else:
                emulation.StartAll()


bench = None


def mc_benchConnect(port, token):
    global bench
    bench = Bench(monitor.Machine, int(port), str(token))
