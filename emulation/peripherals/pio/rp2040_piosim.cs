using Antmicro.Renode.Core;
using System;
using System.IO;
using Antmicro.Renode.Logging;

using Antmicro.Renode.Time;
using ELFSharp.ELF;

using Antmicro.Renode.Peripherals.DMA;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Utilities.Binding;
using Antmicro.Migrant;
using Antmicro.Renode.Peripherals.Bus;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Diagnostics;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Numerics;
using System.Threading;

namespace Antmicro.Renode.Peripherals.CPU
{
    // Delegate types for native PIO simulator bindings
    public delegate void ActionInt32(int arg);
    public delegate uint FuncInt32UInt32UInt32(int arg1, uint arg2);
    public delegate void ActionInt32UInt32UInt32(int arg1, uint arg2, uint arg3);
    public delegate void ActionInt32UInt32(int arg1, uint arg2);
    public delegate uint FuncUInt32Int32(int arg);
    public delegate ulong FuncUInt64Int32(int arg);
    public delegate void ActionInt32IntPtr(int arg1, IntPtr arg2);

    public static class PioSimPathExtension
    {
        public static void CreateSegmentDisplayTester(this Emulation emulation, string name)
        {
            var piosimPath = new PioSimPath();
            emulation.ExternalsManager.AddExternal(piosimPath, name);
        }
    }

    public class PioSimPath : IExternal
    {
        public string path;
    }
    // parts of this class can be left unmodified;
    // to integrate an external simulator you need to
    // look for comments in the code below
    public class RP2040PioSim : BaseCPU, IRP2040Peripheral, IGPIOReceiver, ITimeSink, IDisposable, IDoubleWordPeripheral, IWordPeripheral, IBytePeripheral, IKnownSize, INumberedGPIOOutput, IPioBlock
    {
        private static string GetSourceFileDirectory([CallerFilePath] string sourceFilePath = "")
        {
            return Path.GetDirectoryName(sourceFilePath);
        }

        private static string GetPioSimPath()
        {
            return Path.GetFullPath(GetSourceFileDirectory() + "/../../../piosim/");
        }

        private static string GetPioSimLibraryPath(string basepath)
        {
            string libraryName;
            if (RuntimeInformation.IsOSPlatform(OSPlatform.Windows))
            {
                // for windows there is delivered compiled version of piosim
                // environment to compile that is quite hard to setup correctly
                libraryName = "libpiosim.dll";
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                libraryName = "libpiosim.dylib";
            }
            else
            {
                libraryName = "libpiosim.so";
            }
            return Path.GetFullPath(basepath + "/" + libraryName);
        }

        public RP2040PioSim(string cpuType, IMachine machine, ulong address, IPioPins pins, uint id,
            Endianess endianness = Endianess.LittleEndian, CpuBitness bitness = CpuBitness.Bits32)
            : base(id + 100, cpuType, machine, endianness, bitness)
        {
            pioId = (int)id;
            // Get the directory of the executing assembly
            string piosimPath = "";
            if (EmulationManager.Instance.CurrentEmulation.ExternalsManager.TryGetByName("piosim_path", out PioSimPath result))
            {
                piosimPath = result.path;
            }
            else
            {
                piosimPath = GetPioSimPath();
            }
            string libraryFile = GetPioSimLibraryPath(piosimPath);
            binder = new NativeBinder(this, libraryFile);
            machine.GetSystemBus(this).Register(this, new BusRangeRegistration(new Antmicro.Renode.Core.Range(address, (ulong)Size)));
            this.pins = pins;
            IRQ0 = new GPIO();
            IRQ1 = new GPIO();
            Connections = new ReadOnlyDictionary<int, IGPIO>(Enumerable.Range(0, 8).ToDictionary(i => i, i => (IGPIO)new GPIO()));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
            machine.GetSystemBus(this).Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));
            PioInitialize(pioId);
            PioAttachStreams(pioId, Marshal.UnsafeAddrOfPinnedArrayElement(streamMemory, 0));
            this.address = address;
            pins.Attach(this, pioId);

