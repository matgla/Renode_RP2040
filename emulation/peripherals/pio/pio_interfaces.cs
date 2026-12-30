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
        // Has to be called for every change of input levels, mask selects the changed pins.
        // cycle is known when another PIO made the change
        void OnPinsChanged(ulong levels, ulong mask, ulong? cycle);

        // Runs a fixed number of clocks past the current time
        void RunAhead(uint steps);

        // Is there an instruction in the program that depends on the pins? Then the block has to see every edge
        bool ReadsPins { get; }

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

        // rose and fell are the edges of unwatched pins since the previous call
        void Drive(int id, ulong cycle, ulong levels, ulong enables, ulong rose, ulong fell);

        // Pins whose changes don't have to be driven one by one, to be asked before every batch of cycles.
        // unwatched: nobody reacts to their edges. It is enough to drive the last level at the end of the batch or together
        //            with another pin. The PIO has to follow its own changes of these pins
        // unconnected: pins that are not driven by this block
        void GetSkippedPins(int id, out ulong unwatched, out ulong unconnected);

        // Called when the emulation starts. Returns true if Drive has to be called also for writes that do not change any level
        bool Start();

        // Current input levels
        ulong Inputs { get; }

        // For devices that need cycle-exact times. Called on the thread of the PIO, in the order of cycles within one block
        event PioDriveHandler Driven;
    }
}
