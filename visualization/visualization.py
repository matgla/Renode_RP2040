# -*- coding: utf-8 -*-

#
# visualization_glue.py
#
# Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#
#

import clr

clr.AddReference("Infrastructure")

import os

script_dir = os.path.dirname(os.path.abspath(__file__))

import sys

sys.path.append(script_dir)
os.chdir(script_dir)

from Antmicro.Renode.Peripherals.Miscellaneous import LED
from Antmicro.Renode.Peripherals.Miscellaneous import Button

import Antmicro.Renode.Peripherals.Miscellaneous

from Antmicro.Renode.Core import MachineStateChangedEventArgs

from threading import Lock, Thread
from multiprocessing import Process, Pipe
import subprocess
import json


close = False
receiver = None
machine = None
buttons = {}
process = None
# State changes are sent from the threads of the CPUs, commands from the monitor
process_lock = Lock()
# Pairs of a peripheral and its handler, removed when the visualization stops
subscriptions = []
layout = None


def led_state_change(led, state):
    sendMessage({
        "msg": "state_change",
        "peripheral_type": "led",
        "name": machine.GetLocalName(led),
        "state": state,
    })


# The page draws a display with a common cathode: a high segment is lit, a low cell is enabled
def segment_display_levels(display, levels):
    return [bool(level) != display.CommonAnode for level in levels]


def segment_display_state_changed(display, cells, segments):
    sendMessage({
        "msg": "state_change",
        "peripheral_type": "segment_display",
        "name": machine.GetLocalName(display),
        "cells": segment_display_levels(display, cells),
        "segments": segment_display_levels(display, segments),
    })


def process_message(msg):
    if msg["type"] == "action":
        if msg["target"] == "button":
            if msg["action"] == "press":
                buttons[msg["name"]].Press()
            else:
                buttons[msg["name"]].Release()


def mc_setVisualizationPath(path):
    print("Visualization will be served from: " + path)
    os.chdir(path)


def mc_stopVisualization():
    global process
    global close
    global receiver
    print("Closing visualization")
    unsubscribe()
    if process is not None:
        sendMessage({"msg": "exit"})
        process.wait()

    close = True
    print("Closing receiver thread")
    if receiver is not None:
        receiver.join()

    print("Visualization was closed")
    with process_lock:
        process = None
    receiver = None


def subscribe(source, handler):
    source.StateChanged += handler
    subscriptions.append((source, handler))


def unsubscribe():
    while subscriptions:
        source, handler = subscriptions.pop()
        source.StateChanged -= handler


def machine_state_changed(machine, state):
    if state.CurrentState == MachineStateChangedEventArgs.State.Disposed:
        mc_stopVisualization()


def machine_find_peripheral_type(machine, name):
    for peri in machine.GetRegisteredPeripherals():
        if name in str(peri.Type):
            return peri.Type
    return None


def mc_startVisualization(port):
    global process
    global machine
    global receiver
    global close

    if process is not None:
        print(
            "Visualization already started, use stopVisualization before starting next one"
        )
        return
    command = ["python3", script_dir + "/visualization_server.py", "--port", str(port)]
    process = subprocess.Popen(
        command, stdin=subprocess.PIPE, stdout=subprocess.PIPE, stderr=subprocess.PIPE
    )

    print("Spawned process with PID: " + str(process.pid))

    emulation = Antmicro.Renode.Core.EmulationManager.Instance.CurrentEmulation
    machine = emulation.Machines[0]
    subscribe(machine, machine_state_changed)
    leds = machine.GetPeripheralsOfType[LED]()
    for led in leds:
        subscribe(led, led_state_change)
        sendMessage({
            "msg": "register",
            "peripheral_type": "led",
            "name": machine.GetLocalName(led),
            "state": led.State,
        })
    machine_buttons = machine.GetPeripheralsOfType[Button]()
    global buttons
    for button in machine_buttons:
        sendMessage({
            "msg": "register",
            "peripheral_type": "button",
            "name": machine.GetLocalName(button),
        })
        buttons[machine.GetLocalName(button)] = button

    SegmentDisplay = machine_find_peripheral_type(
        machine, "Miscellaneous.SegmentDisplay"
    )
    if SegmentDisplay is not None:
        segmentDisplays = machine.GetPeripheralsOfType[SegmentDisplay]()
        for display in segmentDisplays:
            sendMessage({
                "msg": "register",
                "peripheral_type": "segment_display",
                "name": machine.GetLocalName(display),
                "segments": segment_display_levels(display, display.Segments),
                "cells": segment_display_levels(display, display.Cells),
                "colon": display.Colon,
            })
            subscribe(display, segment_display_state_changed)

    if layout is not None:
        sendMessage({"msg": "load_layout", "file": layout})

    receiver = Thread(target=getMessage)
    close = False
    receiver.start()


def mc_visualizationLoadLayout(file):
    print("Loading visualization layout from: " + file)
    global layout
    if not os.path.exists(file):
        print("Layout file doesn't exists: " + file)
        return
    with open(file, "r") as f:
        layout = json.load(f)

    sendMessage({"msg": "load_layout", "file": layout})


def mc_visualizationSetBoardElement(name):
    print("Setting board element: " + name)
    sendMessage({"msg": "set_board_element", "name": name})


def sendMessage(message):
    # An exception here would end Renode, handlers of peripherals run in the thread of a CPU
    with process_lock:
        if process is None or process.poll() is not None:
            return
        try:
            process.stdin.write(json.dumps(message) + "\n")
            process.stdin.flush()
        except (IOError, OSError, ValueError) as e:
            print("Visualization server doesn't respond: " + str(e))


def getMessage():
    global process
    while not close and process.poll() is None:
        data = process.stdout.readline()
        try:
            process_message(json.loads(data.strip()))
        except:
            continue

    print("Process IO has died: ")
    print(process.stdout.read())
    print(process.stderr.read())
