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

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // What the pin side needs from a PIO model
    public interface IPioBlock : IPinClock
    {
        // Before input levels may change. The block has to finish the past cycles with the old ones, it can't do it in OnPinsChanged
        // because the pins are locked then
        void OnPinsChanging();

        // The same for a change that belongs to the given moment
        void OnPinsChanging(TimeInterval time) => OnPinsChanging();

        // Has to be called for every change of input levels, mask selects the changed pins.
        // cycle is known when another PIO made the change
        void OnPinsChanged(ulong levels, ulong mask, ulong? cycle);

        // Runs a fixed number of clocks past the current time
        void RunAhead(uint steps);

        // Pins that the program of this block may read. The block has to see every edge of them
        ulong ReadPins { get; }

        // Cycles of the system clock that are already simulated
        ulong SimulatedCycle { get; }

        // Is it being simulated right now, maybe by the caller?
        bool Executing { get; }

        // Sets the cycle to be reached by Run
        void Schedule(TimeInterval now);

        // Simulates the scheduled cycles, but not past the limit
        void Run(ulong limit);

        // Simulation of connected blocks in turns. Between BeginTurns, which fails when the block is executed by somebody else, and
        // EndTurns every turn ends before the limit when pins or FIFO levels change
        bool BeginTurns();
        void EndTurns();
        ulong ScheduledCycle { get; }
        void RunTurn(ulong limit);

        // First cycle in which the block may change anything when nothing changes outside of it
        ulong NextEvent { get; }

        // System clock in Hz
        long Frequency { get; set; }

        // IRQ flags of the neighbouring blocks that the program of this one may read or change. Bit 0: previous block, bit 1: next one.
        // Always 0 on RP2040
        uint FlagsRead => 0;
        uint FlagsWritten => 0;

        // A neighbour changes the IRQ flags of this block, this is visible from the given cycle
        void OnFlagsWritten(ulong cycle, uint set, uint clear) { }

        // IRQ flags of a neighbour (0: previous block, 1: next one) from the given cycle
        void OnNeighbourFlags(int neighbour, ulong cycle, uint flags) { }

        // A neighbour enables, disables and restarts the clock dividers of state machines in the given cycle
        void ControlMachines(ulong cycle, uint enable, uint disable, uint restartDividers) { }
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

        // Simulates the block up to the given time, together with the blocks whose pins it reads
        void Run(IPioBlock block, TimeInterval now);

        // Current input levels
        ulong Inputs { get; }

        // The blocks form a ring, offset is -1 or 1. Returns null if there is no other block
        IPioBlock GetNeighbour(int id, int offset) => null;

        // For devices that need cycle-exact times. Called on the thread of the PIO, in the order of cycles within one block
        event PioDriveHandler Driven;
    }

    // Simulates the state machines, registers and pads of a PIO block. All members are called with one lock, except SetInputs and Cycle
    public interface IPioEngine
    {
        // Doesn't turn the cycle back
        void Reset();

        // Returns the number of simulated cycles. It is lower than requested when FIFO levels or interrupt lines changed, so that the
        // caller can serve them in the right cycle and then continue
        uint Execute(uint cycles);

        void Write(uint offset, uint value);
        uint Read(uint offset);

        // Value of the FLEVEL register, without side effects
        uint FifoLevels { get; }

        // Bits 0-1: interrupt lines, 8-11: TX FIFOs that are not full, 12-15: RX FIFOs that are not empty
        uint Signals { get; }

        ulong Cycle { get; }

        // First cycle in which the engine may do anything when nothing changes outside of it
        ulong NextEvent { get; }

        // Only stores the change of input levels, may be called from any thread and also from IPioPins.Drive
        void SetInputs(uint levels, uint mask);

        // Return from Execute after a cycle in which pins were driven
        void StopOnPins(bool enable);

        // Drive the pins also when a write doesn't change any of them
        void ReportAllWrites(bool enable);

        // See IPioPins.GetSkippedPins
        void SetUnwatchedPins(uint unwatched, uint unconnected);

        // 0: RP2040, 1: RP2350
        int Version => 0;

        // Number of the first of the 32 pins that the block uses. Levels and masks given to the engine begin with it
        int PinBase => 0;

        // Changes of IRQ flags by and of the neighbours, see IPioBlock. They are only stored and may come from any thread
        void WriteFlags(ulong cycle, uint set, uint clear) { }
        void SetNeighbourFlags(int neighbour, ulong cycle, uint flags) { }

        // Executes the stored changes of the cycles that have begun
        void TakeFlags() { }

        // Tells the neighbours about changes made by the members of this interface other than Execute, which does it at once.
        // The only member that has to be called without the lock: the neighbours have their own ones
        void SendFlags() { }

        // Words prepared by the DMA. For TX FIFOs 0-3 and then RX FIFOs 0-3: number of prepared words, number of used words, 256 words
        void AttachStreams(uint[] memory);
    }

    // Lets a DMA model ask for the number of requests instead of counting pulses. Optional: the pulses are the same either way.
    // line is the number in Connections (0-3: TX, 4-7: RX). Both methods take no lock and may be called at any time.
    public interface IDataRequestSource : INumberedGPIOOutput
    {
        // Words that can be moved now without overflow or underflow (TX: free entries, RX: stored entries)
        int GetRequestLevel(int line);

        // Total number of FIFO events so far (TX: words taken, RX: words added). A reset does not clear it
        ulong GetRequestTotal(int line);
    }
}
