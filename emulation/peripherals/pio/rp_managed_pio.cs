/**
 * rp_managed_pio.cs
 *
 * Copyright (c) 2026 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

//
// PIO of RP2040, written only from chapter 3 of the RP2040 datasheet, and of RP2350 (version 1), written from the register and
// instruction descriptions of pico-sdk. It needs no external library.
// It talks to the pins only through IPioPins (output levels, output enables, inputs), so it does not depend on a specific GPIO or clock model.
//
// Time, DMA, interrupts and the other PIO block are handled by PioBlock, which is common for all PIO models. The engine goes from event
// to event: state machines that wait for a FIFO, a pin or an IRQ cost nothing until what they wait for changes.
//
using System;
using System.Collections.Concurrent;
using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.CPU;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public abstract class RpManagedPioBase : IDoubleWordPeripheral, IWordPeripheral, IBytePeripheral, IKnownSize, IDataRequestSource, IBlockResettable, IInformedOfReset, IDisposable
    {
        // version: 0 on RP2040, 1 on RP2350
        protected RpManagedPioBase(IMachine machine, ulong address, int id, IPioPins pins, int version, long frequency)
        {
            this.machine = machine;
            block = new ManagedPioBlock(machine, address, id, pins, version, frequency);
            engine = block.Engine;
            Pins = pins;

            var bus = machine.GetSystemBus(this);
            bus.Register(this, new BusMultiRegistration(address + 0x1000, 0x1000, "XOR"));
            bus.Register(this, new BusMultiRegistration(address + 0x2000, 0x1000, "SET"));
            bus.Register(this, new BusMultiRegistration(address + 0x3000, 0x1000, "CLEAR"));

            machine.StateChanged += OnMachineStateChanged;
            Reset();
        }

        public void Reset() => block.Reset();
        public void ResetBlock() => block.ResetBlock();
        public bool InReset
        {
            get => block.InReset;
            set => block.InReset = value;
        }

        public void Dispose()
        {
            machine.StateChanged -= OnMachineStateChanged;
            block.Dispose();
        }

        public uint ReadDoubleWord(long offset) => block.ReadDoubleWord(offset);
        public void WriteDoubleWord(long offset, uint value) => block.WriteDoubleWord(offset, value);
        private void WriteAlias(long offset, uint value, Func<uint, uint, uint> operation) => block.WriteAlias(offset, value, operation);

        // Byte and halfword writes are replicated on all lanes of the 32-bit bus (datasheet 2.1.4)
        public void WriteByte(long offset, byte value) => WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        public void WriteWord(long offset, ushort value) => WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        public byte ReadByte(long offset) => (byte)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 3) * 8);
        public ushort ReadWord(long offset) => (ushort)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 2) * 8);

        [ConnectionRegion("XOR")] public void WriteXor(long offset, uint value) => WriteAlias(offset, value, (a, b) => a ^ b);
        [ConnectionRegion("SET")] public void WriteSet(long offset, uint value) => WriteAlias(offset, value, (a, b) => a | b);
        [ConnectionRegion("CLEAR")] public void WriteClear(long offset, uint value) => WriteAlias(offset, value, (a, b) => a & ~b);
        [ConnectionRegion("XOR")] public uint ReadXor(long offset) => ReadDoubleWord(offset);
        [ConnectionRegion("SET")] public uint ReadSet(long offset) => ReadDoubleWord(offset);
        [ConnectionRegion("CLEAR")] public uint ReadClear(long offset) => ReadDoubleWord(offset);

        // For checks: writes every change of the pin outputs as "system clock number, levels, enables"
        public void StartTrace(string path) => engine.StartTrace(path);
        public void StopTrace() => engine.StopTrace();

        public string Statistics => engine.Statistics;

        // System clock in Hz
        public long Frequency
        {
            get => block.Frequency;
            set => block.Frequency = value;
        }

        // Number of the current system clock cycle, the same as in IPioPins.Driven
        public ulong Cycle => block.Cycle;
        public IPioPins Pins { get; }
        public bool DmaStreams
        {
            get => block.DmaStreams;
            set => block.DmaStreams = value;
        }

        // Runs a fixed number of clocks past the current time
        public void RunAhead(uint steps) => block.RunAhead(steps);

        public long Size => 0x1000;
        public GPIO IRQ0 => block.IRQ0;
        public GPIO IRQ1 => block.IRQ1;
        // 0-3: TX DREQ, 4-7: RX DREQ
        public IReadOnlyDictionary<int, IGPIO> Connections => block.Connections;

        public int GetRequestLevel(int line) => block.HasNoRequests(line) ? 0 : engine.GetRequestLevel(line);
        public ulong GetRequestTotal(int line) => engine.GetRequestTotal(line);

        private void OnMachineStateChanged(IMachine source, MachineStateChangedEventArgs state)
        {
            if(state.CurrentState == MachineStateChangedEventArgs.State.Started) block.Start();
        }

        private readonly IMachine machine;
        private readonly ManagedPioBlock block;
        private readonly ManagedPioEngine engine;
    }

    // Accesses to the registers right after a written instruction
    public class ManagedPioBlock : PioBlock
    {
        public ManagedPioBlock(IMachine machine, ulong address, int id, IPioPins pins, int version, long frequency)
            : this(machine, address, id, pins, new ManagedPioEngine(id, pins, version), frequency)
        {
        }

        private ManagedPioBlock(IMachine machine, ulong address, int id, IPioPins pins, ManagedPioEngine engine, long frequency)
            : base(machine, address, id, pins, engine, frequency)
        {
            this.machine = machine;
            Engine = engine;
        }

        public ManagedPioEngine Engine { get; }

        public override void Reset()
        {
            forcedCpu = null;
            base.Reset();
        }

        public override void Dispose()
        {
            base.Dispose();
            Engine.StopTrace();
        }

        public override uint ReadDoubleWord(long offset)
        {
            if(forcedCpu != null)
            {
                // Only a read by the very next CPU instruction still sees the state before the written instruction is executed
                if(IsNextInstruction()) return ReadWithoutSynchronization(() => Engine.ReadBeforeForced((uint)offset));
                forcedCpu = null;
            }
            return base.ReadDoubleWord(offset);
        }

        public override void WriteDoubleWord(long offset, uint value)
        {
            forcedCpu = null;
            base.WriteDoubleWord(offset, value);
            RememberForcedWrite(offset);
        }

        public override void WriteAlias(long offset, uint value, Func<uint, uint, uint> operation)
        {
            forcedCpu = null;
            base.WriteAlias(offset, value, operation);
            RememberForcedWrite(offset);
        }

        // If the quantum ends between a write to SMx_INSTR and the next CPU instruction, its cycles wait.
        // Otherwise that instruction would already see the state after the execution
        protected override bool Postpone()
        {
            var cpu = forcedCpu;
            if(cpu == null || postponed || cpu.PC.RawValue != NextAfterForced()) return false;
            postponed = true;
            return true;
        }

        private ulong NextAfterForced() => forcedPc + InstructionSize(machine.SystemBus.ReadWord(forcedPc));

        // Renode does not advance time inside a block of instructions, so a distance of one instruction is detected from the CPU address.
        private bool IsNextInstruction()
        {
            return machine.SystemBus.TryGetCurrentCPU(out var cpu) && cpu == forcedCpu && cpu.PC.RawValue == NextAfterForced();
        }

        // Length of a Thumb instruction. On a Cortex-M33 the store can take 4 bytes
        private static ulong InstructionSize(ushort first) => first >> 11 >= 0x1d ? 4u : 2u;

        private void RememberForcedWrite(long offset)
        {
            // On RP2350 the next instruction already sees the state after the execution (measured on a Pico 2 H)
            if(Engine.Version != 0 || offset < 0xc8 || offset >= 0x128 || (offset - 0xc8) % 0x18 != 0x10) return;
            if(machine.SystemBus.TryGetCurrentCPU(out var cpu)) { forcedPc = cpu.PC.RawValue; postponed = false; forcedCpu = cpu; }
        }

        private readonly IMachine machine;
        private volatile ICPU forcedCpu;
        private ulong forcedPc;
        private bool postponed;
    }

    public class ManagedPioEngine : IPioEngine
    {
        public ManagedPioEngine(int id, IPioPins pins, int version)
        {
            Version = version;
            version1 = version == 1;
            interruptMask = version1 ? 0xffffu : 0xfffu;
            this.id = id;
            this.pins = pins;
            for(var i = 0; i < SmCount; i++)
            {
                sm[i] = new StateMachine(this, i);
            }
        }

        public int Version { get; }
        public int PinBase { get; private set; }

        public void Reset()
        {
            var flagsBefore = irqFlags;
            irqFlags = 0;
            Array.Clear(instructions, 0, instructions.Length);
            foreach(var s in sm) s.Reset();
            fdebug = 0; syncBypass = 0; inputs = gpioInputs = previousInputs = 0; inputsPending = false; nextInputs = ulong.MaxValue;
            padOut = 0; padOe = 0; restoreAt = ulong.MaxValue; rose = 0; fell = 0; pinsSkipped = false; stopOnPins = false; fifoMoved = 0; irqChanged = false;
            inte0 = inte1 = intf0 = intf1 = 0;
            PinBase = 0;
            if(version1) ResetFlags(flagsBefore);
            newInputs.Clear();
            events.Clear();
        }

        public ulong Cycle => cycle;

        public uint Signals
        {
            get
            {
                var r = RawInterrupts();
                return ((r & inte0 | intf0) != 0 ? 1u : 0) | ((r & inte1 | intf1) != 0 ? 2u : 0) | (r >> 4 & 0xf) << 8 | (r & 0xf) << 12;
            }
        }

        public uint FifoLevels => ReadBeforeForced(0x0c);

        public ulong NextEvent
        {
            get
            {
                if(!newInputs.IsEmpty || !newFlags.IsEmpty) return cycle;
                var next = Math.Min(nextFlags, restoreAt);
                foreach(var s in sm)
                {
                    if(s.Active) next = Math.Min(next, s.Due >> 8);
                    if(s.Parked == Stall.Pin) next = Math.Min(next, nextInputs);
                    next = Math.Min(next, s.ForcedAt);
                }
                return Math.Max(next, cycle);
            }
        }

        public void SetInputs(uint levels, uint mask) => newInputs.Enqueue(new InputEvent { Mask = mask, Value = levels & mask });
        public void StopOnPins(bool enable) => stopOnPins = enable;
        public void ReportAllWrites(bool enable) => reportAllWrites = enable;
        public void SetUnwatchedPins(uint unwatched, uint unconnected) { this.unwatched = unwatched; this.unconnected = unconnected; }
        public void AttachStreams(uint[] memory) => streams = memory;

        public void StartTrace(string path) => trace = new System.IO.StreamWriter(path);
        public void StopTrace() { trace?.Dispose(); trace = null; }
        public string Statistics => $"cycles={cycle} executed={executed} runs={runs}";

        public int GetRequestLevel(int line)
        {
            var s = sm[line & 3];
            return line < SmCount ? Math.Max(0, s.TxDepth - s.Tx.Count) : s.Rx.Count;
        }

        public ulong GetRequestTotal(int line) => line < SmCount ? sm[line].TxTaken : sm[line & 3].RxAdded;

        // A written instruction is executed before any other access, however short the time between them was
        public uint Read(uint offset)
        {
            FlushForced();
            TakeFlags();
            return ReadBeforeForced(offset);
        }

        public uint ReadBeforeForced(uint offset)
        {
            if(offset >= 0x20 && offset < 0x30)
            {
                var s = sm[(offset - 0x20) / 4];
                if(s.Rx.Count == 0)
                {
                    fdebug |= 1u << (8 + s.Index);
                    return s.ReadEmptyFifo();
                }
                var word = s.Rx.Dequeue();
                Wake(s, Stall.Rx);
                return word;
            }
            if(offset >= 0xc8 && offset < 0x128)
            {
                return sm[(offset - 0xc8) / 0x18].ReadRegister((offset - 0xc8) % 0x18);
            }
            if(version1 && offset >= 0x128)
            {
                if(offset < 0x168) return sm[(offset - 0x128) / 0x10].ReadEntry((offset - 0x128) / 4 & 3);
                if(offset == 0x168) return (uint)PinBase;
                offset -= InterruptRegistersShift;
            }
            uint r = 0;
            switch(offset)
            {
            case 0x00: foreach(var s in sm) if(s.Enabled) r |= 1u << s.Index; return r;
            case 0x04:
                foreach(var s in sm)
                {
                    r |= (s.Tx.Count == 0 ? 1u : 0) << (24 + s.Index);
                    r |= (s.Tx.Count >= s.TxDepth ? 1u : 0) << (16 + s.Index);
                    r |= (s.Rx.Count == 0 ? 1u : 0) << (8 + s.Index);
                    r |= (s.RxFull ? 1u : 0) << s.Index;
                }
                return r;
            case 0x08:
                // While the stall lasts, the flag is set again right after it is cleared
                foreach(var s in sm) if(s.Enabled && s.Parked == Stall.Tx) fdebug |= 1u << (24 + s.Index); else if(s.Enabled && s.Parked == Stall.Rx) fdebug |= 1u << s.Index;
                return fdebug;
            case 0x0c: foreach(var s in sm) r |= (uint)(s.Tx.Count | s.Rx.Count << 4) << (8 * s.Index); return r;
            case 0x30: return irqFlags;
            case 0x38: return syncBypass;
            case 0x3c: return padOut;
            case 0x40: return padOe;
            case 0x44: return (uint)Version << 28 | 32u << 16 | 4u << 8 | 4u;
            case 0x128: return RawInterrupts();
            case 0x12c: return inte0;
            case 0x130: return intf0;
            case 0x134: return RawInterrupts() & inte0 | intf0;
            case 0x138: return inte1;
            case 0x13c: return intf1;
            case 0x140: return RawInterrupts() & inte1 | intf1;
            }
            return 0;
        }

        public void Write(uint offset, uint value)
        {
            // Keep the order of CPU writes (e.g. PINCTRL restored after SMx_INSTR in the SDK's pio_sm_set_consecutive_pindirs)
            FlushForced();
            TakeFlags();
            WriteRegister(offset, value);
            // PINCTRL, EXECCTRL and a restart change what OUT_STICKY holds
            if(stickyMachines != 0) FindRestore();
        }

        private void WriteRegister(uint offset, uint value)
        {
            if(offset >= 0x10 && offset < 0x20)
            {
                var s = sm[(offset - 0x10) / 4];
                if(s.Tx.Count >= s.TxDepth)
                {
                    fdebug |= 1u << (16 + s.Index);
                    return;
                }
                s.PushTx(value);
                return;
            }
            if(offset >= 0x48 && offset < 0xc8)
            {
                instructions[(offset - 0x48) / 4] = (ushort)value;
                WakeAll(Stall.Any);
                return;
            }
            if(offset >= 0xc8 && offset < 0x128)
            {
                sm[(offset - 0xc8) / 0x18].WriteRegister((offset - 0xc8) % 0x18, value);
                return;
            }
            if(version1 && offset >= 0x128)
            {
                if(offset < 0x168)
                {
                    sm[(offset - 0x128) / 0x10].WriteEntry((offset - 0x128) / 4 & 3, value);
                    return;
                }
                if(offset == 0x168)
                {
                    ReportSkippedPins();
                    PinBase = (int)(value & 0x10);
                    ReportPins();
                    return;
                }
                offset -= InterruptRegistersShift;
            }
            switch(offset)
            {
            case 0x00:
                foreach(var s in sm)
                {
                    if((value >> (4 + s.Index) & 1) != 0) s.Restart();
                    if((value >> (8 + s.Index) & 1) != 0) s.RestartDivider();
                    var enable = (value >> s.Index & 1) != 0;
                    if(enable && !s.Enabled)
                    {
                        s.Enabled = true;
                        s.Unpark(cycle);
                        s.ResumeDelay();
                    }
                    else if(!enable && s.Enabled) s.HoldDelay();
                    s.Enabled = enable;
                }
                break;
            case 0x08: fdebug &= ~value; break;
            case 0x30: SetFlags(irqFlags & ~value, cycle); break;
            case 0x34: SetFlags(irqFlags | value & 0xff, cycle); break;
            case 0x38: syncBypass = value; break;
            case 0x12c: inte0 = value & interruptMask; break;
            case 0x130: intf0 = value & interruptMask; break;
            case 0x138: inte1 = value & interruptMask; break;
            case 0x13c: intf1 = value & interruptMask; break;
            }
        }

        private void FlushForced()
        {
            foreach(var s in sm) if(s.ForcedAt != ulong.MaxValue) s.ExecuteForced();
        }

        private uint RawInterrupts()
        {
            uint r = irqFlags << 8 & interruptMask;
            foreach(var s in sm)
            {
                r |= (s.Rx.Count != 0 ? 1u : 0) << s.Index;
                r |= (s.Tx.Count < s.TxDepth ? 1u : 0) << (4 + s.Index);
            }
            return r;
        }

        // ---- IRQ flags ----

        // The flags of the neighbours are copies. Every change goes with the cycle from which it is visible, like a change of a pin

        // Flags of this block, of the previous one or of the next one
        private uint Flags(int block) => block == 0 ? irqFlags : neighbourFlags[block - 1];

        private void ClearChanges()
        {
            levelMask = dirMask = 0; irqSet = irqClear = 0; neighbourChanges = false;
            if(version1) { Array.Clear(neighbourSet); Array.Clear(neighbourClear); }
        }

        private void ChangeFlag(int block, uint flag, bool set)
        {
            if(block == 0)
            {
                if(set) irqSet |= flag; else irqClear |= flag;
                return;
            }
            if(set) neighbourSet[block - 1] |= flag; else neighbourClear[block - 1] |= flag;
            neighbourChanges = true;
        }

        // Changes made by instructions of one cycle. Waking up a stalled instruction may execute it, so that is the last step
        private void ApplyFlags(ulong visible)
        {
            if((irqSet | irqClear) == 0 && !neighbourChanges) return;
            irqChanged = true;
            if((irqSet | irqClear) != 0)
            {
                lastSet = irqSet; lastSetVisible = visible;
                irqFlags = irqFlags & ~irqClear | irqSet;
                TellNeighbours(visible);
            }
            for(var i = 0; neighbourChanges && i < 2; i++)
            {
                if((neighbourSet[i] | neighbourClear[i]) == 0) continue;
                // The neighbour answers with all its flags, if it exists
                neighbourFlags[i] = neighbourFlags[i] & ~neighbourClear[i] | neighbourSet[i];
                outgoing.Enqueue(new FlagEvent { When = visible, Block = i, IsWrite = true, Set = neighbourSet[i], Clear = neighbourClear[i] });
            }
            if(executing) SendFlags();
            WakeAll(Stall.Irq, visible);
        }

        private void SetFlags(uint flags, ulong visible)
        {
            irqFlags = flags;
            TellNeighbours(visible);
            WakeAll(Stall.Irq, visible);
        }

        private void TellNeighbours(ulong visible)
        {
            if(!version1) return;
            outgoing.Enqueue(new FlagEvent { When = visible, Set = irqFlags });
            if(executing) SendFlags();
        }

        public void WriteFlags(ulong when, uint set, uint clear) => newFlags.Enqueue(new FlagEvent { When = when, IsWrite = true, Set = set, Clear = clear });
        public void SetNeighbourFlags(int neighbour, ulong when, uint flags) => newFlags.Enqueue(new FlagEvent { When = when, Block = neighbour, Set = flags });

        public void SendFlags()
        {
            while(outgoing.TryDequeue(out var e))
            {
                if(e.IsWrite) pins.GetNeighbour(id, e.Block == 0 ? -1 : 1)?.OnFlagsWritten(e.When, e.Set, e.Clear);
                else
                {
                    pins.GetNeighbour(id, -1)?.OnNeighbourFlags(1, e.When, e.Set);
                    pins.GetNeighbour(id, 1)?.OnNeighbourFlags(0, e.When, e.Set);
                }
            }
        }

        public void TakeFlags()
        {
            while(newFlags.TryDequeue(out var e))
            {
                flagEvents.Add(e);
                nextFlags = Math.Min(nextFlags, e.When);
            }
            if(nextFlags > cycle) return;
            nextFlags = ulong.MaxValue;
            var written = false;
            foreach(var e in flagEvents)
            {
                if(e.When > cycle) nextFlags = Math.Min(nextFlags, e.When);
                else if(!e.IsWrite) neighbourFlags[e.Block] = e.Set;
                else
                {
                    // Set wins over clear in the same cycle, whichever block does it
                    if(lastSetVisible != e.When) { lastSet = 0; lastSetVisible = e.When; }
                    lastSet |= e.Set;
                    irqFlags = irqFlags & ~e.Clear | lastSet & (e.Set | e.Clear);
                    written = true;
                }
            }
            flagEvents.RemoveAll(e => e.When <= cycle);
            WakeAll(Stall.Irq);
            if(!written) return;
            irqChanged = true;
            TellNeighbours(cycle);
        }

        // The neighbours are not reset, what is known about them stays
        private void ResetFlags(uint flagsBefore)
        {
            while(newFlags.TryDequeue(out var e)) flagEvents.Add(e);
            foreach(var e in flagEvents) if(!e.IsWrite) neighbourFlags[e.Block] = e.Set;
            flagEvents.Clear();
            nextFlags = ulong.MaxValue;
            if(flagsBefore != 0) TellNeighbours(cycle);
        }

        // ---- Time ----

        public uint Execute(uint cycles)
        {
            var start = cycle;
            var target = start + cycles;
            var limit = target << 8;
            running = executing = true;
            pinsReported = false;
            runs++;
            try
            {
                TakeInputs(SynchronizerLatency);
                irqChanged = false;
                TakeFlags();
                if(irqChanged) return 0; // the caller updates the interrupt lines
                if(!ServeStreams(0)) return 0;
                var interruptLines = Signals & 3;
                while(true)
                {
                    // Time of the next event. Input changes matter only for a state machine that waits for them or executes something
                    var next = ulong.MaxValue;
                    var waitingForPin = false;
                    StateMachine forced = null;
                    foreach(var s in sm)
                    {
                        if(s.Active && s.Due < next) next = s.Due;
                        waitingForPin |= s.Parked == Stall.Pin;
                        if(s.ForcedAt != ulong.MaxValue && (forced == null || s.ForcedAt < forced.ForcedAt)) forced = s;
                    }
                    var t = Math.Min(next == ulong.MaxValue ? next : next >> 8, restoreAt);
                    if(waitingForPin) t = Math.Min(t, nextInputs);
                    if(nextFlags <= t && (forced == null || nextFlags <= forced.ForcedAt))
                    {
                        if(nextFlags >= target) break;
                        cycle = Math.Max(cycle, nextFlags);
                        irqChanged = false;
                        TakeFlags();
                        if(irqChanged) return (uint)(cycle - start);
                        continue;
                    }
                    if(forced != null && forced.ForcedAt <= t)
                    {
                        if(forced.ForcedAt >= target) break;
                        cycle = Math.Max(cycle, forced.ForcedAt);
                        ApplyInputs();
                        forced.ExecuteForced();
                        // It may have done anything, the caller checks it
                        return (uint)(cycle - start);
                    }
                    if(t >= target) break;
                    if(t > cycle) cycle = t;
                    ApplyInputs();

                    ClearChanges(); fifoMoved = 0; irqChanged = false;
                    foreach(var s in sm)
                    {
                        s.HoldPins();
                        if(s.Active && s.Due >> 8 <= cycle) { executed++; s.Step(limit); }
                    }

                    if((levelMask | dirMask) != 0) ApplyPads();
                    FindRestore();
                    ApplyFlags(cycle + 1);
                    var stop = stopOnPins && pinsReported;
                    if(fifoMoved != 0 || irqChanged || stop)
                    {
                        cycle++;
                        // The other blocks have to see the answer to their changes before they go on
                        TakeFlags();
                        var served = ServeStreams(fifoMoved);
                        if(served && !stop && !irqChanged && (Signals & 3) == interruptLines) continue;
                        if(cycle >= target) ReportSkippedPins();
                        return (uint)(cycle - start);
                    }
                }
                cycle = target;
                ReportSkippedPins();
                return cycles;
            }
            finally
            {
                running = executing = false;
            }
        }

        // Moves words between FIFOs and streams. Returns false when the caller has to serve one of the moved FIFOs or a stream has ended
        private bool ServeStreams(uint moved)
        {
            var served = true;
            for(var i = 0; i < SmCount; i++)
            {
                var s = sm[i];
                var tx = i * StreamStride;
                var count = streams[tx];
                if(count != 0)
                {
                    while(streams[tx + 1] < count && s.Tx.Count < s.TxDepth) s.PushTx(streams[tx + 2 + streams[tx + 1]++]);
                    served &= streams[tx + 1] < count || s.Tx.Count >= s.TxDepth;
                }
                var rx = (SmCount + i) * StreamStride;
                count = streams[rx];
                if(count != 0)
                {
                    while(streams[rx + 1] < count && s.Rx.Count != 0)
                    {
                        streams[rx + 2 + streams[rx + 1]++] = s.Rx.Dequeue();
                        Wake(s, Stall.Rx);
                    }
                    served &= streams[rx + 1] < count || s.Rx.Count == 0;
                }
                served &= (moved >> i & 1) == 0 || s.Tx.Count >= s.TxDepth;
                served &= (moved >> (4 + i) & 1) == 0 || s.Rx.Count == 0;
            }
            return served;
        }

        // ---- Pins ----

        // With OUT_STICKY a state machine repeats its last OUT, SET or MOV to the pins or their directions in every cycle of the system
        // clock, also while it is stopped or stalled. The state machine with the highest number wins, and a side-set wins in its own cycle
        // (measured on RP2350 with tests/hardware/pio_sticky_questions). Cycles that change nothing are skipped, so only the next one
        // after another write matters
        private void FindRestore()
        {
            restoreAt = ulong.MaxValue;
            if(stickyMachines == 0) return;
            levelMask = dirMask = 0;
            foreach(var s in sm) s.HoldPins();
            if(((levelValue ^ padOut) & levelMask | (dirValue ^ padOe) & dirMask) != 0) restoreAt = cycle + 1;
            levelMask = dirMask = 0;
        }

        private void ApplyPads()
        {
            var newOut = padOut & ~levelMask | levelValue & levelMask;
            var newOe = padOe & ~dirMask | dirValue & dirMask;
            var levels = newOut ^ padOut;
            var enables = newOe ^ padOe;
            // A released pin keeps its last level, so that level has to be known first
            if(enables != 0) ReportSkippedPins();
            padOut = newOut; padOe = newOe;
            if((levels | enables) != 0) trace?.WriteLine($"{cycle} {padOut:x8} {padOe:x8}");

            // The receiver sees only the last level of an unwatched pin, so its edges are followed here
            var own = levels & unwatched & newOe & ~enables;
            if(own != 0)
            {
                rose |= own & newOut;
                fell |= own & ~newOut;
                AddInputs(newOut, own, 1 + SynchronizerLatency);
            }
            var watched = (levels & ~unwatched | enables) & ~unconnected;
            if(reportAllWrites || watched != 0 || !running && (levels | enables) != 0) ReportPins();
            else if((levels | enables) != 0) pinsSkipped = true;
        }

        private void ReportPins()
        {
            var r = rose;
            var f = fell;
            rose = fell = 0;
            pinsSkipped = false;
            pinsReported = true;
            pins.Drive(id, cycle, (ulong)padOut << PinBase, (ulong)padOe << PinBase, (ulong)r << PinBase, (ulong)f << PinBase);
            // The pads follow in the next cycle, then the synchronizers
            TakeInputs(1 + SynchronizerLatency);
        }

        private void ReportSkippedPins()
        {
            if(pinsSkipped) ReportPins();
        }

        private void TakeInputs(uint latency)
        {
            while(newInputs.TryDequeue(out var e)) AddInputs(e.Value, e.Mask, latency);
        }

        private void AddInputs(uint levels, uint mask, uint latency)
        {
            var direct = mask & syncBypass;
            var bypassed = cycle + latency - (version1 ? 1 : SynchronizerLatency);
            nextInputs = Math.Min(nextInputs, direct != 0 ? bypassed : cycle + latency);
            if(direct != 0) events.Enqueue(new InputEvent { When = bypassed, Everywhere = version1, Mask = direct, Value = levels & direct }, true);
            var synchronized = mask & ~syncBypass;
            if(synchronized != 0) events.Enqueue(new InputEvent { When = cycle + latency, Mask = synchronized, Value = levels & synchronized }, false);
        }

        // Input changes that passed the synchronizers
        private void ApplyInputs()
        {
            if(nextInputs <= cycle) TakeEvents();
        }

        private void TakeEvents()
        {
            while(events.Count != 0 && events.Peek().When <= cycle)
            {
                var e = events.Dequeue();
                if(!inputsPending || e.When != inputsChanged) previousInputs = gpioInputs;
                inputsChanged = e.When;
                inputsPending = true;
                gpioInputs = gpioInputs & ~e.Mask | e.Value;
                if(e.Everywhere) previousInputs = previousInputs & ~e.Mask | e.Value;
            }
            inputsPending = inputsChanged == cycle;
            inputs = inputsPending ? previousInputs : gpioInputs;
            nextInputs = inputsPending ? inputsChanged + 1 : ulong.MaxValue;
            if(events.Count != 0) nextInputs = Math.Min(nextInputs, events.Peek().When);
            WakeAll(Stall.Pin);
        }

        private void Wake(StateMachine s, Stall reason)
        {
            if(s.Parked == reason) s.Unpark(cycle);
        }

        private void WakeAll(Stall reason) => WakeAll(reason, cycle);

        private void WakeAll(Stall reason, ulong at)
        {
            var now = cycle;
            cycle = at;
            foreach(var s in sm) if(s.Parked != Stall.None && (reason == Stall.Any || s.Parked == reason)) s.Unpark(at);
            cycle = now;
        }

        private readonly IPioPins pins;
        private readonly int id;
        // Clocks between a write to SMx_INSTR and its execution. The datasheet gives no value.
        // On a Pico H the very next instruction reads the state before the execution, and with one nop in between the state after it, for any clock divider.
        // With immediate execution the SDK's pio_sm_drain_tx_fifo leaves the last word in the OSR and the pico-examples i2c program hangs.
        private const uint ExecLatency = 2;
        private const uint SynchronizerLatency = 2;
        private const int StreamStride = 258; // see IPioEngine.AttachStreams
        private readonly StateMachine[] sm = new StateMachine[SmCount];
        private readonly ushort[] instructions = new ushort[32];
        private readonly InputQueue events = new InputQueue();
        private readonly ConcurrentQueue<InputEvent> newInputs = new ConcurrentQueue<InputEvent>();
        private uint[] streams = new uint[2 * SmCount * StreamStride];
        private System.IO.StreamWriter trace;

        private ulong cycle, executed, runs;
        private bool running, irqChanged, stopOnPins, pinsReported, pinsSkipped, reportAllWrites;
        // JMP PIN and WAIT GPIO see a pin driven by the program after 3 cycles (output register and synchronizer). IN, MOV and WAIT PIN,
        // which use the input mapping, see it one cycle later. With the synchronizer bypassed it is 1 and 2 cycles on RP2040, and 2 for
        // all of them on RP2350. Measured on a Pico H and a Pico 2 H by OyasanBa2, IN also with tests/hardware/pio_questions
        private uint gpioInputs, inputs;
        private uint previousInputs; // gpioInputs before the changes made in the cycle inputsChanged
        private ulong inputsChanged;
        private ulong nextInputs = ulong.MaxValue; // first cycle in which gpioInputs or inputs may change
        private bool inputsPending;  // the last change of gpioInputs is not in inputs yet
        private uint padOut, padOe, syncBypass, irqFlags, fdebug, inte0, inte1, intf0, intf1;
        private uint levelMask, levelValue, dirMask, dirValue, irqSet, irqClear, fifoMoved, rose, fell, unwatched, unconnected;

        private uint stickyMachines; // hold a write with OUT_STICKY
        private ulong restoreAt = ulong.MaxValue; // cycle in which they change the pins back

        private readonly bool version1;
        private readonly uint interruptMask;
        private readonly uint[] neighbourFlags = new uint[2], neighbourSet = new uint[2], neighbourClear = new uint[2];
        private readonly ConcurrentQueue<FlagEvent> newFlags = new ConcurrentQueue<FlagEvent>(), outgoing = new ConcurrentQueue<FlagEvent>();
        private readonly List<FlagEvent> flagEvents = new List<FlagEvent>();
        private ulong nextFlags = ulong.MaxValue; // first cycle with a change in flagEvents
        private ulong lastSetVisible = ulong.MaxValue;
        private uint lastSet;
        private bool neighbourChanges, executing;
        private const uint InterruptRegistersShift = 0x44; // INTR and the next registers, RP2350 has more before them

        private const int SmCount = 4;

        // Everywhere: seen by all instructions in the same cycle
        private struct InputEvent { public ulong When; public bool Everywhere; public uint Mask; public uint Value; }

        // A change made by a neighbour or for it (IsWrite), or all flags of a block
        private struct FlagEvent { public ulong When; public int Block; public bool IsWrite; public uint Set; public uint Clear; }

        // The last write to the pins of a state machine with OUT_STICKY
        private enum Held { Nothing, OutPins, SetPins, OutDirs, SetDirs }

        private enum Stall { None, Tx, Rx, Pin, Irq, Forever, Any }

        // Input changes. Synchronized pins are seen 2 clocks later, so bypassed pins have their own queue and do not wait for them.
        // Each queue keeps the order of the events
        private class InputQueue
        {
            public void Enqueue(InputEvent e, bool bypass) => (bypass ? direct : synchronized).Enqueue(e);
            public InputEvent Peek() => First.Peek();
            public InputEvent Dequeue() => First.Dequeue();
            public void Clear() { direct.Clear(); synchronized.Clear(); }
            public int Count => direct.Count + synchronized.Count;

            private Queue<InputEvent> First => synchronized.Count == 0 || direct.Count != 0 && direct.Peek().When <= synchronized.Peek().When ? direct : synchronized;

            private readonly Queue<InputEvent> direct = new Queue<InputEvent>();
            private readonly Queue<InputEvent> synchronized = new Queue<InputEvent>();
        }

        private class StateMachine
        {
            public StateMachine(ManagedPioEngine parent, int index) { p = parent; Index = index; }

            public void Reset()
            {
                Enabled = false; Parked = Stall.None; Due = p.cycle << 8;
                irqWaiting = false; pc = 0; x = y = osr = 0; Restart();
                WriteRegister(0x00, 0x00010000);
                exec = 0x0001f000; WriteRegister(0x04, exec);
                shift = 0x000c0000; WriteRegister(0x08, shift);
                WriteRegister(0x14, 0x14000000);
                Tx.Clear(); Rx.Clear(); txWritten = rxWritten = 0;
            }

            public void Restart()
            {
                isr = 0; isrCount = 0; osrCount = 32; pending = -1; pendingIsWritten = false; ForcedAt = ulong.MaxValue;
                Hold(Held.Nothing, 0);
                HoldDelay(); heldDelay = 0;
                // The wait ends, but until the old flag is cleared an irq wait only sets its flag and goes on (checked on a Pico H)
                if(irqWaiting) { irqReleased = irqMoved = true; irqWaitForced = false; }
                if(Parked != Stall.None) Unpark(p.cycle);
            }

            // Due contains both the phase of the clock divider and the rest of a delay. Stop, start and restart handle them separately
            private ulong DelayLeft => Due > p.cycle << 8 ? (Due - (p.cycle << 8)) / div : 0;

            // While the state machine is stopped, its divider keeps running and the delay is paused
            public void HoldDelay()
            {
                heldDelay = DelayLeft;
                Due -= heldDelay * div;
            }

            public void ResumeDelay()
            {
                Due += heldDelay * div;
                heldDelay = 0;
            }

            // Resets only the phase, the rest of the delay stays
            public void RestartDivider() { Due = (p.cycle << 8) + DelayLeft * div; }

            public void Unpark(ulong at)
            {
                Parked = Stall.None;
                var t = at << 8;
                if(Due < t) Due += (t - Due + div - 1) / div * div;
                if(pendingIsWritten && ForcedIgnoresDivider) TryPending();
            }

            public uint ReadRegister(long r)
            {
                switch(r)
                {
                case 0x00: return clkdiv;
                case 0x04: return exec & 0x7fffffff | (pendingIsWritten || ForcedAt != ulong.MaxValue ? 1u << 31 : 0);
                case 0x08: return shift;
                case 0x0c: return (uint)(p.version1 && irqWaiting && !irqWaitForced && !irqMoved ? NextPc : pc);
                case 0x10: return pending >= 0 ? (uint)pending : p.instructions[pc];
                default: return pin;
                }
            }

            public void WriteRegister(long r, uint v)
            {
                switch(r)
                {
                case 0x00:
                    var left = DelayLeft;
                    clkdiv = v & 0xffffff00;
                    Due -= left * div;
                    div = (v >> 16 == 0 ? 65536u : v >> 16) << 8 | (v >> 8 & 0xff);
                    Due += left * div;
                    break;
                case 0x04:
                    exec = v & 0x7fffffff;
                    wrapTop = (int)(v >> 12 & 31); wrapBottom = (int)(v >> 7 & 31); jmpPin = (int)(v >> 24 & 31);
                    if(!Sticky) Hold(Held.Nothing, 0);
                    break;
                case 0x08:
                    if(p.version1)
                    {
                        v &= 0xffffc01f;
                        if((v & 0xc000) != 0) v &= 0x3fffffff; // FJOIN_RX_PUT and FJOIN_RX_GET clear FJOIN_TX and FJOIN_RX
                    }
                    if(((shift ^ v) & (p.version1 ? 0xc000c000 : 0xc0000000)) != 0) { Tx.Clear(); Rx.Clear(); } // the next word is stored after the last one
                    shift = v;
                    inMask = p.version1 && (v & 31) != 0 ? (1u << (int)(v & 31)) - 1 : uint.MaxValue;
                    entriesPut = p.version1 && (v >> 15 & 1) != 0; entriesGet = p.version1 && (v >> 14 & 1) != 0;
                    pullThreshold = (int)(v >> 25 & 31); if(pullThreshold == 0) pullThreshold = 32;
                    pushThreshold = (int)(v >> 20 & 31); if(pushThreshold == 0) pushThreshold = 32;
                    outRight = (v >> 19 & 1) != 0; inRight = (v >> 18 & 1) != 0;
                    autopull = (v >> 17 & 1) != 0; autopush = (v >> 16 & 1) != 0;
                    bool joinRx = (v >> 31) != 0, joinTx = (v >> 30 & 1) != 0;
                    TxDepth = joinTx ? 8 : joinRx ? 0 : 4; RxDepth = joinRx ? 8 : joinTx || entriesPut || entriesGet ? 0 : 4;
                    break;
                case 0x10:
                    forcedOp = (ushort)v;
                    ForcedAt = p.cycle + ExecLatency;
                    return;
                case 0x14:
                    pin = v;
                    sideCount = (int)(v >> 29); setCount = (int)(v >> 26 & 7); outCount = (int)(v >> 20 & 63);
                    inBase = (int)(v >> 15 & 31); sideBase = (int)(v >> 10 & 31); setBase = (int)(v >> 5 & 31); outBase = (int)(v & 31);
                    break;
                }
                if(Parked != Stall.None) Unpark(p.cycle);
            }

            // RXFx_PUTGETy. The storage of the RX FIFO belongs to the processor in one direction and to the state machine in the other one
            // With FJOIN_RX_GET the processor reads the entry selected by Y of the state machine instead of the addressed one.
            // It can write only if FJOIN_RX_PUT is not set as well (measured on a Pico 2 H)
            public uint ReadEntry(uint entry) => entries[entriesGet ? y & 3 : entry];
            // RXFx shows an entry, too: entry 2 for state machine 0, 3 for 1, 0 for 2 and 1 for 3 (the address decides, measured for 0)
            public uint ReadEmptyFifo() => EntryMode ? ReadEntry((uint)(Index + 2 & 3)) : 0;
            public void WriteEntry(uint entry, uint value) { if(entriesGet && !entriesPut) entries[entry] = value; }

            public void ExecuteForced()
            {
                ForcedAt = ulong.MaxValue;
                // A forced instruction does not end the wait of an irq wait, and the awaited flag stays the same (checked on a Pico H)
                pending = forcedOp; pendingIsWritten = true; irqWaitForced = false; Parked = Stall.None;
                if(irqWaiting && irqReleased && (p.Flags(irqWaitBlock) & irqWaitFlag) == 0) irqWaiting = false; // back to normal once the flag is cleared after SM_RESTART
                TryPending();
            }

            // On RP2350 a stalled instruction written to SMx_INSTR completes without the divider, too (measured on a Pico 2 H).
            // RP2040 was not measured with a divider: there it waits for the next enabled cycle if the state machine runs
            private bool ForcedIgnoresDivider => !Enabled || p.version1;

            // An instruction written to SMx_INSTR runs even if the state machine is stopped, and does not wait for the divider
            private void TryPending()
            {
                p.ClearChanges();
                var due = Due;
                var nested = p.running;
                p.running = true;
                if(!Enabled && pending >> 13 != 3) Pull(); // while stopped, autopull runs before any instruction but OUT (checked on a Pico H)
                for(var i = 0; i <= Index; i++) p.sm[i].HoldPins();
                Step(0);
                if(ForcedIgnoresDivider && lastStall == Stall.Any) Step(0); // OUT completes after the word is pulled (checked as well)
                for(var i = Index + 1; i < SmCount; i++) p.sm[i].HoldPins();
                Due = due;
                if((p.levelMask | p.dirMask) != 0) p.ApplyPads();
                p.FindRestore();
                p.ApplyFlags(p.cycle);
                p.running = nested;
            }

            // The FIFO must not be full
            public void PushTx(uint value)
            {
                if((txWritten++ & 7) >= 4 && TxDepth == 8) entries[txWritten - 1 & 3] = value;
                Tx.Enqueue(value);
                if(p.version1 && Enabled && Parked != Stall.Tx && autopull && osrCount >= pullThreshold && (Parked != Stall.None || Due < (p.cycle << 8) + div))
                {
                    // RP2350 refills an empty OSR in the next enabled cycle (measured on a Pico 2 H), a stalled instruction does it when
                    // it is executed again. During a delay the word is taken up to one divided cycle too early
                    if(Parked != Stall.None) Unpark(p.cycle);
                }
                else if(!NextIsOut) BackgroundPull();
                p.Wake(this, Stall.Tx);
            }

            // Not active while stopped (checked on a Pico H and a Pico 2 H)
            public void BackgroundPull() { if(Enabled) Pull(); }

            // If the next instruction is OUT, it refills the empty OSR itself and that takes one cycle (OUT pseudocode in datasheet 3.5.4.2)
            public bool NextIsOut => (pending >= 0 ? (uint)pending : p.instructions[pc]) >> 13 == 3
                && (Parked != Stall.None || Due < (p.cycle << 8) + div);

            private void Pull()
            {
                if(autopull && osrCount >= pullThreshold && Tx.Count != 0)
                {
                    osr = Tx.Dequeue(); osrCount = 0; TxTaken++; p.fifoMoved |= 1u << Index;
                }
            }

            // While an irq wait is pending, a jump elsewhere still stalls on any instruction until the old flag is cleared.
            // If the target is an irq wait, it sets its flag and goes on without waiting (both checked on a Pico H)
            private Stall WaitForIrq(uint op, bool forced)
            {
                var flagSet = (p.Flags(irqWaitBlock) & irqWaitFlag) != 0;
                if(flagSet && !irqReleased) return Stall.Irq;
                if(!flagSet) irqWaiting = false; // after SM_RESTART every irq wait passes until the old flag is cleared
                if(!flagSet && irqReleased) return Execute(op, forced);
                if(!irqMoved) return Stall.None;
                irqPassing = true;
                var stall = Execute(op, forced);
                irqPassing = false;
                return stall;
            }

            public void Step(ulong limit)
            {
                var forced = pending >= 0;
                uint op = forced ? (uint)pending : p.instructions[pc];

                // side-set and delay
                var field = (int)(op >> 8 & 31);
                var delay = field & ((1 << (5 - sideCount)) - 1);
                if(sideCount != 0)
                {
                    var optional = (exec >> 30 & 1) != 0;
                    var bits = field >> (5 - sideCount);
                    var n = sideCount;
                    var on = true;
                    if(optional) { n--; on = (bits >> n & 1) != 0; bits &= (1 << n) - 1; }
                    if(on && n > 0) { sideMask = Rotate((1u << n) - 1, sideBase); sideValue = Rotate((uint)bits, sideBase); } else sideMask = 0;
                }
                else sideMask = 0;

                jumped = false; newPending = -1;
                var stall = irqWaiting && forced == irqWaitForced ? WaitForIrq(op, forced) : Execute(op, forced);
                lastStall = stall;
                if(forced && irqWaiting && !irqWaitForced && stall == Stall.None)
                {
                    // a forced instruction during a stall advances the address by one unless it jumps (checked on a Pico H)
                    // On RP2350 SMx_ADDR already shows the next address and does not change (checked on a Pico 2 H)
                    if(!jumped && !p.version1) pc = NextPc;
                    irqMoved |= jumped || !p.version1;
                }

                // Side-set wins over OUT / SET in the same cycle
                if(sideMask != 0)
                {
                    if((exec >> 29 & 1) != 0) { p.dirValue = p.dirValue & ~sideMask | sideValue; p.dirMask |= sideMask; }
                    else { p.levelValue = p.levelValue & ~sideMask | sideValue; p.levelMask |= sideMask; }
                }

                if(stall == Stall.Any) { Due += div; return; } // wait for one cycle
                if(stall != Stall.None) { Due += div; Parked = stall; BackgroundPull(); return; }

                pending = newPending; pendingIsWritten = false;
                if(newPending >= 0) delay = 0;
                if(!jumped && !forced) pc = NextPc;
                // A delay after an OUT is a cycle without OUT, too. On RP2040 the OUT itself has pulled already
                if(op >> 13 != 3 || delay != 0) BackgroundPull();
                Due += div * (ulong)(1 + delay);

                // An instruction that only jumps to itself is advanced in one go (same result)
                if(op >> 13 == 0 && jumped && !forced && (op & 31) == loopPc)
                {
                    var cond = op >> 5 & 7;
                    if(cond == 0) Parked = Stall.Forever;
                    else if((cond == 2 || cond == 4) && limit > Due)
                    {
                        var step = div * (ulong)(1 + delay);
                        var n = Math.Min((limit - Due) / step, cond == 2 ? x : y);
                        if(cond == 2) x -= (uint)n; else y -= (uint)n;
                        Due += n * step;
                    }
                }
            }

            private Stall Execute(uint op, bool forced)
            {
                loopPc = forced ? 99u : (uint)pc;
                var n = (int)(op & 31);
                switch(op >> 13)
                {
                case 0: // JMP
                    bool take;
                    switch(op >> 5 & 7)
                    {
                    case 0: take = true; break;
                    case 1: take = x == 0; break;
                    case 2: take = x-- != 0; break;
                    case 3: take = y == 0; break;
                    case 4: take = y-- != 0; break;
                    case 5: take = x != y; break;
                    case 6: take = (p.gpioInputs >> jmpPin & 1) != 0; break;
                    default: take = osrCount < pullThreshold; break;
                    }
                    if(take) Jump((uint)n);
                    return Stall.None;
                case 1: // WAIT
                    var polarity = op >> 7 & 1;
                    switch(op >> 5 & 3)
                    {
                    case 0: return (p.gpioInputs >> n & 1) == polarity ? Stall.None : Stall.Pin;
                    case 1: return (Pins() >> n & 1) == polarity ? Stall.None : Stall.Pin;
                    case 2:
                        var f = IrqIndex(n);
                        if((p.Flags(IrqBlock(n)) >> f & 1) != polarity) return Stall.Irq;
                        if(polarity == 1) p.ChangeFlag(IrqBlock(n), 1u << f, false);
                        return Stall.None;
                    case 3:
                        if(!p.version1) break;
                        return (p.gpioInputs >> (jmpPin + (n & 3) & 31) & 1) == polarity ? Stall.None : Stall.Pin;
                    }
                    return Stall.None;
                case 2: // IN
                    if(n == 0) n = 32;
                    var count = Math.Min(32, isrCount + n);
                    var push = autopush && count >= pushThreshold;
                    if(push && RxFull) { p.fdebug |= 1u << Index; return Stall.Rx; }
                    uint data = 0;
                    switch(op >> 5 & 7)
                    {
                    case 0: data = Pins(); break;
                    case 1: data = x; break;
                    case 2: data = y; break;
                    case 6: data = isr; break;
                    case 7: data = osr; break;
                    }
                    if(n == 32) isr = data;
                    else
                    {
                        data &= (1u << n) - 1;
                        isr = inRight ? isr >> n | data << (32 - n) : isr << n | data;
                    }
                    isrCount = count;
                    if(push) Push();
                    return Stall.None;
                case 3: // OUT
                    if(autopull && osrCount >= pullThreshold)
                    {
                        if(Tx.Count == 0) { p.fdebug |= 1u << (24 + Index); return Stall.Tx; }
                        Pull();
                        return Stall.Any;
                    }
                    if(n == 0) n = 32;
                    uint o;
                    if(n == 32) { o = osr; osr = 0; }
                    else if(outRight) { o = osr & ((1u << n) - 1); osr >>= n; }
                    else { o = osr >> (32 - n); osr <<= n; }
                    osrCount = Math.Min(32, osrCount + n);
                    // RP2350 refills the OSR in the same cycle only if the threshold is met exactly, also while stopped. After more bits
                    // the next cycle without an OUT does it (measured on a Pico 2 H, RP2040 was not)
                    if(!p.version1) BackgroundPull();
                    else if(osrCount == pullThreshold) Pull();
                    switch(op >> 5 & 7)
                    {
                    case 0: OutPins(o); break;
                    case 1: x = o; break;
                    case 2: y = o; break;
                    case 4: if(!p.version1 || InlineEnable(o)) WritePins(Held.OutDirs, o); else Hold(Held.Nothing, 0); break; // RP2040 was not measured
                    case 5: Jump(o & 31); break;
                    case 6: isr = o; isrCount = n; break;
                    case 7: newPending = (ushort)o; break;
                    }
                    return Stall.None;
                case 4: // PUSH, PULL, on RP2350 also MOV between a shift register and an entry of the RX FIFO
                    if(p.version1 && (n & 0x10) != 0 && (EntryMode || (op >> 7 & 1) != 0)) // without the registers the write is a PUSH
                    {
                        var entry = (n & 8) != 0 ? n & 3 : (int)(y & 3);
                        // Without FJOIN_RX_GET the operation is undefined. A Pico 2 H reads the entry which the FIFO reads next
                        if((op >> 7 & 1) != 0) { osr = entries[entriesGet ? entry : (int)(rxWritten - Rx.Count) & 3]; osrCount = 0; }
                        else if(entriesPut) entries[entry] = isr;
                        return Stall.None;
                    }
                    var conditional = (op >> 6 & 1) != 0;
                    var block = (op >> 5 & 1) != 0;
                    if((op >> 7 & 1) == 0)
                    {
                        if(conditional && isrCount < pushThreshold) return Stall.None;
                        if(RxFull)
                        {
                            p.fdebug |= 1u << Index;
                            if(block) return Stall.Rx;
                            isr = 0; isrCount = 0;
                            return Stall.None;
                        }
                        Push();
                        return Stall.None;
                    }
                    if(conditional && osrCount < pullThreshold) return Stall.None;
                    if(autopull && osrCount == 0) return Stall.None;
                    if(Tx.Count == 0)
                    {
                        if(block) { p.fdebug |= 1u << (24 + Index); return Stall.Tx; }
                        osr = x;
                    }
                    else { osr = Tx.Dequeue(); TxTaken++; p.fifoMoved |= 1u << Index; }
                    osrCount = 0;
                    return Stall.None;
                case 5: // MOV
                    uint m = 0;
                    switch(op & 7)
                    {
                    case 0: m = Pins(); break;
                    case 1: m = x; break;
                    case 2: m = y; break;
                    case 5: m = Status() ? uint.MaxValue : 0; break;
                    case 6: m = isr; break;
                    case 7: m = osr; break;
                    }
                    if((op >> 3 & 3) == 1) m = ~m;
                    else if((op >> 3 & 3) == 2) m = Reverse(m);
                    switch(op >> 5 & 7)
                    {
                    case 0: OutPins(m); break;
                    case 1: x = m; break;
                    case 2: y = m; break;
                    case 3:
                        if(!p.version1) break;
                        if(InlineEnable(m)) WritePins(Held.OutDirs, m); else Hold(Held.Nothing, 0);
                        break;
                    case 4: newPending = (ushort)m; break;
                    case 5: Jump(m & 31); break;
                    case 6: isr = m; isrCount = 0; break;
                    case 7: osr = m; osrCount = 0; break;
                    }
                    return Stall.None;
                case 6: // IRQ
                    var flag = 1u << IrqIndex(n);
                    var clear = (op >> 6 & 1) != 0;
                    p.ChangeFlag(IrqBlock(n), flag, !clear);
                    if(clear || (op >> 5 & 1) == 0 || irqPassing) return Stall.None;
                    irqWaiting = true; irqWaitFlag = flag; irqWaitBlock = IrqBlock(n); irqWaitForced = forced; irqMoved = irqReleased = false;
                    return Stall.Irq;
                default: // SET
                    switch(op >> 5 & 7)
                    {
                    case 0: WritePins(Held.SetPins, (uint)n); break;
                    case 1: x = (uint)n; break;
                    case 2: y = (uint)n; break;
                    case 4: WritePins(Held.SetDirs, (uint)n); break;
                    }
                    return Stall.None;
                }
            }

            private int NextPc => pc == wrapTop ? wrapBottom : (pc + 1) & 31;
            private void Jump(uint target) { pc = (int)target; jumped = true; }
            private void Push()
            {
                if(EntryMode)
                {
                    if(entriesPut) entries[y & 3] = isr;
                    isr = 0; isrCount = 0;
                    return;
                }
                if(RxDepth < 8 || (rxWritten & 7) < 4) entries[rxWritten & 3] = isr;
                rxWritten++;
                Rx.Enqueue(isr); RxAdded++; isr = 0; isrCount = 0; p.fifoMoved |= 0x10u << Index;
            }
            private uint Pins() => (inBase == 0 ? p.inputs : p.inputs >> inBase | p.inputs << (32 - inBase)) & inMask;

            // On RP2350 bit 3 selects a flag of the previous (bit 4 = 0) or of the next block, the index is not relative then
            private int IrqBlock(int n) => !p.version1 || (n & 8) == 0 ? 0 : (n & 16) == 0 ? 1 : 2;
            private int IrqIndex(int n) => (n & 16) == 0 || IrqBlock(n) != 0 ? n & 7 : n & 4 | n + Index & 3;

            private bool Status()
            {
                if(!p.version1) return ((exec >> 4 & 1) == 0 ? Tx.Count : Rx.Count) < (int)(exec & 15);
                var n = (int)(exec & 31);
                switch(exec >> 5 & 3)
                {
                case 0: return Tx.Count < n;
                case 1: return Rx.Count < n;
                case 2: return n < 24 && (p.Flags(n >> 3) >> (n & 7) & 1) != 0;
                default: return false;
                }
            }

            private void OutPins(uint v)
            {
                if(InlineEnable(v)) WritePins(Held.OutPins, v);
                else Hold(Held.Nothing, 0);
            }

            private void WritePins(Held kind, uint v)
            {
                Drive(kind, v);
                if(Sticky) Hold(kind, v);
            }

            private void Hold(Held kind, uint v)
            {
                held = kind; heldValue = v;
                if(kind == Held.Nothing) p.stickyMachines &= ~(1u << Index);
                else p.stickyMachines |= 1u << Index;
            }

            // OUT_STICKY. The pins are the ones of the present PINCTRL
            public void HoldPins()
            {
                if(held != Held.Nothing) Drive(held, heldValue);
            }

            private void Drive(Held kind, uint v)
            {
                switch(kind)
                {
                case Held.OutPins: SetLevels(v, outBase, outCount); break;
                case Held.SetPins: SetLevels(v, setBase, setCount); break;
                case Held.OutDirs: SetDirs(v, outBase, outCount); break;
                case Held.SetDirs: SetDirs(v, setBase, setCount); break;
                }
            }

            private bool Sticky => (exec >> 17 & 1) != 0;

            // INLINE_OUT_EN
            private bool InlineEnable(uint v) => (exec >> 18 & 1) == 0 || (v >> (int)(exec >> 19 & 31) & 1) != 0;

            private void SetLevels(uint v, int b, int n)
            {
                if(n == 0) return;
                var mask = Rotate(n >= 32 ? uint.MaxValue : (1u << n) - 1, b);
                p.levelValue = p.levelValue & ~mask | Rotate(v, b) & mask;
                p.levelMask |= mask;
            }

            private void SetDirs(uint v, int b, int n)
            {
                if(n == 0) return;
                var mask = Rotate(n >= 32 ? uint.MaxValue : (1u << n) - 1, b);
                p.dirValue = p.dirValue & ~mask | Rotate(v, b) & mask;
                p.dirMask |= mask;
            }

            private static uint Rotate(uint v, int n) => n == 0 ? v : v << n | v >> (32 - n);

            private static uint Reverse(uint v)
            {
                uint r = 0;
                for(var i = 0; i < 32; i++) { r = r << 1 | v & 1; v >>= 1; }
                return r;
            }

            public readonly int Index;
            public bool Enabled;
            public Stall Parked;
            public ulong Due; // time of the next execution (1/256 clocks)
            public bool Active => Enabled && Parked == Stall.None;
            public int TxDepth = 4, RxDepth = 4;
            public ulong TxTaken, RxAdded; // totals for IDataRequestSource
            public readonly Queue<uint> Tx = new Queue<uint>(8), Rx = new Queue<uint>(8);

            private readonly ManagedPioEngine p;
            private uint clkdiv, exec, shift, pin, x, y, osr, isr, sideMask, sideValue, loopPc;
            private ulong div = 256, heldDelay;
            public ulong ForcedAt = ulong.MaxValue;
            private ushort forcedOp;
            // pending is an instruction from SMx_INSTR or from OUT EXEC and MOV EXEC. The second kind waits for the divider and has a delay
            // like an instruction of the program, and EXEC_STALLED does not show it (tests/hardware/pio_exec_questions)
            private bool pendingIsWritten;
            private int pc, osrCount = 32, isrCount, pending = -1, newPending, wrapTop, wrapBottom, jmpPin;
            private int pullThreshold, pushThreshold, sideCount, setCount, outCount, inBase, sideBase, setBase, outBase;
            private bool outRight, inRight, autopull, autopush, irqWaiting, irqMoved, irqReleased, irqPassing, irqWaitForced, jumped;
            private uint irqWaitFlag, inMask = uint.MaxValue;
            private int irqWaitBlock;
            private bool entriesPut, entriesGet;
            private bool EntryMode => entriesPut || entriesGet;
            public bool RxFull => Rx.Count >= RxDepth && !EntryMode; // never full as registers (measured on a Pico 2 H)
            // Storage of the RX FIFO, used as registers with FJOIN_RX_PUT or FJOIN_RX_GET. Neither a reset nor a change of the mode clears it
            // With FJOIN_RX its words are 0-3 of 8, with FJOIN_TX 4-7 of 8 (measured on a Pico 2 H)
            private readonly uint[] entries = new uint[4];
            private uint rxWritten, txWritten;
            private Stall lastStall;
            private Held held;
            private uint heldValue;
        }
    }
}
