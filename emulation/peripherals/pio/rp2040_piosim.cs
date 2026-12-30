using Antmicro.Renode.Core;
using System;
using System.IO;
using Antmicro.Renode.Logging;

using Antmicro.Renode.Time;
using ELFSharp.ELF;

using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Utilities.Binding;
using Antmicro.Migrant;
using Antmicro.Renode.Peripherals.Bus;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Collections.Generic;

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
    // PIO simulated by the native library piosim. It is a CPU only because NativeBinder and halting need one.
    // Without a working library the C# engine is used
    public class RP2040PioSim : BaseCPU, IRP2040Peripheral, IGPIOReceiver, ITimeSink, IDisposable, IDoubleWordPeripheral, IWordPeripheral, IBytePeripheral, IKnownSize, INumberedGPIOOutput, IPioEngine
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
            this.pins = pins;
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
            var bus = machine.GetSystemBus(this);
            bus.Register(this, new BusRangeRegistration(new Antmicro.Renode.Core.Range(address, (ulong)Size)));
            bus.Register(this, new BusMultiRegistration(address + xorAliasOffset, aliasSize, "XOR"));
            bus.Register(this, new BusMultiRegistration(address + setAliasOffset, aliasSize, "SET"));
            bus.Register(this, new BusMultiRegistration(address + clearAliasOffset, aliasSize, "CLEAR"));
            if (TryLoad(libraryFile))
            {
                block = new PioBlock(this, machine, address, pioId, pins, this, InitialFrequency, () => HasAnyHaltingCondition);
            }
            else
            {
                block = new ManagedPioBlock(this, machine, address, pioId, pins, InitialFrequency, () => HasAnyHaltingCondition);
            }

            this.Log(LogLevel.Info, "PIO{0} successfuly created!", id);
        }

        // Fails when the library is missing, was built for another platform or is older than this class
        private bool TryLoad(string libraryFile)
        {
            try
            {
                if (!File.Exists(libraryFile))
                {
                    throw new FileNotFoundException("file not found");
                }
                binder = new NativeBinder(this, libraryFile);
                PioInitialize(pioId);
                return true;
            }
            catch (Exception e)
            {
                binder?.Dispose();
                binder = null;
                this.Log(LogLevel.Warning, "PIO{0}: can't use piosim from {1} ({2}), the C# model is used instead", pioId, libraryFile, e.Message);
                return false;
            }
        }

        // False when the C# model replaces the library
        public bool IsNative => binder != null;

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

        // Byte and halfword writes are replicated on all lanes of the 32-bit bus (datasheet 2.1.4)
        public void WriteByte(long offset, byte value) => WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        public void WriteWord(long offset, ushort value) => WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        public byte ReadByte(long offset) => (byte)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 3) * 8);
        public ushort ReadWord(long offset) => (ushort)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 2) * 8);

        public uint ReadDoubleWord(long offset) => block.ReadDoubleWord(offset);
        public void WriteDoubleWord(long offset, uint value) => block.WriteDoubleWord(offset, value);
        private void WriteAlias(long offset, uint value, Func<uint, uint, uint> operation) => block.WriteAlias(offset, value, operation);

        public long Frequency
        {
            get => block.Frequency;
            set => block.Frequency = value;
        }

        public ulong Cycle => block.Cycle;
        public bool DmaStreams
        {
            get => block.DmaStreams;
            set => block.DmaStreams = value;
        }
        public IPioPins Pins => pins;
        public GPIO IRQ0 => block.IRQ0;
        public GPIO IRQ1 => block.IRQ1;
        // 0-3: TX DREQ, 4-7: RX DREQ
        public IReadOnlyDictionary<int, IGPIO> Connections => block.Connections;

        public override void Start()
        {
            block.Start();
            base.Start();
        }

        public override void Reset()
        {
            base.Reset();
            block.Reset();
        }

        void IPioEngine.Reset() => PioReset(pioId);
        uint IPioEngine.Execute(uint cycles) => PioExecute(pioId, cycles);
        void IPioEngine.Write(uint offset, uint value) => PioWriteMemory(pioId, offset, value);
        uint IPioEngine.Read(uint offset) => PioReadMemory(pioId, offset);
        uint IPioEngine.FifoLevels => PioReadMemory(pioId, FifoLevelRegister);
        uint IPioEngine.Signals => PioSignals(pioId);
        ulong IPioEngine.Cycle => PioCycle(pioId);
        ulong IPioEngine.NextEvent => PioNextEvent(pioId);
        void IPioEngine.SetInputs(uint levels, uint mask) => PioSetInputs(pioId, levels, mask);
        void IPioEngine.StopOnPins(bool enable) => PioStopOnPins(pioId, enable ? 1u : 0u);
        void IPioEngine.ReportAllWrites(bool enable) => PioReportAllWrites(pioId, enable ? 1u : 0u);
        void IPioEngine.SetUnwatchedPins(uint unwatched, uint unconnected) => PioSetUnwatchedPins(pioId, unwatched, unconnected);
        // The memory is pinned by the block
        void IPioEngine.AttachStreams(uint[] memory) => PioAttachStreams(pioId, Marshal.UnsafeAddrOfPinnedArrayElement(memory, 0));

        public override void Dispose()
        {
            block.Dispose();
            if (IsNative)
            {
                PioDeinitialize(pioId);
            }
            base.Dispose();
        }

        public void OnGPIO(int number, bool value)
        {
        }

        // Required by BaseCPU, there is no program counter of the whole block
        public override RegisterValue PC
        {
            get => 0;
            set
            {
            }
        }

        public override ExecutionResult ExecuteInstructions(ulong numberOfInstructionsToExecute, out ulong numberOfExecutedInstructions)
        {
            // Only the first quantum gets here, see PioBlock
            TimeHandle.DeferredEnabled = false;
            numberOfExecutedInstructions = numberOfInstructionsToExecute;
            return ExecutionResult.Ok;
        }

        public override string Architecture => "RP2040_PIO";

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

        private readonly PioBlock block;
        private readonly IPioPins pins;
        private const uint FifoLevelRegister = 0x0c;
        private const long InitialFrequency = 1000000;

        public override ulong ExecutedInstructions => block.SimulatedCycle;

        private int pioId;

        [Transient]
        private NativeBinder binder;

        public long Size { get { return 0x1000; } }
        public const ulong aliasSize = 0x1000;
        public const ulong xorAliasOffset = 0x1000;
        public const ulong setAliasOffset = 0x2000;
        public const ulong clearAliasOffset = 0x3000;

        // Assigned by NativeBinder
#pragma warning disable 649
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
#pragma warning restore 649
    }
}