            this.Log(LogLevel.Info, "PIO{0} successfuly created!", id);
        }

        [ConnectionRegion("XOR")]
        public virtual void WriteDoubleWordXor(long offset, uint value) => WriteAlias(offset, value, (a, b) => a ^ b);

        [ConnectionRegion("SET")]
        public virtual void WriteDoubleWordSet(long offset, uint value) => WriteAlias(offset, value, (a, b) => a | b);

        [ConnectionRegion("CLEAR")]
        public virtual void WriteDoubleWordClear(long offset, uint value) => WriteAlias(offset, value, (a, b) => a & ~b);

        [ConnectionRegion("XOR")]
        public virtual uint ReadDoubleWordXor(long offset) => ReadDoubleWord(offset);

        [ConnectionRegion("SET")]
        public virtual uint ReadDoubleWordSet(long offset) => ReadDoubleWord(offset);

        [ConnectionRegion("CLEAR")]
        public virtual uint ReadDoubleWordClear(long offset) => ReadDoubleWord(offset);

        // Registers without a value to modify (FIFOs, instruction memory, SMx_INSTR) and flags cleared by writing 1 take the written bits
        private void WriteAlias(long offset, uint value, Func<uint, uint, uint> operation)
        {
            bool plain = offset == 0x08 || (offset >= 0x10 && offset < 0x38) || (offset >= 0x48 && offset < 0xc8)
                || (offset >= 0xc8 && offset < 0x128 && (offset - 0xc8) % 0x18 == 0x10);
            Synchronize();
            MarkUsed();
            lock (this)
            {
                PioWriteMemory(pioId, (uint)offset, plain ? value : operation(PioReadMemory(pioId, (uint)offset), value));
                FindReadPins(offset, value);
            }
            UpdateInterrupts();
        }

        public long Frequency
        {
            get => frequency;
            set
            {
                frequency = value;
                Schedule(Now());
                uint newPerformance = (uint)Math.Max(1, value / 1000000);
                this.PerformanceInMips = newPerformance;
                this.Log(LogLevel.Debug, "Changing clock frequency to: {0} MIPS", newPerformance);
            }
        }

        public override void Start()
        {
            LoadPins();
            FindRequests();
            if (timeSource == null)
            {
                timeSource = machine.LocalTimeSource;
                scheduledTime = timeSource.ElapsedVirtualTime;
                timeSource.SyncHook += Synchronize;
            }
            base.Start();
        }

        public override void Reset()
        {
            base.Reset();

            lock (this)
            {
                used = false;
                Array.Clear(program);
                Array.Clear(forcedInstructions);
                Array.Clear(inputBases);
                Array.Clear(jumpPins);
                enabledMachines = 0;
                ReadPins = 0;
                PioReset(pioId);
                LoadPins();
                pins.Drive(pioId, PioCycle(pioId), 0, 0, 0, 0);
            }
            lock (interruptLock)
            {
                interruptLines = 0;
                IRQ0.Unset();
                IRQ1.Unset();
            }
        }

        private void LoadPins()
        {
            PioReportAllWrites(pioId, pins.Start() ? 1u : 0u);
            LoadInputs();
        }

        private void LoadInputs()
        {
            // Another thread may change a pin between reading and storing the levels
            uint levels;
            do
            {
                levels = (uint)pins.Inputs;
                PioSetInputs(pioId, levels, uint.MaxValue);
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
                LoadInputs();
            }
        }

        // This PIO has no thread that takes part in the synchronization of CPUs. It is executed up to the current time
        // - before every access to its registers, with the exact time of the core that makes it
        // - before a change of a pin that its program reads
        // - at the end of every quantum, for the changes that nobody asked about: pins, interrupts and DMA requests
        private void Synchronize()
        {
            Synchronize(Now());
        }

        private void Synchronize(TimeInterval now)
        {
            pins.Run(this, now);
        }

        private TimeInterval Now()
        {
            if (machine.SystemBus.TryGetCurrentCPU(out var cpu) && cpu is BaseCPU core && core != this)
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
                // 1000 ns * MIPS
                ulong elapsed = (now - scheduledTime).Ticks * PerformanceInMips + scheduleRemainder;
                scheduledTime = now;
                scheduledCycle += elapsed / 1000;
                scheduleRemainder = elapsed % 1000;
            }
        }

        public ulong ScheduledCycle
        {
            get
            {
                lock (scheduleLock)
                {
                    if (HasAnyHaltingCondition)
                    {
                        scheduledCycle = SimulatedCycle;
                    }
                    return scheduledCycle;
                }
            }
        }

        public ulong SimulatedCycle => PioCycle(pioId);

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
            PioStopOnPins(pioId, 1);
            return true;
        }

        public void EndTurns()
        {
            PioStopOnPins(pioId, 0);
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
                lock (this)
                {
                    return PioNextEvent(pioId);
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
            lock (this)
            {
                value = PioReadMemory(pioId, (uint)offset);
            }
            UpdateInterrupts();
            return value;
        }

        public virtual void WriteDoubleWord(long offset, uint value)
        {
            Synchronize();
            MarkUsed();
            lock (this)
            {
                PioWriteMemory(pioId, (uint)offset, value);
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
                enabledMachines |= PioReadMemory(pioId, 0) & 0xf;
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
                        jumpPins[machine] = (int)(PioReadMemory(pioId, (uint)offset) >> 24 & 0x1f);
                        break;
                    case 0x10: // INSTR
                        forcedInstructions[machine] = (ushort)value;
                        break;
                    case 0x14: // PINCTRL
                        inputBases[machine] = (int)(PioReadMemory(pioId, (uint)offset) >> 15 & 0x1f);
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

        // Byte and halfword writes are replicated on all lanes of the 32-bit bus (datasheet 2.1.4)
        public void WriteByte(long offset, byte value) => WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        public void WriteWord(long offset, ushort value) => WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        public byte ReadByte(long offset) => (byte)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 3) * 8);
        public ushort ReadWord(long offset) => (ushort)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 2) * 8);

        // The library only stores the change, so this is safe from any thread, also while the PIO is running
        public void OnPinsChanged(ulong levels, ulong mask, ulong? cycle)
        {
            if (used)
            {
                if ((ReadPins & mask) != 0)
                {
                    if (cycle.HasValue)
                    {
                        // The other block is already in this cycle, also when the time of this one is not scheduled yet
                        if (!HasAnyHaltingCondition)
                        {
                            RunTo(cycle.Value + 1);
                        }
                    }
                    else
                    {
                        Synchronize();
                    }
                }
                PioSetInputs(pioId, (uint)levels, (uint)mask);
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
                lock (this)
                {
                    return PioCycle(pioId);
                }
            }
        }

        public IPioPins Pins => pins;

        public GPIO IRQ0 { get; }
        public GPIO IRQ1 { get; }

        // 0-3: TX DREQ, 4-7: RX DREQ
        public IReadOnlyDictionary<int, IGPIO> Connections { get; }

        // The library stops when a FIFO level or an interrupt flag changes. The DMA runs then without the lock of this PIO,
        // because its transfers come back through the system bus
        private void Execute(uint steps, bool singleTurn)
        {
            if (used)
            {
                pins.GetSkippedPins(pioId, out var unwatched, out var unconnected);
                lock (this)
                {
                    PioSetUnwatchedPins(pioId, (uint)unwatched, (uint)unconnected);
                }
            }
            while (steps > 0)
            {
                uint streamed = used && DmaStreams ? BeginStreams(steps) : 0;
                ServiceRequests(streamed);
                lock (this)
                {
                    SetStreamSizes(streamed);
                    steps -= PioExecute(pioId, steps);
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

        // Transfers between memory and a FIFO are prepared for the whole batch, the library moves the words in the right cycles.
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
            lock (this)
            {
                return PioSignals(pioId);
            }
        }

        private uint FifoLevels()
        {
            lock (this)
            {
                return PioReadMemory(pioId, FifoLevelRegister);
            }
        }

        public override void Dispose()
        {
            if (timeSource != null)
            {
                timeSource.SyncHook -= Synchronize;
            }
            lock (this)
            {
                PioDeinitialize(pioId);

                base.Dispose();
            }
            // [Here goes an invocation disposing the external simulator (if needed)]
            // [This can be used to clean all unmanaged resources used to communicate with the simulator]
        }

        public void OnGPIO(int number, bool value)
        {
            if (!IsStarted)
            {
                return;
            }

            // [Here goes an invocation triggering an IRQ in the external simulator]
        }

        public virtual void SetRegisterValue32(int register, uint value)
        {
            // [Here goes an invocation setting the register value in the external simulator]
        }

        public virtual uint GetRegisterValue32(int register)
        {
            // [Here goes an invocation reading the register value from the external simulator]
            return 0;
        }

        public override ExecutionResult ExecuteInstructions(ulong numberOfInstructionsToExecute, out ulong numberOfExecutedInstructions)
        {
            // Only the first quantum gets here, see Synchronize
            TimeHandle.DeferredEnabled = false;
            numberOfExecutedInstructions = numberOfInstructionsToExecute;
            return ExecutionResult.Ok;
        }

        public override string Architecture => "RP2040_PIO";

        public override RegisterValue PC
        {
            get
            {
                return GetRegisterValue32(PCRegisterId);
            }

            set
            {
                SetRegisterValue32(PCRegisterId, value);
            }
        }

        [Export]
        protected virtual void LogAsCpu(int level, string s)
        {
            this.Log((LogLevel)level, s);
        }

        // The library is shared by all PIO blocks and calls the object that was created last
        [Export]
        protected virtual void DrivePins(uint id, ulong cycle, uint levels, uint enables, uint rose, uint fell)
        {
            pins.Drive((int)id, cycle, levels, enables, rose, fell);
        }

        private readonly IPioPins pins;
        private readonly object interruptLock = new object();
        private long frequency = 1000000;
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
        private const uint FifoLevelRegister = 0x0c;
        private const uint TxFifoRegister = 0x10; // RX FIFOs follow

        // Shared with the library, for every line: number of prepared words, number of used words, words
        private const int StreamCapacity = 256;
        private const int StreamStride = StreamCapacity + 2;
        private readonly uint[] streamMemory = GC.AllocateArray<uint>(8 * StreamStride, pinned: true);
        private readonly IDmaStream[] streams = new IDmaStream[8];
        private readonly uint[] streamSizes = new uint[8];
        private readonly int[] streamVersions = new int[8];
        private readonly (IDmaWithStreams Dma, int Number)[] requests = new (IDmaWithStreams, int)[8];
        private readonly ulong address;
        private const long InstructionMemory = 0x48;
        private const long MachineRegisters = 0xc8;
        private const long MachineStride = 0x18;
        private readonly ushort[] program = new ushort[32];
        private readonly ushort[] forcedInstructions = new ushort[4];
        private readonly int[] inputBases = new int[4];
        private readonly int[] jumpPins = new int[4];
        private uint enabledMachines;

        public override ulong ExecutedInstructions => Cycle;

        // [This needs to be mapped to the id of the Program Counter register used by the simulator]
        private const int PCRegisterId = 0;
        private int pioId;

        [Transient]
        private NativeBinder binder;

        public long Size { get { return 0x1000; } }
        public const ulong aliasSize = 0x1000;
        public const ulong xorAliasOffset = 0x1000;
        public const ulong setAliasOffset = 0x2000;
        public const ulong clearAliasOffset = 0x3000;

        [Import]
        private ActionInt32 PioInitialize;

        [Import]
        private ActionInt32 PioReset;

        [Import]
        private ActionInt32 PioDeinitialize;

        [Import]
        private FuncInt32UInt32UInt32 PioExecute;

        [Import]
        private ActionInt32UInt32UInt32 PioWriteMemory;

        [Import]
        private FuncInt32UInt32UInt32 PioReadMemory;

        [Import]
        private ActionInt32UInt32UInt32 PioSetInputs;

        [Import]
        private FuncUInt32Int32 PioSignals;

        [Import]
        private FuncUInt64Int32 PioCycle;

        [Import]
        private FuncUInt64Int32 PioNextEvent;

        [Import]
        private ActionInt32UInt32 PioStopOnPins;

        [Import]
        private ActionInt32UInt32 PioReportAllWrites;

        [Import]
        private ActionInt32UInt32UInt32 PioSetUnwatchedPins;

        [Import]
        private ActionInt32IntPtr PioAttachStreams;
    }
}

