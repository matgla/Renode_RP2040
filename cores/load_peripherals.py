#
# load_peripherals.py
#
# Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
#
# Distributed under the terms of the MIT License.
#

# This script loads RP2040 peripherals from a pre-compiled DLL and registers
# their types with Renode before the REPL is parsed.

import clr
import os

clr.AddReference("Infrastructure")

from Antmicro.Renode.Utilities import TypeManager


script_dir = os.path.dirname(os.path.abspath(__file__))
peripherals_dll = os.path.normpath(
    os.path.join(
        script_dir,
        "..",
        "emulation",
        "bin",
        "Release",
        "Peripherals.dll",
    )
)

if not os.path.exists(peripherals_dll):
    raise Exception(
        "Peripherals.dll not found at: {}. Build it first with: "
        "dotnet build emulation/Peripherals.csproj -c Release, or include "
        "cores/initialize_peripherals_source.resc for source mode.".format(peripherals_dll)
    )

type_manager = TypeManager.Instance
if not type_manager.ScanFile(peripherals_dll, False):
    raise Exception("Failed to scan peripheral assembly: {}".format(peripherals_dll))
