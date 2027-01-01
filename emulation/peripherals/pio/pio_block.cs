/**
 * pio_block.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

//
// Everything that a PIO block needs besides its state machines: time, synchronization with cores, DMA and the other block, and
// interrupts. The state machines are simulated by an IPioEngine: ManagedPioEngine.
//
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Threading;

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.DMA;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public class PioBlock : IPioBlock, IDisposable
    {
        public PioBlock(IMachine machine, ulong address, int id, IPioPins pins, IPioEngine engine, long frequency)
        {
            this.machine = machine;
            this.address = address;
            this.id = id;
            this.pins = pins;
            this.engine = engine;
            this.frequency = frequency;
            IRQ0 = new GPIO();
            IRQ1 = new GPIO();
            Connections = new ReadOnlyDictionary<int, IGPIO>(Enumerable.Range(0, 8).ToDictionary(i => i, i => (IGPIO)new GPIO()));
            engine.AttachStreams(streamMemory);
            pins.Attach(this, id);
        }

        // Asked at the end of a quantum. True leaves its cycles to the next synchronization
        protected virtual bool Postpone() => false;

        // For registers that have to be read before the time moves
        protected uint ReadWithoutSynchronization(Func<uint> read)
        {
            lock (engineLock)
            {
                return read();
            }
        }

        public virtual void Dispose()
        {
            if (timeSource != null)
            {
                timeSource.SyncHook -= OnQuantumEnd;
            }
        }


        // Registers without a value to modify (FIFOs, instruction memory, SMx_INSTR) and flags cleared by writing 1 take the written bits
        public virtual void WriteAlias(long offset, uint value, Func<uint, uint, uint> operation)
        {
            bool plain = offset == 0x08 || (offset >= 0x10 && offset < 0x38) || (offset >= 0x48 && offset < 0xc8)
                || (offset >= 0xc8 && offset < 0x128 && (offset - 0xc8) % 0x18 == 0x10);
            Synchronize();
            MarkUsed();
            lock (engineLock)
            {
                engine.Write((uint)offset, plain ? value : operation(engine.Read((uint)offset), value));
                FindReadPins(offset, value);
            }
            UpdateInterrupts();
        }

        // System clock in Hz, 0 stops the PIO
        public long Frequency
        {
            get => frequency;
            set
            {
                Schedule(Now());
                lock (scheduleLock)
                {
                    frequency = Math.Max(0, value);
                }
            }
        }

        public void Start()
        {
            LoadPins();
            FindRequests();
            if (timeSource == null)
            {
                timeSource = machine.LocalTimeSource;
                scheduledTime = timeSource.ElapsedVirtualTime;
                timeSource.SyncHook += OnQuantumEnd;
            }
        }

        public virtual void Reset()
        {
            lock (engineLock)
            {
                used = false;
                Array.Clear(program);
                Array.Clear(forcedInstructions);
                Array.Clear(inputBases);
                Array.Clear(jumpPins);
                enabledMachines = 0;
                ReadPins = 0;
                engine.Reset();
                LoadPins();
                pins.Drive(id, engine.Cycle, 0, 0, 0, 0);
            }
            lock (interruptLock)
            {
                interruptLines = 0;
                IRQ0.Unset();
                IRQ1.Unset();
            }
        }

        // By RESETS, while the machine runs: the cycles before the reset are executed first. The pins change in Reset, and a
        // thread that holds their lock must not wait for this PIO then, so it is marked as executing like in RunTo
        public void ResetBlock()
        {
            Synchronize();
            // Without the limit a DMA that writes to RESETS could wait for a thread that waits for the DMA
            bool locked = Monitor.TryEnter(executionLock, 100);
            try
            {
                if (locked)
                {
                    RunTo(ScheduledCycle);
                }
                Reset();
            }
            finally
            {
                if (locked)
                {
                    Monitor.Exit(executionLock);
                }
            }
        }

        private void LoadPins()
        {
            engine.ReportAllWrites(pins.Start());
            LoadInputs();
        }

        private void LoadInputs()
        {
            // Another thread may change a pin between reading and storing the levels
            uint levels;
            do
            {
                levels = (uint)pins.Inputs;
                engine.SetInputs(levels, uint.MaxValue);
            }
            while ((uint)pins.Inputs != levels);
        }

        // An unused PIO doesn't follow the pins and doesn't repeat DMA requests. Must be called without the lock of this PIO,
        // because the pins have their own one
        private void MarkUsed()
        {
            if (!used)
            {
                used = true;
                FindRequests();
                LoadInputs();
            }
        }

        // This PIO has no thread that takes part in the synchronization of CPUs. It is executed up to the current time
        // - before every access to its registers, with the exact time of the core that makes it
        // - before a change of a pin that its program reads
        // - at the end of every quantum, for the changes that nobody asked about: pins, interrupts and DMA requests
        public void Synchronize()
        {
            Synchronize(Now());
        }

        private void OnQuantumEnd(TimeInterval now)
        {
            if (!Postpone())
            {
                Synchronize(now);
            }
        }

        private void Synchronize(TimeInterval now)
        {
            pins.Run(this, now);
        }

        private TimeInterval Now()
        {
            if (machine.SystemBus.TryGetCurrentCPU(out var cpu) && cpu is BaseCPU core)
            {
                core.SyncTime();
                return core.TimeHandle.TotalElapsedTime;
            }
            return timeSource?.ElapsedVirtualTime ?? TimeInterval.Empty;
        }

        // Counts the cycles of the system clock that passed until the given time. The time of a core that is behind is ignored
        public void Schedule(TimeInterval now)
        {
            lock (scheduleLock)
            {
                if (timeSource == null || now <= scheduledTime)
                {
                    return;
                }
                // Nanoseconds * Hz don't fit in 64 bits after a few minutes, a PIO that was not used may be that late
                UInt128 elapsed = (UInt128)(now - scheduledTime).Ticks * (ulong)frequency + scheduleRemainder;
                scheduledTime = now;
                if (elapsed >> 64 == 0)
                {
                    scheduledCycle += (ulong)elapsed / TicksPerSecond;
                    scheduleRemainder = (ulong)elapsed % TicksPerSecond;
                }
                else
                {
                    scheduledCycle += (ulong)(elapsed / TicksPerSecond);
                    scheduleRemainder = (ulong)(elapsed % TicksPerSecond);
                }
            }
        }

        public ulong ScheduledCycle
        {
            get
            {
                lock (scheduleLock)
                {
                    return scheduledCycle;
                }
            }
        }

        public ulong SimulatedCycle => engine.Cycle;

        public bool Executing => executing;

        public void Run(ulong limit) => RunTo(Math.Min(limit, ScheduledCycle));

        // Never waits: a thread that is executing this PIO may need locks of the caller (pins, DMA), and it is moving to the
        // current time anyway
        private void RunTo(ulong target)
        {
            if (!Monitor.TryEnter(executionLock))
            {
                return;
            }
            try
            {
                ulong cycle = SimulatedCycle;
                if (!executing && target > cycle)
                {
                    ExecuteGuarded((uint)Math.Min(target - cycle, uint.MaxValue), false);
                }
            }
            finally
            {
                Monitor.Exit(executionLock);
            }
        }

        private void ExecuteGuarded(uint steps, bool singleTurn)
        {
            executing = true;
            try
            {
                Execute(steps, singleTurn);
            }
            finally
            {
                executing = false;
            }
        }

        public bool BeginTurns()
        {
            if (!Monitor.TryEnter(executionLock))
            {
                return false;
            }
            if (executing || inTurns)
            {
                Monitor.Exit(executionLock);
                return false;
            }
            inTurns = true;
            engine.StopOnPins(true);
            return true;
        }

        public void EndTurns()
        {
            engine.StopOnPins(false);
            inTurns = false;
            Monitor.Exit(executionLock);
        }

        public void RunTurn(ulong limit)
        {
            ulong cycle = SimulatedCycle;
            ulong target = Math.Min(limit, ScheduledCycle);
            if (target > cycle)
            {
                ExecuteGuarded((uint)Math.Min(target - cycle, uint.MaxValue), true);
            }
        }

        public ulong NextEvent
        {
            get
            {
                // A word from the DMA may wake up a state machine
                uint requested = Signals() >> 8;
                for (int line = 0; line < 8; ++line)
                {
                    var request = requests[line];
                    if ((requested >> line & 1) != 0 && request.Dma != null && (request.Dma.AwaitedRequests >> request.Number & 1) != 0)
                    {
                        return SimulatedCycle;
                    }
                }
                lock (engineLock)
                {
                    return engine.NextEvent;
                }
            }
        }

        public virtual uint ReadDoubleWord(long offset)
        {
            if (used)
            {
                Synchronize();
            }
            uint value;
            lock (engineLock)
            {
                value = engine.Read((uint)offset);
            }
            UpdateInterrupts();
            return value;
        }

        public virtual void WriteDoubleWord(long offset, uint value)
        {
            Synchronize();
            MarkUsed();
            lock (engineLock)
            {
                engine.Write((uint)offset, value);
                FindReadPins(offset, value);
            }
            UpdateInterrupts();
        }

        public ulong ReadPins { get; private set; }

        // Follows writes that decide which pins are read
        private void FindReadPins(long offset, uint value)
        {
            if (offset == 0)
            {
                enabledMachines |= engine.Read(0) & 0xf;
            }
            else if (offset >= InstructionMemory && offset < InstructionMemory + 4 * program.Length)
            {
                program[(offset - InstructionMemory) / 4] = (ushort)value;
            }
            else if (offset >= MachineRegisters && offset < MachineRegisters + 4 * MachineStride)
            {
                long machine = (offset - MachineRegisters) / MachineStride;
                switch ((offset - MachineRegisters) % MachineStride)
                {
                    case 0x04: // EXECCTRL
                        jumpPins[machine] = (int)(engine.Read((uint)offset) >> 24 & 0x1f);
                        break;
                    case 0x10: // INSTR
                        forcedInstructions[machine] = (ushort)value;
                        break;
                    case 0x14: // PINCTRL
                        inputBases[machine] = (int)(engine.Read((uint)offset) >> 15 & 0x1f);
                        break;
                    default:
                        return;
                }
            }
            else
            {
                return;
            }

            uint pinsRead = 0;
            for (int machine = 0; machine < 4; ++machine)
            {
                pinsRead |= PinsReadBy(forcedInstructions[machine], machine);
                if ((enabledMachines >> machine & 1) != 0)
                {
                    foreach (ushort instruction in program)
                    {
                        pinsRead |= PinsReadBy(instruction, machine);
                    }
                }
            }
            ReadPins = pinsRead;
        }

        private uint PinsReadBy(ushort instruction, int machine)
        {
            int argument = instruction >> 5 & 7;
            int index = instruction & 0x1f;
            switch (instruction >> 13)
            {
                case 0: // JMP PIN
                    return argument == 6 ? 1u << jumpPins[machine] : 0;
                case 1: // WAIT GPIO, WAIT PIN
                    return (argument & 3) == 0 ? 1u << index : (argument & 3) == 1 ? 1u << (inputBases[machine] + index & 0x1f) : 0;
                case 2: // IN PINS
                    return argument == 0 ? BitOperations.RotateLeft(index == 0 ? uint.MaxValue : (1u << index) - 1, inputBases[machine]) : 0;
                case 3: // OUT EXEC may be anything
                    return argument == 7 ? uint.MaxValue : 0;
                case 5: // MOV from PINS, MOV EXEC
                    return (instruction & 7) == 0 || argument == 4 ? uint.MaxValue : 0;
                default:
                    return 0;
            }
        }

        public void OnPinsChanging()
        {
            if (used && ReadPins != 0)
            {
                Synchronize();
            }
        }

        // The engine only stores the change, so this is safe from any thread, also while the PIO is running
        public void OnPinsChanged(ulong levels, ulong mask, ulong? cycle)
        {
            if (used)
            {
                // The other block is already in this cycle, also when the time of this one is not scheduled yet.
                // Without a cycle the caller holds the lock of the pins and OnPinsChanging has done it
                if (cycle.HasValue && (ReadPins & mask) != 0)
                {
                    RunTo(cycle.Value + 1);
                }
                engine.SetInputs((uint)levels, (uint)mask);
            }
        }

        public void RunAhead(uint steps)
        {
            Synchronize();
            if (!Monitor.TryEnter(executionLock))
            {
                return;
            }
            try
            {
                if (!executing)
                {
                    ExecuteGuarded(steps, false);
                }
            }
            finally
            {
                Monitor.Exit(executionLock);
            }
        }

        // Number of the current system clock cycle, the same as in IPioPins.Drive
        public ulong Cycle
        {
            get
            {
                Synchronize();
                lock (engineLock)
                {
                    return engine.Cycle;
                }
            }
        }

        public IPioPins Pins => pins;

        public GPIO IRQ0 { get; }
        public GPIO IRQ1 { get; }

        // 0-3: TX DREQ, 4-7: RX DREQ
        public IReadOnlyDictionary<int, IGPIO> Connections { get; }

        // The engine stops when a FIFO level or an interrupt flag changes. The DMA runs then without the lock of this PIO,
        // because its transfers come back through the system bus
        private void Execute(uint steps, bool singleTurn)
        {
            if (used)
            {
                pins.GetSkippedPins(id, out var unwatched, out var unconnected);
                lock (engineLock)
                {
                    engine.SetUnwatchedPins((uint)unwatched, (uint)unconnected);
                }
            }
            while (steps > 0)
            {
                uint streamed = used && DmaStreams ? BeginStreams(steps) : 0;
                ServiceRequests(streamed);
                lock (engineLock)
                {
                    SetStreamSizes(streamed);
                    steps -= engine.Execute(steps);
                    TakeStreamSizes(streamed);
                }
                FinishStreams(streamed);
                UpdateInterrupts();
                if (singleTurn)
                {
                    return;
                }
            }
        }

        // Transfers between memory and a FIFO are prepared for the whole batch, the engine moves the words in the right cycles.
        // Can be turned off to see every access of the DMA to the FIFOs on the system bus
        public bool DmaStreams { get; set; } = true;

        // Returns the lines (as in Connections) with a stream
        private uint BeginStreams(uint steps)
        {
            uint streamed = 0;
            for (int line = 0; line < 8; ++line)
            {
                var request = requests[line];
                if (request.Dma == null || (request.Dma.AwaitedRequests >> request.Number & 1) == 0)
                {
                    continue;
                }
                var stream = request.Dma.FindStream(request.Number, address + TxFifoRegister + 4 * (ulong)line, line < 4);
                if (stream == null)
                {
                    continue;
                }
                // A state machine moves at most one word in a cycle, the FIFO takes up to 8 before
                int limit = (int)Math.Min(StreamCapacity, (ulong)steps + 8);
                streamSizes[line] = (uint)stream.Begin(StreamWords(line).Slice(0, limit), out streamVersions[line]);
                if (streamSizes[line] != 0)
                {
                    streams[line] = stream;
                    streamed |= 1u << line;
                }
            }
            return streamed;
        }

        private void SetStreamSizes(uint streamed)
        {
            for (; streamed != 0; streamed &= streamed - 1)
            {
                int line = BitOperations.TrailingZeroCount(streamed);
                // The software may have stopped the channel in the meantime
                streamMemory[line * StreamStride] = streams[line].Version == streamVersions[line] ? streamSizes[line] : 0;
                streamMemory[line * StreamStride + 1] = 0;
            }
        }

        private void TakeStreamSizes(uint streamed)
        {
            for (; streamed != 0; streamed &= streamed - 1)
            {
                int line = BitOperations.TrailingZeroCount(streamed);
                streamSizes[line] = streamMemory[line * StreamStride + 1];
                streamMemory[line * StreamStride] = 0;
            }
        }

        private void FinishStreams(uint streamed)
        {
            for (; streamed != 0; streamed &= streamed - 1)
            {
                int line = BitOperations.TrailingZeroCount(streamed);
                streams[line].Finish(StreamWords(line).Slice(0, (int)streamSizes[line]), streamVersions[line]);
            }
        }

        private Span<uint> StreamWords(int line) => streamMemory.AsSpan(line * StreamStride + 2, StreamCapacity);

        // Looks for a DMA connected to each line. Another device, or more of them, gets every request
        private void FindRequests()
        {
            for (int line = 0; line < 8; ++line)
            {
                var endpoints = Connections[line].Endpoints;
                requests[line] = endpoints.Count == 1 && endpoints[0].Receiver is IDmaWithStreams dma ? (dma, endpoints[0].Number) : (null, 0);
                if (requests[line].Dma != null)
                {
                    requests[line].Dma.Accessing -= OnDmaAccess;
                    requests[line].Dma.Accessing += OnDmaAccess;
                }
            }
        }

        private void OnDmaAccess()
        {
            if (used && !executing)
            {
                Synchronize();
            }
        }

        // Repeats every active request until the DMA stops moving words. Lines served by streams are left out
        private void ServiceRequests(uint streamed)
        {
            if (!used)
            {
                return;
            }
            uint requested = Signals() >> 8 & ~streamed;
            for (int line = 0; line < 8; ++line)
            {
                if ((requested >> line & 1) == 0)
                {
                    continue;
                }
                var request = requests[line];
                if (request.Dma != null && (request.Dma.AwaitedRequests >> request.Number & 1) == 0)
                {
                    continue;
                }
                var connection = Connections[line];
                while ((requested >> line & 1) != 0 && connection.IsConnected)
                {
                    uint before = FifoLevels();
                    connection.Toggle();
                    if (FifoLevels() == before)
                    {
                        break;
                    }
                    requested = Signals() >> 8 & ~streamed;
                }
            }
        }

        private void UpdateInterrupts()
        {
            lock (interruptLock)
            {
                uint lines = Signals() & 3;
                if (lines == interruptLines)
                {
                    return;
                }
                interruptLines = lines;
                IRQ0.Set((lines & 1) != 0);
                IRQ1.Set((lines & 2) != 0);
            }
        }

        private uint Signals()
        {
            lock (engineLock)
            {
                return engine.Signals;
            }
        }

        private uint FifoLevels()
        {
            lock (engineLock)
            {
                return engine.FifoLevels;
            }
        }

        private readonly IPioPins pins;
        private readonly object interruptLock = new object();
        private long frequency;
        private uint interruptLines;
        private volatile bool used; // Written since the reset?
        private TimeSourceBase timeSource;
        private readonly object executionLock = new object();
        private volatile bool executing;
        private bool inTurns;
        private readonly object scheduleLock = new object();
        private TimeInterval scheduledTime;
        private ulong scheduledCycle;
        private ulong scheduleRemainder;
        private const uint TxFifoRegister = 0x10; // RX FIFOs follow

        // Shared with the engine, for every line: number of prepared words, number of used words, words
        private const int StreamCapacity = 256;
        private const int StreamStride = StreamCapacity + 2;
        private readonly uint[] streamMemory = GC.AllocateArray<uint>(8 * StreamStride, pinned: true);
        private readonly IDmaStream[] streams = new IDmaStream[8];
        private readonly uint[] streamSizes = new uint[8];
        private readonly int[] streamVersions = new int[8];
        private readonly (IDmaWithStreams Dma, int Number)[] requests = new (IDmaWithStreams, int)[8];
        private readonly ulong address;
        private readonly int id;
        private readonly IMachine machine;
        private readonly IPioEngine engine;
        private readonly object engineLock = new object();
        private const ulong TicksPerSecond = 1000000000; // of TimeInterval
        private const long InstructionMemory = 0x48;
        private const long MachineRegisters = 0xc8;
        private const long MachineStride = 0x18;
        private readonly ushort[] program = new ushort[32];
        private readonly ushort[] forcedInstructions = new ushort[4];
        private readonly int[] inputBases = new int[4];
        private readonly int[] jumpPins = new int[4];
        private uint enabledMachines;
    }
}
