/**
 * rp2040_managed_pio.cs
 *
 * Copyright (c) 2026 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

//
// RP2040 PIO, written only from chapter 3 of the RP2040 datasheet. It needs no external library.
// It talks to the pins only through IPioPins (output levels, output enables, inputs), so it does not depend on a specific GPIO or clock model.
//
// Time: the model does not run on its own. It executes instructions up to the current time when
//   - the CPU accesses a register (after the CPU time is synchronized), an input pin changes, or the periodic timer fires (syncPeriodUs)
// State machines that wait for a FIFO, a pin or an IRQ cost nothing until what they wait for changes.
//
// Limitation: other peripherals see a pin change at the time of the catch-up (virtual time). Only the StartTrace log has clock-exact times.
// Not supported: OUT_STICKY.
//
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;

using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Boundary between the PIO and the pins (IO bank, pads). The PIO knows nothing about function select, overrides and pulls.
    // Up to 64 pins.
    public interface IPioPins : IPeripheral
    {
        // Called once from the PIO constructor. The pin side then calls pio.OnPinChanged on the same thread for every input change,
        // pio.CatchUp before the CPU reads the pins if the PIO has to be up to date, and sets pio.Frequency when the clock changes.
        void Attach(RP2040ManagedPio pio, int id);

        // All output levels and output enables of the PIO. Called on every write of the levels, even if they stay the same,
        // when an enable changes and when a reset clears them
        void Drive(int id, ulong levels, ulong enables);

        // Current input levels
        ulong Inputs { get; }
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

    public class RP2040ManagedPio : IDoubleWordPeripheral, IWordPeripheral, IBytePeripheral, IKnownSize, IDataRequestSource
    {
        public RP2040ManagedPio(IMachine machine, ulong address, int id, IPioPins pins, long frequency = 125000000, uint syncPeriodUs = 10)
        {
            this.machine = machine;
            this.pins = pins;
            this.id = id;
            this.frequency = (ulong)frequency;
            IRQ0 = new GPIO();
            IRQ1 = new GPIO();
            Connections = new ReadOnlyDictionary<int, IGPIO>(Enumerable.Range(0, 2 * SmCount).ToDictionary(i => i, i => (IGPIO)new GPIO()));
            for(var i = 0; i < SmCount; i++)
            {
                sm[i] = new StateMachine(this, i);
            }

            var bus = machine.GetSystemBus(this);
            bus.Register(this, new BusMultiRegistration(address + 0x1000, 0x1000, "XOR"));
            bus.Register(this, new BusMultiRegistration(address + 0x2000, 0x1000, "SET"));
            bus.Register(this, new BusMultiRegistration(address + 0x3000, 0x1000, "CLEAR"));

            pins.Attach(this, id);

            syncTimer = new LimitTimer(machine.ClockSource, 1000000, this, "sync", syncPeriodUs, enabled: false, eventEnabled: true, autoUpdate: true);
            syncTimer.LimitReached += OnSyncTimer;
            Reset();
        }

        public void Reset()
        {
            lock(sync)
            {
                Array.Clear(instructions, 0, instructions.Length);
                foreach(var s in sm) s.Reset();
                irqFlags = 0; fdebug = 0; syncBypass = 0;
                forcedCpu = null;
                if((padOut | padOe) != 0) pins.Drive(id, 0, 0);
                padOut = 0; padOe = 0;
                inte0 = inte1 = intf0 = intf1 = 0;
                events.Clear();
                syncTimer.Enabled = false;
                used = false;
                IRQ0.Unset();
                IRQ1.Unset();
            }
        }

        public uint ReadDoubleWord(long offset)
        {
            lock(sync)
            {
                if(forcedCpu != null)
                {
                    // Only a read by the very next CPU instruction still sees the state before the written instruction is executed
                    if(IsNextInstruction()) return Read(offset);
                    Synchronize();
                    FlushForced();
                    AfterAccess();
                }
                else if(syncTimer.Enabled || foreignChange) Synchronize();
                return Read(offset);
            }
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            lock(sync)
            {
                used = true;
                Synchronize();
                Write(offset, value);
                AfterAccess();
            }
        }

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
        public void StartTrace(string path) => trace = new System.IO.StreamWriter(path);
        public void StopTrace() { lock(sync) { trace?.Dispose(); trace = null; } }

        public string Statistics => $"cycles={cycle} executed={executed} runs={runs}";

        public long Size => 0x1000;
        public GPIO IRQ0 { get; }
        public GPIO IRQ1 { get; }
        // 0-3: TX DREQ, 4-7: RX DREQ
        public IReadOnlyDictionary<int, IGPIO> Connections { get; }

        public int GetRequestLevel(int line)
        {
            var s = sm[line & 3];
            return line < SmCount ? Math.Max(0, s.TxDepth - s.Tx.Count) : s.Rx.Count;
        }

        public ulong GetRequestTotal(int line) => line < SmCount ? sm[line].TxTaken : sm[line & 3].RxAdded;

        private void WriteAlias(long offset, uint value, Func<uint, uint, uint> op)
        {
            lock(sync)
            {
                Synchronize();
                var plain = offset == 0x08 || (offset >= 0x10 && offset < 0x38) || (offset >= 0x48 && offset < 0xc8)
                    || (offset >= 0xc8 && offset < 0x128 && (offset - 0xc8) % 0x18 == 0x10);
                Write(offset, plain ? value : op(Read(offset), value));
                AfterAccess();
            }
        }

        private uint Read(long offset)
        {
            if(offset >= 0x20 && offset < 0x30)
            {
                var s = sm[(offset - 0x20) / 4];
                if(s.Rx.Count == 0)
                {
                    fdebug |= 1u << (8 + s.Index);
                    return 0;
                }
                var word = s.Rx.Dequeue();
                Wake(s, Stall.Rx);
                AfterAccess();
                return word;
            }
            if(offset >= 0xc8 && offset < 0x128)
            {
                return sm[(offset - 0xc8) / 0x18].ReadRegister((offset - 0xc8) % 0x18);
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
                    r |= (s.Rx.Count >= s.RxDepth ? 1u : 0) << s.Index;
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
            case 0x44: return 32u << 16 | 4u << 8 | 4u;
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

        private void Write(long offset, uint value)
        {
            // Keep the order of CPU writes (e.g. PINCTRL restored after SMx_INSTR in the SDK's pio_sm_set_consecutive_pindirs)
            FlushForced();
            if(offset >= 0x10 && offset < 0x20)
            {
                var s = sm[(offset - 0x10) / 4];
                if(s.Tx.Count >= s.TxDepth)
                {
                    fdebug |= 1u << (16 + s.Index);
                    return;
                }
                s.Tx.Enqueue(value);
                if(!s.NextIsOut) s.BackgroundPull();
                Wake(s, Stall.Tx);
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
                        RefreshInputs();
                        s.Unpark(cycle);
                        s.ResumeDelay();
                    }
                    else if(!enable && s.Enabled) s.HoldDelay();
                    s.Enabled = enable;
                }
                break;
            case 0x08: fdebug &= ~value; break;
            case 0x30: irqFlags &= ~value & 0xff; WakeAll(Stall.Irq); break;
            case 0x34: irqFlags |= value & 0xff; WakeAll(Stall.Irq); break;
            case 0x38: syncBypass = value; break;
            case 0x12c: inte0 = value & 0xfff; break;
            case 0x130: intf0 = value & 0xfff; break;
            case 0x138: inte1 = value & 0xfff; break;
            case 0x13c: intf1 = value & 0xfff; break;
            }
        }

        private void FlushForced()
        {
            forcedCpu = null;
            foreach(var s in sm) if(s.ForcedAt != ulong.MaxValue) { s.ExecuteForced(); requestCheck = true; }
        }

        private void OnSyncTimer()
        {
            lock(sync)
            {
                // If the period ends between a write to SMx_INSTR and the next CPU instruction, skip this one catch-up.
                // Otherwise that instruction would already see the state after the execution
                if(forcedCpu != null && !postponed && forcedCpu.PC.RawValue == NextAfterForced())
                {
                    postponed = true;
                    return;
                }
                requestCheck = true;
                Run(ToCycle(machine.ElapsedVirtualTime.TimeElapsed));
                if(requestCheck && !running) ServiceRequests();
            }
        }

        private ulong NextAfterForced() => forcedPc + InstructionSize(machine.GetSystemBus(this).ReadWord(forcedPc));

        // Renode does not advance time inside a block of instructions, so a distance of one instruction is detected from the CPU address.
        private bool IsNextInstruction()
        {
            return machine.GetSystemBus(this).TryGetCurrentCPU(out var cpu) && cpu == forcedCpu && cpu.PC.RawValue == NextAfterForced();
        }

        // Length of a Thumb instruction. On a Cortex-M33 the store can take 4 bytes
        private static ulong InstructionSize(ushort first) => first >> 11 >= 0x1d ? 4u : 2u;

        private void RememberForcedWrite()
        {
            if(machine.GetSystemBus(this).TryGetCurrentCPU(out var cpu)) { forcedCpu = cpu; forcedPc = cpu.PC.RawValue; postponed = false; }
        }

        private uint RawInterrupts()
        {
            uint r = (irqFlags & 0xf) << 8;
            foreach(var s in sm)
            {
                r |= (s.Rx.Count != 0 ? 1u : 0) << s.Index;
                r |= (s.Tx.Count < s.TxDepth ? 1u : 0) << (4 + s.Index);
            }
            return r;
        }

        private void AfterAccess()
        {
            if(running) return;
            requestCheck = true;
            ServiceRequests();
            UpdateTimer();
        }

        private void UpdateTimer()
        {
            var on = events.Count != 0;
            foreach(var s in sm)
            {
                // A DMA channel may be started later, so repeat the request every period while it is active
                on |= s.Active || s.ForcedAt != ulong.MaxValue
                    || used && (s.Tx.Count < s.TxDepth && Connections[s.Index].IsConnected || s.Rx.Count != 0 && Connections[4 + s.Index].IsConnected);
            }
            if(syncTimer.Enabled != on) syncTimer.Enabled = on;
        }

        // DMA request, repeated until the other side stops moving words.
        // It depends only on the FIFO level and is active even while the state machine is stopped (checked on a Pico H)
        private void ServiceRequests()
        {
            if((inte0 | inte1 | intf0 | intf1) != 0 || IRQ0.IsSet || IRQ1.IsSet)
            {
                var raw = RawInterrupts();
                IRQ0.Set((raw & inte0 | intf0) != 0);
                IRQ1.Set((raw & inte1 | intf1) != 0);
            }
            if(inRequest || !requestCheck) return;
            requestCheck = false;
            inRequest = true;
            foreach(var s in sm)
            {
                var tx = Connections[s.Index];
                var rx = Connections[4 + s.Index];
                for(var n = 0; n < 64 && s.Tx.Count < s.TxDepth && tx.IsConnected; n++)
                {
                    var c = s.Tx.Count;
                    tx.Toggle();
                    if(s.Tx.Count == c) break;
                }
                for(var n = 0; n < 64 && s.Rx.Count != 0 && rx.IsConnected; n++)
                {
                    var c = s.Rx.Count;
                    rx.Toggle();
                    if(s.Rx.Count == c) break;
                }
            }
            inRequest = false;
        }

        // ---- Time ----

        private void Synchronize()
        {
            if(running) return;
            if(machine.GetSystemBus(this).TryGetCurrentCPU(out var cpu) && cpu is BaseCPU c)
            {
                c.SyncTime();
                Run(ToCycle(c.TimeHandle.TotalElapsedTime));
            }
            else
            {
                Run(ToCycle(machine.ElapsedVirtualTime.TimeElapsed));
            }
        }

        private ulong ToCycle(TimeInterval t)
        {
            var ns = t.TotalNanoseconds;
            if(ns <= baseNs) return baseCycle;
            var d = ns - baseNs;
            if(d > 1000000000)
            {
                var whole = d / 1000000000;
                baseCycle += whole * frequency;
                baseNs += whole * 1000000000;
                d -= whole * 1000000000;
            }
            return baseCycle + d * frequency / 1000000000;
        }

        // System clock in Hz
        public long Frequency
        {
            get => (long)frequency;
            set
            {
                lock(sync)
                {
                    if(value <= 0 || (ulong)value == frequency) return;
                    var now = machine.ElapsedVirtualTime.TimeElapsed;
                    Run(ToCycle(now));
                    baseCycle = Math.Max(cycle, ToCycle(now));
                    baseNs = now.TotalNanoseconds;
                    frequency = (ulong)value;
                }
            }
        }

        // Runs up to the current time. The pin side calls it before the CPU reads the pins
        public void CatchUp()
        {
            lock(sync)
            {
                if(running) return;
                Synchronize();
                AfterAccess();
            }
        }

        // Runs a fixed number of clocks past the current time
        public void RunAhead(uint steps)
        {
            lock(sync) { if(!running) Run(cycle + steps); }
        }

        public void OnPinChanged(int pin, bool level)
        {
            // If another thread is running, only hand over the value and do not wait (avoids a deadlock with the GPIO lock)
            if(!Monitor.TryEnter(sync))
            {
                foreignChange = true;
                return;
            }
            try
            {
                var bit = 1u << pin;
                ulong delay;
                if(running)
                {
                    delay = (syncBypass & bit) != 0 ? 2u : 4u;
                }
                else
                {
                    Synchronize();
                    delay = (syncBypass & bit) != 0 ? 0u : 2u;
                }
                // A newer value never becomes visible first
                events.Enqueue(new InputEvent { When = cycle + delay, Mask = bit, Value = level ? bit : 0 }, (syncBypass & bit) != 0);
                if(!running) AfterAccess();
            }
            finally
            {
                Monitor.Exit(sync);
            }
        }

        private void RefreshInputs()
        {
            if(events.Count == 0) inputs = (uint)pins.Inputs;
        }

        private void Run(ulong target)
        {
            if(running) return;
            if(foreignChange)
            {
                foreignChange = false;
                events.Clear();
                inputs = (uint)pins.Inputs;
                WakeAll(Stall.Pin);
            }
            if(target <= cycle) return;
            running = true;
            runs++;
            try
            {
                var limit = target << 8;
                while(true)
                {
                    // Time of the next event
                    var next = ulong.MaxValue;
                    foreach(var s in sm) if(s.Active && s.Due < next) next = s.Due;
                    var t = next >> 8;
                    StateMachine forced = null;
                    foreach(var s in sm) if(s.ForcedAt <= t && (forced == null || s.ForcedAt < forced.ForcedAt)) forced = s;
                    if(forced != null && forced.ForcedAt < target && (events.Count == 0 || events.Peek().When > forced.ForcedAt))
                    {
                        cycle = Math.Max(cycle, forced.ForcedAt);
                        forced.ExecuteForced();
                        requestCheck = true;
                        continue;
                    }
                    if(events.Count != 0 && events.Peek().When <= t)
                    {
                        var when = Math.Max(events.Peek().When, cycle);
                        if(when >= target) break;
                        cycle = when;
                        while(events.Count != 0 && events.Peek().When <= cycle)
                        {
                            var e = events.Dequeue();
                            inputs = inputs & ~e.Mask | e.Value;
                        }
                        WakeAll(Stall.Pin);
                        continue;
                    }
                    if(next == ulong.MaxValue || t >= target) break;
                    if(t > cycle) cycle = t;

                    levelMask = dirMask = 0; irqSet = irqClear = 0; fifoChanged = false;
                    foreach(var s in sm) if(s.Active && s.Due >> 8 <= cycle) { executed++; s.Step(limit); }

                    if((irqSet | irqClear) != 0)
                    {
                        irqFlags = irqFlags & ~irqClear | irqSet;
                        cycle++; WakeAll(Stall.Irq); cycle--;
                    }
                    if((levelMask | dirMask) != 0) ApplyPads();
                    if(fifoChanged) requestCheck = true;
                    if(fifoChanged || (irqSet | irqClear) != 0) ServiceRequests();
                }
                cycle = target;
            }
            finally
            {
                running = false;
            }
            ServiceRequests();
            UpdateTimer();
        }

        // ---- Pins ----

        private void ApplyPads()
        {
            var newOut = padOut & ~levelMask | levelValue & levelMask;
            var newOe = padOe & ~dirMask | dirValue & dirMask;
            var changed = newOut != padOut || newOe != padOe;
            if(!changed && levelMask == 0) return;
            padOut = newOut; padOe = newOe;
            if(changed) trace?.WriteLine($"{cycle} {padOut:x8} {padOe:x8}");
            pins.Drive(id, padOut, padOe);
        }

        private void Wake(StateMachine s, Stall reason)
        {
            if(s.Parked == reason) s.Unpark(cycle);
        }

        private void WakeAll(Stall reason)
        {
            foreach(var s in sm) if(s.Parked != Stall.None && (reason == Stall.Any || s.Parked == reason)) s.Unpark(cycle);
        }

        private readonly object sync = new object();
        private readonly IMachine machine;
        private readonly IPioPins pins;
        private readonly int id;
        // Clocks between a write to SMx_INSTR and its execution. The datasheet gives no value.
        // On a Pico H the very next instruction reads the state before the execution, and with one nop in between the state after it, for any clock divider.
        // With immediate execution the SDK's pio_sm_drain_tx_fifo leaves the last word in the OSR and the pico-examples i2c program hangs.
        private const uint ExecLatency = 2;
        private ICPU forcedCpu;
        private ulong forcedPc;
        private bool postponed;
        private readonly LimitTimer syncTimer;
        private readonly StateMachine[] sm = new StateMachine[SmCount];
        private readonly ushort[] instructions = new ushort[32];
        private readonly InputQueue events = new InputQueue();
        private System.IO.StreamWriter trace;

        private ulong cycle, baseCycle, baseNs, frequency, executed, runs;
        private bool running, inRequest, requestCheck, fifoChanged;
        private bool used; // Written since the reset? An unused PIO does not repeat requests
        private volatile bool foreignChange;
        private uint inputs, padOut, padOe, syncBypass, irqFlags, fdebug, inte0, inte1, intf0, intf1;
        private uint levelMask, levelValue, dirMask, dirValue, irqSet, irqClear;

        private const int SmCount = 4;

        private struct InputEvent { public ulong When; public uint Mask; public uint Value; }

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
            public StateMachine(RP2040ManagedPio parent, int index) { p = parent; Index = index; }

            public void Reset()
            {
                Enabled = false; Parked = Stall.None; Due = p.cycle << 8;
                irqWaiting = false; pc = 0; x = y = osr = 0; Restart();
                WriteRegister(0x00, 0x00010000);
                exec = 0x0001f000; WriteRegister(0x04, exec);
                shift = 0x000c0000; WriteRegister(0x08, shift);
                WriteRegister(0x14, 0x14000000);
                Tx.Clear(); Rx.Clear();
            }

            public void Restart()
            {
                isr = 0; isrCount = 0; osrCount = 32; pending = -1; ForcedAt = ulong.MaxValue;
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
                if(!Enabled && pending >= 0) TryPending();
            }

            public uint ReadRegister(long r)
            {
                switch(r)
                {
                case 0x00: return clkdiv;
                case 0x04: return exec & 0x7fffffff | (pending >= 0 || ForcedAt != ulong.MaxValue ? 1u << 31 : 0);
                case 0x08: return shift;
                case 0x0c: return (uint)pc;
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
                    break;
                case 0x08:
                    if(((shift ^ v) >> 30) != 0) { Tx.Clear(); Rx.Clear(); }
                    shift = v;
                    pullThreshold = (int)(v >> 25 & 31); if(pullThreshold == 0) pullThreshold = 32;
                    pushThreshold = (int)(v >> 20 & 31); if(pushThreshold == 0) pushThreshold = 32;
                    outRight = (v >> 19 & 1) != 0; inRight = (v >> 18 & 1) != 0;
                    autopull = (v >> 17 & 1) != 0; autopush = (v >> 16 & 1) != 0;
                    bool joinRx = (v >> 31) != 0, joinTx = (v >> 30 & 1) != 0;
                    TxDepth = joinTx ? 8 : joinRx ? 0 : 4; RxDepth = joinRx ? 8 : joinTx ? 0 : 4;
                    break;
                case 0x10:
                    forcedOp = (ushort)v;
                    ForcedAt = p.cycle + ExecLatency;
                    p.RememberForcedWrite();
                    return;
                case 0x14:
                    pin = v;
                    sideCount = (int)(v >> 29); setCount = (int)(v >> 26 & 7); outCount = (int)(v >> 20 & 63);
                    inBase = (int)(v >> 15 & 31); sideBase = (int)(v >> 10 & 31); setBase = (int)(v >> 5 & 31); outBase = (int)(v & 31);
                    break;
                }
                if(Parked != Stall.None) Unpark(p.cycle);
            }

            public void ExecuteForced()
            {
                ForcedAt = ulong.MaxValue;
                // A forced instruction does not end the wait of an irq wait, and the awaited flag stays the same (checked on a Pico H)
                pending = forcedOp; irqWaitForced = false; Parked = Stall.None;
                if(irqWaiting && irqReleased && (p.irqFlags & irqWaitFlag) == 0) irqWaiting = false; // back to normal once the flag is cleared after SM_RESTART
                TryPending();
            }

            // An instruction written to SMx_INSTR runs even if the state machine is stopped, and does not wait for the divider
            private void TryPending()
            {
                p.levelMask = p.dirMask = 0; p.irqSet = p.irqClear = 0;
                var due = Due;
                var nested = p.running;
                p.running = true;
                if(!Enabled && pending >> 13 != 3) Pull(); // while stopped, autopull runs before any instruction but OUT (checked on a Pico H)
                Step(0);
                if(!Enabled && lastStall == Stall.Any) Step(0); // OUT completes after the word is pulled (checked as well)
                Due = due;
                if((p.irqSet | p.irqClear) != 0) p.irqFlags = p.irqFlags & ~p.irqClear | p.irqSet;
                if((p.levelMask | p.dirMask) != 0) p.ApplyPads();
                p.running = nested;
            }

            // Not active while stopped (checked on a Pico H)
            public void BackgroundPull() { if(Enabled) Pull(); }

            // If the next instruction is OUT, it refills the empty OSR itself and that takes one cycle (OUT pseudocode in datasheet 3.5.4.2)
            public bool NextIsOut => (pending >= 0 ? (uint)pending : p.instructions[pc]) >> 13 == 3
                && (Parked != Stall.None || Due < (p.cycle << 8) + div);

            private void Pull()
            {
                if(autopull && osrCount >= pullThreshold && Tx.Count != 0)
                {
                    osr = Tx.Dequeue(); osrCount = 0; TxTaken++; p.fifoChanged = true;
                }
            }

            // While an irq wait is pending, a jump elsewhere still stalls on any instruction until the old flag is cleared.
            // If the target is an irq wait, it sets its flag and goes on without waiting (both checked on a Pico H)
            private Stall WaitForIrq(uint op, bool forced)
            {
                var flagSet = (p.irqFlags & irqWaitFlag) != 0;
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
                    if(!jumped) pc = pc == wrapTop ? wrapBottom : (pc + 1) & 31;
                    irqMoved = true;
                }

                // Side-set wins over OUT / SET in the same cycle
                if(sideMask != 0)
                {
                    if((exec >> 29 & 1) != 0) { p.dirValue = p.dirValue & ~sideMask | sideValue; p.dirMask |= sideMask; }
                    else { p.levelValue = p.levelValue & ~sideMask | sideValue; p.levelMask |= sideMask; }
                }

                if(stall == Stall.Any) { Due += div; return; } // wait for one cycle
                if(stall != Stall.None) { Due += div; Parked = stall; BackgroundPull(); return; }

                pending = newPending;
                if(newPending >= 0) delay = 0;
                if(!jumped && !forced) pc = pc == wrapTop ? wrapBottom : (pc + 1) & 31;
                if(op >> 13 != 3) BackgroundPull();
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
                    case 6: take = (p.inputs >> jmpPin & 1) != 0; break;
                    default: take = osrCount < pullThreshold; break;
                    }
                    if(take) Jump((uint)n);
                    return Stall.None;
                case 1: // WAIT
                    var polarity = op >> 7 & 1;
                    switch(op >> 5 & 3)
                    {
                    case 0: return (p.inputs >> n & 1) == polarity ? Stall.None : Stall.Pin;
                    case 1: return (p.inputs >> (n + inBase & 31) & 1) == polarity ? Stall.None : Stall.Pin;
                    case 2:
                        var f = IrqIndex(n);
                        if((p.irqFlags >> f & 1) != polarity) return Stall.Irq;
                        if(polarity == 1) p.irqClear |= 1u << f;
                        return Stall.None;
                    }
                    return Stall.None;
                case 2: // IN
                    if(n == 0) n = 32;
                    var count = Math.Min(32, isrCount + n);
                    var push = autopush && count >= pushThreshold;
                    if(push && Rx.Count >= RxDepth) { p.fdebug |= 1u << Index; return Stall.Rx; }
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
                    BackgroundPull();
                    switch(op >> 5 & 7)
                    {
                    case 0: OutPins(o); break;
                    case 1: x = o; break;
                    case 2: y = o; break;
                    case 4: SetDirs(o, outBase, outCount); break;
                    case 5: Jump(o & 31); break;
                    case 6: isr = o; isrCount = n; break;
                    case 7: newPending = (ushort)o; break;
                    }
                    return Stall.None;
                case 4: // PUSH, PULL
                    var conditional = (op >> 6 & 1) != 0;
                    var block = (op >> 5 & 1) != 0;
                    if((op >> 7 & 1) == 0)
                    {
                        if(conditional && isrCount < pushThreshold) return Stall.None;
                        if(Rx.Count >= RxDepth)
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
                    else { osr = Tx.Dequeue(); TxTaken++; p.fifoChanged = true; }
                    osrCount = 0;
                    return Stall.None;
                case 5: // MOV
                    uint m = 0;
                    switch(op & 7)
                    {
                    case 0: m = Pins(); break;
                    case 1: m = x; break;
                    case 2: m = y; break;
                    case 5: m = ((exec >> 4 & 1) == 0 ? Tx.Count : Rx.Count) < (int)(exec & 15) ? uint.MaxValue : 0; break;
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
                    case 4: newPending = (ushort)m; break;
                    case 5: Jump(m & 31); break;
                    case 6: isr = m; isrCount = 0; break;
                    case 7: osr = m; osrCount = 0; break;
                    }
                    return Stall.None;
                case 6: // IRQ
                    var flag = 1u << IrqIndex(n);
                    if((op >> 6 & 1) != 0) { p.irqClear |= flag; return Stall.None; }
                    if((op >> 5 & 1) == 0) { p.irqSet |= flag; return Stall.None; }
                    p.irqSet |= flag;
                    if(irqPassing) return Stall.None;
                    irqWaiting = true; irqWaitFlag = flag; irqWaitForced = forced; irqMoved = irqReleased = false;
                    return Stall.Irq;
                default: // SET
                    switch(op >> 5 & 7)
                    {
                    case 0: SetLevels((uint)n, setBase, setCount); break;
                    case 1: x = (uint)n; break;
                    case 2: y = (uint)n; break;
                    case 4: SetDirs((uint)n, setBase, setCount); break;
                    }
                    return Stall.None;
                }
            }

            private void Jump(uint target) { pc = (int)target; jumped = true; }
            private void Push() { Rx.Enqueue(isr); RxAdded++; isr = 0; isrCount = 0; p.fifoChanged = true; }
            private uint Pins() => inBase == 0 ? p.inputs : p.inputs >> inBase | p.inputs << (32 - inBase);
            private int IrqIndex(int n) => (n & 16) == 0 ? n & 7 : n & 4 | n + Index & 3;

            private void OutPins(uint v)
            {
                if((exec >> 18 & 1) != 0 && (v >> (int)(exec >> 19 & 31) & 1) == 0) return; // INLINE_OUT_EN
                SetLevels(v, outBase, outCount);
            }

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

            private readonly RP2040ManagedPio p;
            private uint clkdiv, exec, shift, pin, x, y, osr, isr, sideMask, sideValue, loopPc;
            private ulong div = 256, heldDelay;
            public ulong ForcedAt = ulong.MaxValue;
            private ushort forcedOp;
            private int pc, osrCount = 32, isrCount, pending = -1, newPending, wrapTop, wrapBottom, jmpPin;
            private int pullThreshold, pushThreshold, sideCount, setCount, outCount, inBase, sideBase, setBase, outBase;
            private bool outRight, inRight, autopull, autopush, irqWaiting, irqMoved, irqReleased, irqPassing, irqWaitForced, jumped;
            private uint irqWaitFlag;
            private Stall lastStall;
        }
    }
}
