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
            version1 = engine.Version != 0;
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
            bool plain = version1 && offset >= PutGetRegisters && offset < GpioBaseRegister || offset == 0x08 || (offset >= 0x10 && offset < 0x38) || (offset >= 0x48 && offset < 0xc8)
                || (offset >= 0xc8 && offset < 0x128 && (offset - 0xc8) % 0x18 == 0x10);
            Synchronize();
            MarkUsed();
            ulong cycle;
            lock (engineLock)
            {
                value = plain ? value : operation(engine.Read((uint)offset), value);
                cycle = engine.Cycle;
                engine.Write((uint)offset, value);
                FindReadPins(offset, value);
            }
            FinishWrite(offset, value, cycle);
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
                lostRequests = 0;
                Array.Clear(program);
                Array.Clear(forcedInstructions);
                Array.Clear(inputBases);
                Array.Clear(jumpPins);
                Array.Clear(statusFlags);
                enabledMachines = 0;
                ReadPins = 0;
                FlagsRead = FlagsWritten = 0;
                engine.Reset();
                LoadPins();
                pins.Drive(id, engine.Cycle, 0, 0, 0, 0);
            }
            engine.SendFlags();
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
                uint waiting = FindWaitingRequests();
                Reset();
                lostRequests = waiting;
            }
            finally
            {
                if (locked)
                {
                    Monitor.Exit(executionLock);
                }
            }
        }

        // Held by RESETS. The bus stops the accesses to the registers, but the neighbours and the DMA do not use the bus
        public bool InReset
        {
            get => inReset;
            set => inReset = value;
        }

        // A DMA channel that waits for this PIO during its reset gets no more requests, measured on RP2350 with
        // tests/hardware/resets_questions (Q12). There it has to be started again, here the first write to the PIO is enough
        public bool HasNoRequests(int line) => inReset || (lostRequests >> line & 1) != 0;

        private uint FindWaitingRequests()
        {
            uint waiting = 0;
            for (int line = 0; line < 8; ++line)
            {
                var request = requests[line];
                if (request.Dma != null && (request.Dma.AwaitedRequests >> request.Number & 1) != 0)
                {
                    waiting |= 1u << line;
                }
            }
            return waiting;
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
                levels = (uint)(pins.Inputs >> engine.PinBase);
                engine.SetInputs(levels, uint.MaxValue);
            }
            while ((uint)(pins.Inputs >> engine.PinBase) != levels);
        }

        // An unused PIO doesn't follow the pins and doesn't repeat DMA requests. Must be called without the lock of this PIO,
        // because the pins have their own one
        private void MarkUsed()
        {
            if (!used)
            {
                used = true;
                lostRequests = 0;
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

        // Virtual time of the beginning of a cycle, in nanoseconds
        public ulong TimeOf(ulong cycle)
        {
            lock (scheduleLock)
            {
                if (frequency == 0)
                {
                    return scheduledTime.TotalNanoseconds;
                }
                var distance = ((Int128)scheduledCycle - cycle) * TicksPerSecond + scheduleRemainder;
                var time = (Int128)scheduledTime.TotalNanoseconds - distance / frequency;
                return time > 0 ? (ulong)time : 0;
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
            engine.SendFlags();
            UpdateInterrupts();
            return value;
        }

        public virtual void WriteDoubleWord(long offset, uint value)
        {
            Synchronize();
            MarkUsed();
            ulong cycle;
            lock (engineLock)
            {
                cycle = engine.Cycle;
                engine.Write((uint)offset, value);
                FindReadPins(offset, value);
            }
            FinishWrite(offset, value, cycle);
        }

        // What needs the pins or the other blocks, they have their own locks
        private void FinishWrite(long offset, uint value, ulong cycle)
        {
            if (version1)
            {
                if (offset == GpioBaseRegister)
                {
                    LoadInputs();
                }
                else if (offset == 0 && (value >> 24 & 7) != 0)
                {
                    ControlNeighbour(-1, cycle, value >> 16 & 0xf, value >> 24);
                    ControlNeighbour(1, cycle, value >> 20 & 0xf, value >> 24);
                }
                engine.SendFlags();
            }
            UpdateInterrupts();
        }

        // Bits of operations: 0 enable, 1 disable, 2 restart the clock dividers
        private void ControlNeighbour(int offset, ulong cycle, uint machines, uint operations)
        {
            if (machines != 0)
            {
                pins.GetNeighbour(id, offset)?.ControlMachines(cycle, (operations & 1) != 0 ? machines : 0,
                    (operations & 2) != 0 ? machines : 0, (operations & 4) != 0 ? machines : 0);
            }
        }

        public void ControlMachines(ulong cycle, uint enable, uint disable, uint restartDividers)
        {
            if (inReset)
            {
                return; // Measured on RP2350, tests/hardware/resets_questions (Q13)
            }
            MarkUsed();
            RunTo(cycle);
            lock (engineLock)
            {
                uint control = (engine.Read(0) & 0xf | enable) & ~disable | restartDividers << 8;
                engine.Write(0, control);
                FindReadPins(0, control);
            }
            engine.SendFlags();
            UpdateInterrupts();
        }

        public uint FlagsRead { get; private set; }
        public uint FlagsWritten { get; private set; }

        public void OnFlagsWritten(ulong cycle, uint set, uint clear)
        {
            if (inReset)
            {
                return;
            }
            MarkUsed();
            engine.WriteFlags(cycle, set, clear);
            DeliverFlags(cycle);
        }

        public void OnNeighbourFlags(int neighbour, ulong cycle, uint flags)
        {
            engine.SetNeighbourFlags(neighbour, cycle, flags);
            if (used && (FlagsRead >> neighbour & 1) != 0)
            {
                DeliverFlags(cycle);
            }
        }

        // The change is stored already. When this block is being executed, it takes the change at the end of the cycle
        private void DeliverFlags(ulong cycle)
        {
            RunTo(cycle);
            if (!Monitor.TryEnter(executionLock))
            {
                return;
            }
            try
            {
                if (executing)
                {
                    return;
                }
                lock (engineLock)
                {
                    engine.TakeFlags();
                }
            }
            finally
            {
                Monitor.Exit(executionLock);
            }
            engine.SendFlags();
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
                        uint control = engine.Read((uint)offset);
                        jumpPins[machine] = (int)(control >> 24 & 0x1f);
                        // STATUS_SEL = 2: a flag of this block, of the previous or of the next one
                        statusFlags[machine] = version1 && (control >> 5 & 3) == 2 ? control >> 3 & 3 : 0;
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
            else if (!version1 || offset != GpioBaseRegister)
            {
                return;
            }

            uint pinsRead = 0;
            uint flagsRead = 0;
            uint flagsWritten = 0;
            for (int machine = 0; machine < 4; ++machine)
            {
                pinsRead |= PinsReadBy(forcedInstructions[machine], machine);
                FindFlags(forcedInstructions[machine], machine, ref flagsRead, ref flagsWritten);
                if ((enabledMachines >> machine & 1) != 0)
                {
                    foreach (ushort instruction in program)
                    {
                        pinsRead |= PinsReadBy(instruction, machine);
                        FindFlags(instruction, machine, ref flagsRead, ref flagsWritten);
                    }
                }
            }
            ReadPins = (ulong)pinsRead << engine.PinBase;
            FlagsRead = flagsRead;
            FlagsWritten = flagsWritten;
        }

        // Flags of the neighbours used by an instruction, as in IPioBlock.FlagsRead
        private void FindFlags(ushort instruction, int machine, ref uint read, ref uint written)
        {
            if (!version1)
            {
                return;
            }
            int argument = instruction >> 5 & 7;
            uint neighbour = (instruction & 8) == 0 ? 0u : (instruction & 0x10) == 0 ? 1u : 2u;
            switch (instruction >> 13)
            {
                case 1: // WAIT IRQ, WAIT 1 clears the flag
                    if ((argument & 3) == 2)
                    {
                        read |= neighbour;
                        written |= (argument & 4) != 0 ? neighbour : 0;
                    }
                    break;
                case 3: // OUT EXEC may be anything
                    if (argument == 7)
                    {
                        read = written = 3;
                    }
                    break;
                case 5: // MOV EXEC, MOV from STATUS
                    if (argument == 4)
                    {
                        read = written = 3;
                    }
                    else if ((instruction & 7) == 5)
                    {
                        read |= statusFlags[machine];
                    }
                    break;
                case 6: // IRQ, with WAIT it reads the flag
                    written |= neighbour;
                    read |= (argument & 3) == 1 ? neighbour : 0;
                    break;
            }
        }

        private uint PinsReadBy(ushort instruction, int machine)
        {
            int argument = instruction >> 5 & 7;
            int index = instruction & 0x1f;
            switch (instruction >> 13)
            {
                case 0: // JMP PIN
                    return argument == 6 ? 1u << jumpPins[machine] : 0;
                case 1: // WAIT GPIO, WAIT PIN, WAIT JMPPIN
                    return (argument & 3) == 0 ? 1u << index
                        : (argument & 3) == 1 ? 1u << (inputBases[machine] + index & 0x1f)
                        : (argument & 3) == 3 && version1 ? 1u << (jumpPins[machine] + (index & 3) & 0x1f) : 0;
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

        public void OnPinsChanging(TimeInterval time)
        {
            if (used && ReadPins != 0)
            {
                Synchronize(time);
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
                engine.SetInputs((uint)(levels >> engine.PinBase), (uint)(mask >> engine.PinBase));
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
                    engine.SetUnwatchedPins((uint)(unwatched >> engine.PinBase), (uint)(unconnected >> engine.PinBase));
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
        private volatile bool inReset;
        private volatile uint lostRequests; // Lines as in Connections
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
        private const long PutGetRegisters = 0x128; // these only on RP2350
        private const long GpioBaseRegister = 0x168;
        private readonly bool version1;
        private readonly uint[] statusFlags = new uint[4];
        private readonly ushort[] program = new ushort[32];
        private readonly ushort[] forcedInstructions = new ushort[4];
        private readonly int[] inputBases = new int[4];
        private readonly int[] jumpPins = new int[4];
        private uint enabledMachines;
    }
}
