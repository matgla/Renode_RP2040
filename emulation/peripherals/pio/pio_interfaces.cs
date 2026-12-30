/**
 * pio_interfaces.cs
 *
 * Copyright (c) 2026 OyasanBa2 (GitHub: oyasan2-ba2)
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

//
// Boundary between a PIO model and the pins, the same for every model.
//
using System;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // What the pin side needs from a PIO model
    public interface IPioBlock
    {
        // Has to be called for every change of input levels, mask selects the changed pins
        void OnPinsChanged(ulong levels, ulong mask);

        // Runs a fixed number of clocks past the current time
        void RunAhead(uint steps);

        // System clock in Hz
        long Frequency { get; set; }
    }

    // All output levels and output enables of a PIO block after a change made in the given cycle of the system clock.
    // A model executes many cycles at one moment of the virtual time, so only the cycle number tells the distance of two changes
    public delegate void PioDriveHandler(int id, ulong cycle, ulong levels, ulong enables);

    // The PIO knows nothing about function select, overrides and pulls. Up to 64 pins
    public interface IPioPins : IPeripheral
    {
        // Called once from the constructor of the PIO
        void Attach(IPioBlock pio, int id);

        void Drive(int id, ulong cycle, ulong levels, ulong enables);

        // Called when the emulation starts. Returns true if Drive has to be called also for writes that do not change any level
        bool Start();

        // Current input levels
        ulong Inputs { get; }

        // For devices that need cycle-exact times. Called on the thread of the PIO, in the order of cycles within one block
        event PioDriveHandler Driven;
    }
}
