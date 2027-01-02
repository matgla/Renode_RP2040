/**
 * rp_dma.cs
 *
 * Copyright (c) 2026 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

//
// DMA of RP2040 and RP2350.
//
// Written from section 2.5 and 2.1.4 of the RP2040 datasheet, the register headers of pico-sdk (RP2350: only the headers) and
// measurements on a Pico H and a Pico 2 H.
//
// Simplified timing:
// - A transfer takes one clock, a start of a channel too. Reads from the APB peripherals take 3 clocks, writes 4. Bus contention is not
//   simulated.
// - Transfers without a request (TREQ 0x3f) are done up to BatchCycles clocks ahead. Addresses and the count seem to be ahead of the
//   chip for that time. The end (BUSY, interrupt, CHAIN_TO) comes at the time of the last word, or at once if it is at most
//   ImmediateCycles clocks away.
// - Transfers paced by a peripheral (DREQ) are done when the request comes. If they don't lower the level of the FIFO, for example when
//   the channel doesn't access the peripheral that requests, BatchCycles of them are done and the next ones wait for that time.
// - Transfers paced by a timer of the DMA are grouped in steps of at least PacedInterval clocks (BatchCycles between memories). Slower
//   ones are done one by one at the right time. An access to the registers brings them up to date.
// - Channels that can run at the same time take turns after every word, see Select for HIGH_PRIORITY.
//
// The checksum (SNIFF) is calculated for every transfer, so transfers of the sniffed channel are not grouped.
// Not modelled: effects of the security and MPU registers of RP2350 (stored with a warning), FIFO_LEVELS (always 0).
//
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using System.Threading;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.Memory;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.DMA
{
    public class RpDma : IBlockResettable, IDoubleWordPeripheral, IWordPeripheral, IBytePeripheral, IKnownSize, IGPIOReceiver, INumberedGPIOOutput,
        IProvidesRegisterCollection<DoubleWordRegisterCollection>
    {
        public enum Chip
        {
            RP2040,
            RP2350,
        }

        public RpDma(IMachine machine, ulong address, Chip chip = Chip.RP2040, long frequency = 125000000)
        {
            this.machine = machine;
            this.frequency = (ulong)frequency;
            bus = machine.GetSystemBus(this);
            engine = new DmaEngine(bus);
            layout = chip == Chip.RP2350 ? Layout.RP2350 : Layout.RP2040;
            channels = Enumerable.Range(0, layout.Channels).Select(i => new Channel(i)).ToArray();
            timers = Enumerable.Range(0, TimerCount).Select(_ => new PacingTimer()).ToArray();
            interruptEnable = new uint[layout.Interrupts];
            interruptForce = new uint[layout.Interrupts];
            Connections = new ReadOnlyDictionary<int, IGPIO>(Enumerable.Range(0, layout.Interrupts).ToDictionary(i => i, _ => (IGPIO)new GPIO()));

            bus.Register(this, new BusMultiRegistration(address + 0x1000, 0x1000, "XOR"));
            bus.Register(this, new BusMultiRegistration(address + 0x2000, 0x1000, "SET"));
            bus.Register(this, new BusMultiRegistration(address + 0x3000, 0x1000, "CLEAR"));

            wakeTimer = new LimitTimer(machine.ClockSource, (ulong)frequency, this, "wake", direction: Direction.Ascending, enabled: false,
                workMode: WorkMode.OneShot, eventEnabled: true);
            wakeTimer.LimitReached += OnWake;

            RegistersCollection = new DoubleWordRegisterCollection(this);
            DefineRegisters();
            Reset();
        }

        public void Reset()
        {
            lock(sync)
            {
                foreach(var channel in channels)
                {
                    channel.Reset();
                    channel.SeenTotal = GetTotal(channel.Request);
                }
                foreach(var timer in timers)
                {
                    timer.Reset(now);
                }
                Array.Clear(pulses, 0, pulses.Length);
                Array.Clear(interruptEnable, 0, interruptEnable.Length);
                Array.Clear(interruptForce, 0, interruptForce.Length);
                RegistersCollection.Reset();
                rawInterrupts = 0;
                sniffControl = sniffData = 0;
                busyMask = 0;
                busFreeAt = now;
                servedHigh = 0;
                lastLow = -1;
                wakeTimer.Enabled = false;
                wakeAt = ulong.MaxValue;
                UpdateInterrupts();
            }
        }

        // By RESETS, while transfers run: what was due before the reset is done
        public void ResetBlock()
        {
            Synchronize();
            CatchUp();
            Reset();
        }

        public uint ReadDoubleWord(long offset)
        {
            Synchronize();
            // Nothing depends on the time
            if(wakeAt != ulong.MaxValue)
            {
                CatchUp();
            }
            lock(sync)
            {
                return Read(offset);
            }
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            Synchronize();
            CatchUp();
            lock(sync)
            {
                Write(offset, value);
            }
            Kick();
        }

        // Narrow writes are copied to all byte lanes and write the whole register (2.1.4)
        public void WriteByte(long offset, byte value) => WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        public void WriteWord(long offset, ushort value) => WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        public byte ReadByte(long offset) => (byte)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 3) * 8);
        public ushort ReadWord(long offset) => (ushort)(ReadDoubleWord(offset & ~3L) >> (int)(offset & 2) * 8);

        [ConnectionRegion("XOR")] public void WriteXor(long offset, uint value) => WriteAtomic(offset, value, (a, b) => a ^ b);
        [ConnectionRegion("SET")] public void WriteSet(long offset, uint value) => WriteAtomic(offset, value, (a, b) => a | b);
        [ConnectionRegion("CLEAR")] public void WriteClear(long offset, uint value) => WriteAtomic(offset, value, (a, b) => a & ~b);
        [ConnectionRegion("XOR")] public uint ReadXor(long offset) => ReadDoubleWord(offset);
        [ConnectionRegion("SET")] public uint ReadSet(long offset) => ReadDoubleWord(offset);
        [ConnectionRegion("CLEAR")] public uint ReadClear(long offset) => ReadDoubleWord(offset);

        // number is the DREQ number (table 120 of the datasheet, dreq.h for RP2350)
        public void OnGPIO(int number, bool value)
        {
            if(number < 0 || number >= FirstTimerRequest)
            {
                this.Log(LogLevel.Error, "No such data request: {0}", number);
                return;
            }
            lock(sync)
            {
                // Connecting a line calls this with false, before all sources exist
                if(value)
                {
                    FindSources();
                }
                if(sources[number] == null)
                {
                    // Without IDataRequestSource every rising edge is one request (2.5.3.2). Nobody knows how many words wait in such a
                    // device, so a request that no running channel waits for is only counted for DBG_CTDREQ
                    if(!value)
                    {
                        return;
                    }
                    pulses[number].Total++;
                    if(!channels.Any(x => x.Busy && !x.Draining && x.Request == number))
                    {
                        return;
                    }
                    pulses[number].Level = Math.Min(pulses[number].Level + 1, MaxCredit);
                }
                if(busyMask == 0)
                {
                    return;
                }
            }
            if(!Pumping)
            {
                UpdateTime(false);
            }
            Kick();
        }

        // System clock in Hz, 0 when it is stopped
        public long Frequency
        {
            get => (long)frequency;
            set
            {
                if(value < 0 || (ulong)value == frequency)
                {
                    return;
                }
                CatchUp();
                lock(sync)
                {
                    baseCycle = now;
                    baseTime = GetTime(false);
                    frequency = (ulong)value;
                    wakeTimer.Enabled = false;
                    wakeTimer.Frequency = Math.Max(1, (ulong)value);
                    wakeAt = ulong.MaxValue;
                }
                Kick();
            }
        }

        public long Size => 0x1000;

        // Null when nobody is interested
        public IDmaTransferObserver TransferObserver { get; set; }

        // Does everything that is due until now. Without it transfers can be late, up to the end of the quantum
        public void Update()
        {
            Synchronize();
            CatchUp();
        }

        // Called without locks before an access to the registers and before the end of a channel starts another one. Devices that
        // simulate many clocks in one call have to finish the past ones now
        protected virtual void Synchronize()
        {
        }

        public IReadOnlyDictionary<int, IGPIO> Connections { get; }

        public DoubleWordRegisterCollection RegistersCollection { get; }

        // ---- Registers ----

        private void DefineRegisters()
        {
            DefineInterruptClear((long)Registers.INTR, () => rawInterrupts);
            for(var i = 0; i < layout.Interrupts; i++)
            {
                var n = i;
                RegistersCollection.DefineRegister((long)Registers.INTE0 + 0x10 * n).WithValueField(0, 16, name: "INTE",
                    valueProviderCallback: _ => interruptEnable[n], writeCallback: (_, v) => { interruptEnable[n] = (uint)v; UpdateInterrupts(); });
                RegistersCollection.DefineRegister((long)Registers.INTF0 + 0x10 * n).WithValueField(0, 16, name: "INTF",
                    valueProviderCallback: _ => interruptForce[n], writeCallback: (_, v) => { interruptForce[n] = (uint)v; UpdateInterrupts(); });
                DefineInterruptClear((long)Registers.INTS0 + 0x10 * n, () => GetInterruptStatus(n));
            }
            for(var i = 0; i < TimerCount; i++)
            {
                var timer = timers[i];
                var request = FirstTimerRequest + i;
                RegistersCollection.DefineRegister(layout.TimerOffset + 4 * i).WithValueField(0, 32, name: "TIMER",
                    valueProviderCallback: _ => timer.Ratio, writeCallback: (_, v) =>
                    {
                        // Count the requests of the old rate first
                        foreach(var channel in channels.Where(x => x.Request == request))
                        {
                            RefreshCredit(channel);
                        }
                        timer.SetRatio((uint)v, now);
                    });
            }

            var common = layout.CommonOffset;
            RegistersCollection.DefineRegister(common + MultiTrigger).WithValueField(0, 16, FieldMode.Write, name: "MULTI_CHAN_TRIGGER",
                writeCallback: (_, v) =>
                {
                    foreach(var channel in channels.Where(x => (v >> x.Index & 1) != 0))
                    {
                        Start(channel);
                    }
                });
            RegistersCollection.DefineRegister(common + 0x04).WithValueField(0, 12, name: "SNIFF_CTRL",
                valueProviderCallback: _ => sniffControl, writeCallback: (_, v) =>
                {
                    sniffControl = (uint)v;
                    foreach(var channel in channels)
                    {
                        channel.Version++;
                    }
                });
            RegistersCollection.DefineRegister(common + 0x08).WithValueField(0, 32, name: "SNIFF_DATA",
                valueProviderCallback: _ => GetSniffResult(), writeCallback: (_, v) => sniffData = (uint)v);
            RegistersCollection.DefineRegister(common + 0x10).WithValueField(0, 24, FieldMode.Read, name: "FIFO_LEVELS");
            // Reads 0 because an abort is done at once
            RegistersCollection.DefineRegister(common + ChannelAbort).WithValueField(0, 16, FieldMode.Write, name: "CHAN_ABORT",
                writeCallback: (_, v) => Abort((uint)v));
            RegistersCollection.DefineRegister(common + 0x18).WithValueField(0, 5, FieldMode.Read, name: "N_CHANNELS",
                valueProviderCallback: _ => (ulong)layout.Channels);

            if(layout == Layout.RP2350)
            {
                DefineSecurityRegisters();
            }
        }

        // No effect, only stored
        private void DefineSecurityRegisters()
        {
            Action<long, uint, uint> define = (offset, mask, reset) =>
                RegistersCollection.DefineRegister(offset, reset).WithValueField(0, 32, out var field, name: "SECURITY",
                    writeCallback: (_, __) => this.Log(LogLevel.Warning, "Security and MPU registers have no effect (offset 0x{0:X})", offset),
                    valueProviderCallback: null, changeCallback: null).WithWriteCallback((_, v) => field.Value = v & mask);

            foreach(var channel in channels)
            {
                // Locked by the first write to the channel (LOCK)
                RegistersCollection.DefineRegister(0x480 + 4 * channel.Index).WithValueField(0, 3, name: "SECCFG_CH",
                    valueProviderCallback: _ => channel.Security, writeCallback: (_, v) =>
                    {
                        if((channel.Security & 4) == 0)
                        {
                            channel.Security = (uint)v;
                            this.Log(LogLevel.Warning, "Security configuration of channel {0} has no effect", channel.Index);
                        }
                    });
            }
            for(var i = 0; i < 4; i++)
            {
                define(0x4C0 + 4 * i, 0x3, 0x3);
            }
            define(0x4D0, 0x3FF, 0x3FF);
            define(0x500, 0xE, 0);
            for(var i = 0; i < 8; i++)
            {
                define(0x504 + 8 * i, 0xFFFFFFE0, 0);
                define(0x508 + 8 * i, 0xFFFFFFE7, 0);
            }
        }

        // INTR and all INTSn clear the same flags
        private void DefineInterruptClear(long offset, Func<uint> value)
        {
            RegistersCollection.DefineRegister(offset).WithValueField(0, 16, name: "INTR",
                valueProviderCallback: _ => value(), writeCallback: (_, v) => { rawInterrupts &= ~(uint)v; UpdateInterrupts(); });
        }

        private uint GetInterruptStatus(int n) => rawInterrupts & interruptEnable[n] | interruptForce[n];

        private void UpdateInterrupts()
        {
            for(var i = 0; i < layout.Interrupts; i++)
            {
                Connections[i].Set(GetInterruptStatus(i) != 0);
            }
        }

        // The four aliases (table 119), the last register of each one is the trigger
        private static readonly ChannelField[] aliases =
        {
            ChannelField.ReadAddress, ChannelField.WriteAddress, ChannelField.TransferCount, ChannelField.Control,
            ChannelField.Control, ChannelField.ReadAddress, ChannelField.WriteAddress, ChannelField.TransferCount,
            ChannelField.Control, ChannelField.TransferCount, ChannelField.ReadAddress, ChannelField.WriteAddress,
            ChannelField.Control, ChannelField.WriteAddress, ChannelField.TransferCount, ChannelField.ReadAddress,
        };

        private bool TryGetChannel(long offset, long start, out Channel channel)
        {
            var index = (offset - start) / 0x40;
            channel = offset >= start && index < channels.Length ? channels[index] : null;
            return channel != null;
        }

        private uint Read(long offset)
        {
            if(TryGetChannel(offset, 0, out var channel))
            {
                switch(aliases[offset % 0x40 / 4])
                {
                case ChannelField.ReadAddress:
                    return channel.ReadAddress;
                case ChannelField.WriteAddress:
                    return channel.WriteAddress;
                case ChannelField.TransferCount:
                    // 0 before the start (measured on a Pico H). The written value is in DBG_TCR
                    return channel.Live;
                default:
                    return ReadControl(channel);
                }
            }
            if(TryGetChannel(offset, DebugOffset, out channel))
            {
                switch(offset % 0x40)
                {
                case 0:
                    RefreshCredit(channel);
                    return (uint)Math.Min(channel.Credit, MaxCredit);
                case 4:
                    return channel.Reload;
                }
            }
            return RegistersCollection.Read(offset);
        }

        private uint ReadControl(Channel channel)
        {
            var value = channel.Control;
            if(channel.Busy)
            {
                value |= layout.Busy;
            }
            if(channel.ReadError)
            {
                value |= AhbError | ReadError;
            }
            if(channel.WriteError)
            {
                value |= AhbError | WriteError;
            }
            return value;
        }

        private void Write(long offset, uint value)
        {
            FindSources();
            if(TryGetChannel(offset, 0, out var channel))
            {
                switch(aliases[offset % 0x40 / 4])
                {
                case ChannelField.ReadAddress:
                    channel.ReadAddress = value;
                    break;
                case ChannelField.WriteAddress:
                    channel.WriteAddress = value;
                    break;
                case ChannelField.TransferCount:
                    channel.Reload = value;
                    break;
                default:
                    WriteControl(channel, value);
                    break;
                }
                channel.Security |= 4;
                channel.Version++;
                if(offset % 0x10 == 0xC)
                {
                    Trigger(channel, value);
                }
                return;
            }
            if(TryGetChannel(offset, DebugOffset, out channel))
            {
                if(offset % 0x40 == 0)
                {
                    Handshake(channel);
                }
                return;
            }
            RegistersCollection.Write(offset, value);
        }

        private void WriteControl(Channel channel, uint value)
        {
            RefreshCredit(channel);
            // Writing 1 to AHB_ERROR clears both, measured on RP2350 (tests/hardware/dma_questions)
            channel.ReadError &= (value & (AhbError | ReadError)) == 0;
            channel.WriteError &= (value & (AhbError | WriteError)) == 0;
            channel.Control = value & layout.Writable;

            var request = layout.Request.Get(value);
            if(request != channel.Request)
            {
                channel.Request = request;
                channel.Credit = 0;
                channel.SeenTotal = GetTotal(request);
                if(channel.Busy)
                {
                    Handshake(channel);
                }
            }
            if(layout.DataSize.Get(value) == 3)
            {
                this.Log(LogLevel.Warning, "Channel {0}: DATA_SIZE 3 is reserved, using words", channel.Index);
            }
        }

        private void WriteAtomic(long offset, uint value, Func<uint, uint, uint> operation)
        {
            Synchronize();
            CatchUp();
            lock(sync)
            {
                // An alias reads the register and writes the result back, also for flags cleared by writing 1: SET clears every flag of
                // INTR that is set, CLEAR of a flag keeps it and clears the others. Measured on RP2350 (tests/hardware/dma_questions).
                // XOSC, ROSC and PLL are different, see RP2040PeripheralBase
                value = operation(Read(offset), value);
                Write(offset, value);
            }
            Kick();
        }

        // ---- Start and end ----

        private void Trigger(Channel channel, uint value)
        {
            if(value != 0)
            {
                Start(channel);
                return;
            }
            // A null trigger doesn't start the channel. With IRQ_QUIET it raises the interrupt (2.5.2.3).
            // Writing 0 to CTRL clears also IRQ_QUIET, so there is no interrupt (not stated in the datasheet)
            if(layout.IrqQuiet.IsSet(channel.Control))
            {
                RaiseInterrupt(channel);
            }
        }

        private void Start(Channel channel)
        {
            if(channel.Busy || !channel.Enabled)
            {
                return;
            }
            if(channel.Request < FirstTimerRequest && !channels.Any(x => x.Busy && x.Request == channel.Request))
            {
                pulses[channel.Request].Level = 0;
            }
            channel.Live = channel.Reload;
            channel.Busy = true;
            channel.Moved = false;
            channel.WarnedUnaligned = false;
            channel.Unanswered = 0;
            channel.Sequence++;
            channel.Version++;
            channel.Source = channel.Destination = default(Region);
            busyMask |= 1u << channel.Index;
            Handshake(channel);
            busFreeAt = Math.Max(busFreeAt, now) + 1;
            if(GetRemaining(channel) == 0)
            {
                // A start with a count of 0 ends at once (not stated in the datasheet)
                Drain(channel);
            }
        }

        // Counts the requests again. The datasheet mentions it only for a write to DBG_CTDREQ. If a start does it as well, it explains all
        // measurements on a Pico H: data that arrived before the start are moved, words taken by another channel leave no request
        protected void Handshake(Channel channel)
        {
            channel.SeenTotal = GetTotal(channel.Request);
            channel.Credit = channel.Request < FirstTimerRequest ? GetLevel(channel.Request) : 0;
        }

        // The last transfer is done, sets the time of the end
        private void Drain(Channel channel)
        {
            channel.Draining = true;
            channel.DoneAt = busFreeAt > now + ImmediateCycles && (channel.Request == PermanentRequest || layout.GetCount(channel.Reload) == 0) ? busFreeAt : now;
        }

        private void Finish(Channel channel)
        {
            var again = layout.GetMode(channel.Live) == TriggerSelfMode;
            Stop(channel);
            if(!layout.IrqQuiet.IsSet(channel.Control))
            {
                RaiseInterrupt(channel);
            }
            if(again)
            {
                Start(channel);
            }
            Chain(channel);
        }

        private void Chain(Channel channel)
        {
            var next = layout.ChainTo.Get(channel.Control);
            if(next != channel.Index && next < channels.Length)
            {
                // Its words were moved ahead of time and before those of this channel, so it has ended already and must not lose the
                // trigger: a control channel whose control block is done at once (dma/control_blocks)
                if(channels[next].Draining)
                {
                    Finish(channels[next]);
                }
                Start(channels[next]);
            }
        }

        private void Stop(Channel channel)
        {
            channel.Busy = channel.Draining = false;
            channel.Live = 0;
            channel.Sequence++;
            channel.Version++;
            busyMask &= ~(1u << channel.Index);
        }

        // Measured on a Pico H and a Pico 2 H, during a transfer and while waiting for a request:
        // - The interrupt flag is set on RP2040 and not on RP2350.
        // - CHAIN_TO starts the next channel only if at least one word was moved since the start.
        // Different from the chips: BUSY and CHAN_ABORT are 0 at once, and words moved ahead of time (up to BatchCycles) stay moved.
        // Nothing happens to a channel that isn't running. TRIGGER_SELF of RP2350 doesn't start the aborted channel again
        private void Abort(uint mask)
        {
            var aborted = channels.Where(x => (mask >> x.Index & 1) != 0 && x.Busy).ToArray();
            // Channels aborted together don't start each other
            foreach(var channel in aborted.Where(x => layout.AbortRaisesInterrupt && !layout.IrqQuiet.IsSet(x.Control)))
            {
                RaiseInterrupt(channel);
            }
            foreach(var channel in aborted.Where(x => x.Moved))
            {
                Chain(channel);
            }
            foreach(var channel in aborted)
            {
                Stop(channel);
            }
        }

        private void RaiseInterrupt(Channel channel)
        {
            rawInterrupts |= 1u << channel.Index;
            UpdateInterrupts();
        }

        // ---- Transfers ----

        // All transfers are done in this loop. A transfer may write to a device that requests the next one, or to the DMA itself (control
        // blocks): such calls only leave a mark, there is no recursion. No lock is held during bus accesses, so devices may use their own
        private void Kick()
        {
            if(Interlocked.Increment(ref pending) != 1)
            {
                return;
            }
            try
            {
                int seen;
                do
                {
                    seen = Volatile.Read(ref pending);
                    Pump();
                }
                while(Interlocked.Add(ref pending, -seen) != 0);
            }
            catch
            {
                Volatile.Write(ref pending, 0);
                throw;
            }
        }

        private bool Pumping => Volatile.Read(ref pending) != 0;

        private void Pump()
        {
            var synchronized = false;
            while(true)
            {
                Job job;
                lock(sync)
                {
                    synchronized |= !StartsAnother();
                    if(!synchronized)
                    {
                        job = default(Job);
                    }
                    else if(!TryGetJob(out job))
                    {
                        ScheduleWake();
                        return;
                    }
                }
                if(!synchronized)
                {
                    synchronized = true;
                    Synchronize();
                    continue;
                }
                var request = job.Channel.Request;
                var fromSource = request < FirstTimerRequest && sources[request] != null;
                var level = fromSource ? GetLevel(request) : 0;
                var result = Execute(ref job);
                if(result == Result.Done)
                {
                    // Only blocks have more than one transfer, and both of their addresses go up
                    TransferObserver?.OnTransfers(job.Source, job.Size, job.Destination, job.Size, job.Count);
                }
                lock(sync)
                {
                    var channel = job.Channel;
                    if(channel.Sequence != job.Sequence)
                    {
                        continue; // Aborted or reset by its own write
                    }
                    if(fromSource)
                    {
                        LimitUnanswered(channel, GetLevel(request) >= level);
                    }
                    if(result != Result.Done)
                    {
                        // An error stops the channel and raises the interrupt even with IRQ_QUIET (AHB_ERROR in CTRL)
                        channel.ReadError |= result == Result.ReadError;
                        channel.WriteError |= result == Result.WriteError;
                        SetErrorPosition(channel, ref job, result);
                        var live = channel.Live;
                        Stop(channel);
                        channel.Live = live;
                        RaiseInterrupt(channel);
                    }
                    else if(GetRemaining(channel) == 0)
                    {
                        Drain(channel);
                    }
                }
            }
        }

        // Measured: after a read error the registers still show the bad transfer, after a write error RP2350 is one transfer ahead of it
        // and RP2040 two
        private void SetErrorPosition(Channel channel, ref Job job, Result result)
        {
            if(result == Result.ReadError)
            {
                channel.ReadAddress = job.Before.ReadAddress;
                channel.WriteAddress = job.Before.WriteAddress;
                channel.Live = job.Before.Live;
            }
            else if(layout.WriteErrorAdvancesTwice && GetRemaining(channel) != 0)
            {
                GetTransfer(channel, out _, out var readStep, out var writeStep, out var readRing, out var writeRing, out _);
                Skip(channel, 1, readStep, writeStep, readRing, writeRing);
            }
        }

        // The request stays active when the transfers don't touch the FIFO behind it. Without a limit Pump would never return
        private void LimitUnanswered(Channel channel, bool unanswered)
        {
            channel.Unanswered = unanswered ? channel.Unanswered + 1 : 0;
            if(channel.Unanswered >= BatchCycles)
            {
                channel.Unanswered = 0;
                channel.HeldUntil = busFreeAt;
            }
        }

        private bool StartsAnother()
        {
            for(var mask = busyMask; mask != 0; mask &= mask - 1)
            {
                var channel = channels[LowestBit(mask)];
                if(channel.Draining && channel.DoneAt <= now && (layout.ChainTo.Get(channel.Control) != channel.Index || layout.GetMode(channel.Live) == TriggerSelfMode))
                {
                    return true;
                }
            }
            return false;
        }

        private bool TryGetJob(out Job job)
        {
            job = default(Job);
            busFreeAt = Math.Max(busFreeAt, now);

            // Ends come first. They start other channels, so repeat until nothing changes.
            // Every start moves busFreeAt and so DoneAt, that's why it ends also for channels chained to each other
            bool finished;
            do
            {
                finished = false;
                for(var mask = busyMask; mask != 0; mask &= mask - 1)
                {
                    var channel = channels[LowestBit(mask)];
                    if(channel.Draining && channel.DoneAt <= now)
                    {
                        Finish(channel);
                        finished = true;
                    }
                }
            }
            while(finished);

            if(busyMask == 0)
            {
                // The chips begin with the lowest channel after a pause
                servedHigh = 0;
                lastLow = -1;
                return false;
            }
            var ready = 0u;
            var high = 0u;
            for(var mask = busyMask; mask != 0; mask &= mask - 1)
            {
                var channel = channels[LowestBit(mask)];
                if(IsReady(channel))
                {
                    ready |= 1u << channel.Index;
                    high |= channel.HighPriority ? 1u << channel.Index : 0;
                }
            }
            if(ready == 0)
            {
                return false;
            }
            job = Issue(channels[Select(high, ready & ~high)], (ready & ready - 1) == 0);
            return true;
        }

        // The channel of the next transfer. In a round every channel with HIGH_PRIORITY has one turn, in the order of the numbers, then a
        // single one of the others. On RP2350 that one is left out if the last channel of the round is channel 0 or follows directly
        // after another one of the round: with HIGH_PRIORITY in channels 1 and 2 the others wait until both have finished.
        // Not in the datasheet, measured with all combinations of four channels on both chips (tests/hardware/dma_bus_questions)
        private int Select(uint high, uint low)
        {
            if(high != 0)
            {
                // Above the last one that had its turn
                var waiting = servedHigh == 0 ? high : high & ~(uint)((2UL << HighestBit(servedHigh)) - 1);
                if(waiting == 0 && (low == 0 || layout.SkipsLowPriority && (servedHigh & (servedHigh << 1 | 1) & 1u << HighestBit(servedHigh)) != 0))
                {
                    servedHigh = 0;
                    waiting = high;
                }
                if(waiting != 0)
                {
                    servedHigh |= 1u << LowestBit(waiting);
                    return LowestBit(waiting);
                }
            }
            servedHigh = 0;
            var next = low & ~(uint)((2UL << lastLow) - 1);
            lastLow = LowestBit(lastLow < 0 || next == 0 ? low : next);
            return lastLow;
        }

        private bool IsReady(Channel channel)
        {
            // A channel started with an error flag waits until it is cleared, BUSY is set
            if(channel.Draining || !channel.Enabled || channel.ReadError || channel.WriteError || now < channel.HeldUntil)
            {
                return false;
            }
            if(channel.Request == PermanentRequest)
            {
                return busFreeAt < now + BatchCycles;
            }
            RefreshCredit(channel);
            // The present level of the FIFO decides and not the counted requests, so a cleared FIFO never overflows or underflows
            return channel.Request >= FirstTimerRequest ? channel.Credit > 0 : GetLevel(channel.Request) > 0;
        }

        // Advances the registers and returns the transfer to do. If it writes to its own registers, the written value stays
        private Job Issue(Channel channel, bool alone)
        {
            GetTransfer(channel, out var size, out var readStep, out var writeStep, out var readRing, out var writeRing, out var swap);

            var source = channel.ReadAddress;
            var destination = channel.WriteAddress;
            if(((source | destination) & (size - 1)) != 0)
            {
                // Software has to align the addresses, the behaviour is not defined (2.5.1.1)
                if(!channel.WarnedUnaligned)
                {
                    channel.WarnedUnaligned = true;
                    this.Log(LogLevel.Warning, "Channel {0}: unaligned address (0x{1:X8} -> 0x{2:X8})", channel.Index, source, destination);
                }
                source &= ~(size - 1);
                destination &= ~(size - 1);
            }
            Resolve(ref channel.Source, source);
            Resolve(ref channel.Destination, destination);

            var before = new Position { ReadAddress = channel.ReadAddress, WriteAddress = channel.WriteAddress, Live = channel.Live };
            var count = 1u;
            // The result of a block copy is the same only between memories that don't overlap, with both addresses going up
            if(alone && !IsSniffed(channel) && channel.IsMemoryToMemory && !swap && readStep == size && writeStep == size && channel.Request >= FirstTimerRequest)
            {
                var limit = (ulong)GetRemaining(channel);
                limit = Math.Min(limit, channel.Request == PermanentRequest ? now + BatchCycles - busFreeAt : (ulong)channel.Credit);
                limit = Math.Min(limit, GetContiguous(source, readRing, channel.Source) / size);
                limit = Math.Min(limit, GetContiguous(destination, writeRing, channel.Destination) / size);
                var bytes = limit * size;
                if(limit > 1 && (source + bytes <= destination || destination + bytes <= source))
                {
                    count = (uint)limit;
                }
            }

            Skip(channel, count, readStep, writeStep, readRing, writeRing);
            if(channel.Request < FirstTimerRequest && sources[channel.Request] == null)
            {
                pulses[channel.Request].Level--;
            }
            busFreeAt += count * GetClocks(source, destination);

            return new Job
            {
                Before = before,
                Channel = channel, Sequence = channel.Sequence, ReadFrom = channel.Source, WriteTo = channel.Destination,
                Source = source, Destination = destination, Size = size, Count = count, Swap = swap,
            };
        }

        // The read and the write overlap on AHB. The same bank of the SRAM for both is not simulated
        private static uint GetClocks(uint source, uint destination)
        {
            var clocks = (IsApb(source) ? ApbReadClocks : 0) + (IsApb(destination) ? ApbWriteClocks : 0);
            return clocks == 0 ? 1 : clocks;
        }

        private static bool IsApb(uint address) => address >= PeripheralsStart && address < AhbPeripheralsStart;

        protected void GetTransfer(Channel channel, out uint size, out uint readStep, out uint writeStep, out uint readRing, out uint writeRing,
            out bool swap)
        {
            var control = channel.Control;
            var sizeField = layout.DataSize.Get(control);
            size = sizeField == 0 ? 1u : sizeField == 1 ? 2u : 4u;
            readStep = GetStep(layout.IncrementRead.IsSet(control), layout.ReverseRead.IsSet(control), size);
            writeStep = GetStep(layout.IncrementWrite.IsSet(control), layout.ReverseWrite.IsSet(control), size);
            var ring = layout.RingSize.Get(control);
            var ringOnWrite = layout.RingOnWrite.IsSet(control);
            readRing = ringOnWrite ? 0 : ring;
            writeRing = ringOnWrite ? ring : 0;
            swap = layout.ByteSwap.IsSet(control);
        }

        // Registers after count transfers
        protected void Skip(Channel channel, uint count, uint readStep, uint writeStep, uint readRing, uint writeRing)
        {
            channel.Moved = true;
            channel.ReadAddress = Advance(channel.ReadAddress, readStep * count, readRing);
            channel.WriteAddress = Advance(channel.WriteAddress, writeStep * count, writeRing);
            if(layout.GetMode(channel.Live) != EndlessMode)
            {
                channel.Live -= count;
            }
            if(channel.Request != PermanentRequest)
            {
                channel.Credit = Math.Max(0, channel.Credit - count);
            }
        }

        private static uint GetStep(bool increment, bool reverse, uint size)
        {
            // Only RP2350: both bits step back, REV alone steps by two (INCR_x_REV in CTRL)
            return increment ? (reverse ? 0 - size : size) : (reverse ? 2 * size : 0);
        }

        // Wraps on a boundary of 2^n bytes (RING_SIZE, also measured on a Pico H)
        protected static uint Advance(uint address, uint step, uint ring)
        {
            var mask = ring == 0 ? uint.MaxValue : (1u << (int)ring) - 1;
            return address & ~mask | address + step & mask;
        }

        protected static ulong GetContiguous(uint address, uint ring, Region region)
        {
            var end = region.End - address;
            return ring == 0 ? end : Math.Min(end, (1UL << (int)ring) - (address & (1UL << (int)ring) - 1));
        }

        protected void Resolve(ref Region region, uint address)
        {
            if(region.Kind != RegionKind.None && address >= region.Start && address < region.End)
            {
                return;
            }
            // SIO belongs to the processors
            if(address >= PeripheralsEnd || layout.IsUnused(address))
            {
                region = default(Region);
                return;
            }
            var target = bus.WhatIsAt(address);
            if(target == null)
            {
                region = default(Region);
                if(address >= PeripheralsStart && address < PeripheralsEnd)
                {
                    region.Start = address & ~3u;
                    region.End = region.Start + 4;
                    region.Kind = RegionKind.Unmodelled;
                }
                return;
            }
            var range = target.RegistrationPoint.Range;
            region.Start = range.StartAddress;
            region.End = range.EndAddress + 1;
            region.Kind = target.Peripheral is IMapped || target.Peripheral is ArrayMemory ? RegionKind.Memory
                : target.Peripheral is IDoubleWordPeripheral ? RegionKind.Registers : RegionKind.Other;
        }

        private Result Execute(ref Job job)
        {
            if(job.ReadFrom.Kind == RegionKind.None)
            {
                this.Log(LogLevel.Warning, "Channel {0}: read bus error at 0x{1:X8}", job.Channel.Index, job.Source);
                return Result.ReadError;
            }
            if(job.WriteTo.Kind == RegionKind.None)
            {
                this.Log(LogLevel.Warning, "Channel {0}: write bus error at 0x{1:X8}", job.Channel.Index, job.Destination);
                return Result.WriteError;
            }
            if(job.Count > 1)
            {
                engine.IssueCopy(new Request((ulong)job.Source, (ulong)job.Destination, (int)(job.Count * job.Size), (TransferType)job.Size, (TransferType)job.Size));
                return Result.Done;
            }
            var data = ReadUnit(job.ReadFrom.Kind, job.Source, job.Size);
            if(job.Swap)
            {
                data = SwapBytes(data, job.Size);
            }
            lock(sync)
            {
                if(IsSniffed(job.Channel))
                {
                    Sniff(data, job.Size);
                }
            }
            WriteUnit(job.WriteTo.Kind, job.Destination, job.Size, data);
            return Result.Done;
        }

        private static uint SwapBytes(uint data, uint size)
        {
            return size == 1 ? data : size == 2 ? (data & 0xFF) << 8 | data >> 8 & 0xFF
                : data << 24 | (data & 0xFF00) << 8 | data >> 8 & 0xFF00 | data >> 24;
        }

        // ---- Checksum (2.5.5.2) ----

        protected bool IsSniffed(Channel channel) => (sniffControl & 1) != 0 && (sniffControl >> 1 & 0xF) == channel.Index && layout.SniffEnable.IsSet(channel.Control);

        // data is the value after BSWAP of the channel (see SNIFF_CTRL.BSWAP).
        // What the datasheet leaves open follows measurements on a Pico H and a Pico 2 H
        private void Sniff(uint data, uint size)
        {
            var bits = (int)size * 8;
            // The lowest byte goes first into the CRC. BSWAP of SNIFF only reverses this order, it has no effect on sum and parity.
            // UpdateCrc starts with the highest bit, so the first byte has to be at the top
            var swapped = SwapBytes(data, size);
            var (first, last) = (sniffControl & SniffSwap) != 0 ? (data, swapped) : (swapped, data);
            switch(sniffControl >> 5 & 0xF)
            {
            case 0x0:
                sniffData = UpdateCrc(sniffData, first, bits, 0x04C11DB7, 31);
                break;
            case 0x1:
                sniffData = UpdateCrc(sniffData, ReverseBits(last) >> 32 - bits, bits, 0x04C11DB7, 31);
                break;
            case 0x2:
                sniffData = UpdateCrc(sniffData, first, bits, 0x1021, 15);
                break;
            case 0x3:
                sniffData = UpdateCrc(sniffData, ReverseBits(last) >> 32 - bits, bits, 0x1021, 15);
                break;
            case 0xE:
                sniffData = (sniffData ^ (uint)System.Numerics.BitOperations.PopCount(data)) & 1;
                break;
            case 0xF:
                sniffData += data;
                break;
            }
        }

        // Starts with the highest bit. top is the degree of the polynomial - 1
        private static uint UpdateCrc(uint crc, uint data, int bits, uint polynomial, int top)
        {
            for(var i = bits - 1; i >= 0; i--)
            {
                var feedback = (crc >> top ^ data >> i) & 1;
                crc = crc << 1 ^ (feedback != 0 ? polynomial : 0);
            }
            return top == 31 ? crc : crc & 0xFFFF;
        }

        private static uint ReverseBits(uint value)
        {
            var result = 0u;
            for(var i = 0; i < 32; i++)
            {
                result = result << 1 | value >> i & 1;
            }
            return result;
        }

        // Inversion and reversal only change the read value
        private uint GetSniffResult()
        {
            var value = (sniffControl & SniffReverse) != 0 ? ReverseBits(sniffData) : sniffData;
            return (sniffControl & SniffInvert) != 0 ? ~value : value;
        }

        // Peripherals are always accessed by 32 bits: a narrow read selects a lane, a narrow write is copied to all lanes (2.1.4)
        private uint ReadUnit(RegionKind kind, uint address, uint size)
        {
            if(kind == RegionKind.Registers || kind == RegionKind.Unmodelled)
            {
                var word = bus.ReadDoubleWord(address & ~3u) >> (int)(address & 3) * 8;
                return size == 4 ? word : word & ((1u << (int)size * 8) - 1);
            }
            return size == 1 ? bus.ReadByte(address) : size == 2 ? bus.ReadWord(address) : bus.ReadDoubleWord(address);
        }

        private void WriteUnit(RegionKind kind, uint address, uint size, uint data)
        {
            if(kind == RegionKind.Registers || kind == RegionKind.Unmodelled)
            {
                bus.WriteDoubleWord(address & ~3u, size == 1 ? data * 0x01010101u : size == 2 ? data * 0x00010001u : data);
                return;
            }
            switch(size)
            {
            case 1:
                bus.WriteByte(address, (byte)data);
                break;
            case 2:
                bus.WriteWord(address, (ushort)data);
                break;
            default:
                bus.WriteDoubleWord(address, data);
                break;
            }
        }

        // The count of ENDLESS doesn't go down
        protected uint GetRemaining(Channel channel) => layout.GetMode(channel.Live) == EndlessMode ? uint.MaxValue : layout.GetCount(channel.Live);

        // ---- Requests (2.5.3) ----

        // Adds new requests to the counter of the channel. All channels with this TREQ_SEL count, even stopped ones (measured on a Pico H)
        private void RefreshCredit(Channel channel)
        {
            var total = GetTotal(channel.Request);
            channel.Credit += (long)(total - channel.SeenTotal);
            channel.SeenTotal = total;
            // Requests of a timer are only counted late, a running channel of the chip has already used them
            if(channel.Request < FirstTimerRequest || !channel.Busy || !channel.Enabled)
            {
                channel.Credit = Math.Min(channel.Credit, MaxCredit);
            }
        }

        private ulong GetTotal(uint request)
        {
            if(request == PermanentRequest)
            {
                return 0;
            }
            if(request >= FirstTimerRequest)
            {
                return timers[request - FirstTimerRequest].GetTotal(now);
            }
            var source = sources[request];
            return source != null ? source.GetRequestTotal(sourceLines[request]) : pulses[request].Total;
        }

        private int GetLevel(uint request)
        {
            var source = sources[request];
            return source != null ? source.GetRequestLevel(sourceLines[request]) : (int)pulses[request].Level;
        }

        // Finds the sources that know their FIFO level. Lines are connected after the devices are created, so it is done on the first use
        private void FindSources()
        {
            if(sourcesFound)
            {
                return;
            }
            sourcesFound = true;
            foreach(var source in machine.GetPeripheralsOfType<IDataRequestSource>())
            {
                foreach(var line in source.Connections)
                {
                    foreach(var endpoint in line.Value.Endpoints.Where(x => x.Receiver == this && x.Number < FirstTimerRequest))
                    {
                        sources[endpoint.Number] = source;
                        sourceLines[endpoint.Number] = line.Key;
                    }
                }
            }
            foreach(var channel in channels)
            {
                channel.SeenTotal = GetTotal(channel.Request);
            }
        }

        // ---- Time ----

        private void CatchUp()
        {
            if(Pumping)
            {
                return; // Written by a transfer, e.g. a control block
            }
            UpdateTime(true);
            Kick();
        }

        private void UpdateTime(bool synchronize)
        {
            var time = GetTime(synchronize); // It may run timers, so it needs to be outside of the lock
            lock(sync)
            {
                AdvanceTo(time);
            }
        }

        private void AdvanceTo(ulong time)
        {
            if(time <= baseTime)
            {
                return;
            }
            var elapsed = time - baseTime;
            var seconds = elapsed / NanosecondsPerSecond;
            var cycles = seconds * frequency + elapsed % NanosecondsPerSecond * frequency / NanosecondsPerSecond;
            now = Math.Max(now, baseCycle + cycles);
        }

        // Virtual time in ns. An access from a core first brings the time up to the current instruction.
        // In a timer callback machine.ElapsedVirtualTime may already be at the end of the quantum, so the value of the clock source is used
        private ulong GetTime(bool synchronize)
        {
            if(synchronize && bus.TryGetCurrentCPU(out var cpu) && cpu is BaseCPU c)
            {
                c.SyncTime();
            }
            return machine.ClockSource.CurrentValue.TotalNanoseconds;
        }

        private void OnWake()
        {
            var time = GetTime(false);
            lock(sync)
            {
                AdvanceTo(time);
                now = Math.Max(now, wakeAt == ulong.MaxValue ? 0 : wakeAt);
                wakeAt = ulong.MaxValue;
            }
            Kick();
        }

        private void ScheduleWake()
        {
            var next = ulong.MaxValue;
            for(var mask = frequency == 0 ? 0 : busyMask; mask != 0; mask &= mask - 1)
            {
                var channel = channels[LowestBit(mask)];
                if(channel.Draining)
                {
                    next = Math.Min(next, channel.DoneAt);
                }
                else if(channel.Enabled && channel.Request == PermanentRequest)
                {
                    next = Math.Min(next, busFreeAt);
                }
                else if(channel.Enabled && now < channel.HeldUntil)
                {
                    next = Math.Min(next, channel.HeldUntil);
                }
                else if(channel.Enabled && channel.Request >= FirstTimerRequest)
                {
                    var timer = timers[channel.Request - FirstTimerRequest];
                    if(timer.Running)
                    {
                        var first = timer.GetTime(channel.SeenTotal + 1);
                        var last = timer.GetTime(channel.SeenTotal + GetRemaining(channel));
                        var interval = channel.IsMemoryToMemory ? BatchCycles : PacedInterval;
                        next = Math.Min(next, Math.Min(last, Math.Max(first, now + interval)));
                    }
                }
            }
            if(next == wakeAt)
            {
                return;
            }
            wakeAt = next;
            wakeTimer.Enabled = false;
            if(next != ulong.MaxValue)
            {
                wakeTimer.Limit = Math.Max(1, next - now);
                wakeTimer.Value = 0;
                wakeTimer.Enabled = true;
            }
        }

        protected static int LowestBit(uint mask) => System.Numerics.BitOperations.TrailingZeroCount(mask);
        private static int HighestBit(uint mask) => 31 - System.Numerics.BitOperations.LeadingZeroCount(mask);

        protected readonly object sync = new object();
        private readonly IMachine machine;
        protected readonly IBusController bus;
        private readonly DmaEngine engine;
        private readonly Layout layout;
        protected readonly Channel[] channels;
        private readonly PacingTimer[] timers;
        private readonly LimitTimer wakeTimer;
        private readonly uint[] interruptEnable;
        private readonly uint[] interruptForce;
        private readonly IDataRequestSource[] sources = new IDataRequestSource[FirstTimerRequest];
        private readonly int[] sourceLines = new int[FirstTimerRequest];
        private readonly PulseCount[] pulses = new PulseCount[FirstTimerRequest];
        private bool sourcesFound;
        private uint rawInterrupts;
        private uint sniffControl;
        private uint sniffData;
        protected uint busyMask;
        private uint servedHigh; // Channels with HIGH_PRIORITY that had their turn in this round
        private int lastLow = -1;
        private int pending;
        private ulong frequency;
        private ulong now; // In clocks
        private ulong baseCycle;
        private ulong baseTime;
        private ulong busFreeAt; // When the transfers done so far would end on the chip
        private ulong wakeAt = ulong.MaxValue;

        private const int TimerCount = 4;
        protected const uint FirstTimerRequest = 0x3B;
        private const uint PermanentRequest = 0x3F;
        private const uint TriggerSelfMode = 0x1;
        private const uint EndlessMode = 0xF;
        private const long MaxCredit = 0x3F; // Width of DBG_CTDREQ
        private const long DebugOffset = 0x800;
        private const long MultiTrigger = 0x00;
        private const long ChannelAbort = 0x14;
        private const uint AhbError = 1u << 31;
        private const uint SniffInvert = 1u << 11;
        private const uint SniffReverse = 1u << 10;
        private const uint SniffSwap = 1u << 9;
        private const uint ReadError = 1u << 30;
        private const uint WriteError = 1u << 29;
        private const ulong NanosecondsPerSecond = 1000000000;
        // Peripherals without a model are accessed like by a core, with a warning of the bus. Other addresses without anything are errors
        private const uint PeripheralsStart = 0x40000000;
        private const uint AhbPeripheralsStart = 0x50000000;
        private const uint PeripheralsEnd = 0x60000000;
        private const uint ApbReadClocks = 3;
        private const uint ApbWriteClocks = 4;
        private const ulong BatchCycles = 1024;
        private const ulong ImmediateCycles = 128;
        private const ulong PacedInterval = 128;

        // Common registers at the same address in both chips. The access log of Renode uses the names
        private enum Registers
        {
            INTR = 0x400,
            INTE0 = 0x404,
            INTF0 = 0x408,
            INTS0 = 0x40C,
            INTE1 = 0x414,
            INTF1 = 0x418,
            INTS1 = 0x41C,
        }

        private enum ChannelField { ReadAddress, WriteAddress, TransferCount, Control }

        protected enum RegionKind { None, Memory, Registers, Other, Unmodelled }

        private enum Result { Done, ReadError, WriteError }

        protected struct Region
        {
            public ulong Start;
            public ulong End;
            public RegionKind Kind;
        }

        private struct PulseCount
        {
            public long Level;
            public ulong Total;
        }

        private struct Position
        {
            public uint ReadAddress;
            public uint WriteAddress;
            public uint Live;
        }

        private struct Job
        {
            public Position Before;
            public Channel Channel;
            public uint Sequence;
            public Region ReadFrom;
            public Region WriteTo;
            public uint Source;
            public uint Destination;
            public uint Size;
            public uint Count;
            public bool Swap;
        }

        protected class Channel
        {
            public Channel(int index)
            {
                Index = index;
            }

            public void Reset()
            {
                ReadAddress = WriteAddress = Live = Reload = Control = Request = 0;
                Busy = Draining = ReadError = WriteError = false;
                Credit = 0;
                Unanswered = HeldUntil = 0;
                Security = 3;
                Sequence++;
                Version++;
            }

            public bool Enabled => (Control & 1) != 0;

            public bool HighPriority => (Control & 2) != 0;

            public bool IsMemoryToMemory => Source.Kind == RegionKind.Memory && Destination.Kind == RegionKind.Memory;

            public uint ReadAddress;
            public uint WriteAddress;
            public uint Live; // What is left of this sequence (RP2350: MODE in the upper bits)
            public uint Reload; // Written value, copied to Live by every start (2.5.1.2)
            public uint Control;
            public uint Request; // TREQ_SEL
            public bool Busy;
            public bool Moved; // At least one word since the start
            public bool Draining; // All words are moved, waits for DoneAt
            public bool ReadError;
            public bool WriteError;
            public bool WarnedUnaligned;
            public ulong DoneAt;
            public ulong Unanswered; // Transfers in a row that didn't lower the level of the requesting FIFO
            public ulong HeldUntil; // No transfer before this time, see LimitUnanswered
            public long Credit;
            public ulong SeenTotal;
            public uint Security;
            public uint Sequence; // Changed by every start, end and reset
            public int Version; // Changed also by every write to the registers of the channel and of the checksum
            public Region Source;
            public Region Destination;
            public readonly int Index;
        }

        // Timer of the DMA (2.5.5.1): X/Y * clk_sys requests, at most one in a clock
        private class PacingTimer
        {
            public void Reset(ulong now)
            {
                Ratio = 0;
                x = y = 0;
                baseTotal = 0;
                origin = now;
            }

            public void SetRatio(uint ratio, ulong now)
            {
                baseTotal = GetTotal(now);
                origin = now;
                Ratio = ratio;
                y = ratio & 0xFFFF;
                x = Math.Min(ratio >> 16, y);
            }

            // The remainder is kept, so the rate is exact also over a long time
            public ulong GetTotal(ulong now) => baseTotal + (Running ? (now - origin) * x / y : 0);

            // When the number of requests reaches total
            public ulong GetTime(ulong total) => origin + ((total - baseTotal) * y + x - 1) / x;

            public bool Running => x != 0;

            public uint Ratio { get; private set; }

            private ulong x;
            private ulong y;
            private ulong baseTotal;
            private ulong origin;
        }

        private struct Field
        {
            public Field(int position, int width)
            {
                this.position = position;
                mask = (1u << width) - 1;
            }

            public uint Get(uint value) => value >> position & mask;

            public bool IsSet(uint value) => Get(value) != 0;

            private readonly int position;
            private readonly uint mask; // 0: the chip doesn't have this field
        }

        // Differences between the chips, from dma.h of each one
        private class Layout
        {
            public uint GetMode(uint count) => CountBits == 32 ? 0 : count >> CountBits;

            public uint GetCount(uint count) => CountBits == 32 ? count : count & ((1u << CountBits) - 1);

            // Nothing answers between the peripherals, the accesses end with a bus error (measured)
            public bool IsUnused(uint address) => Unused.Any(x => address >= x.Start && address < x.End);

            public int Channels;
            public int Interrupts;
            public long TimerOffset;
            public long CommonOffset; // MULTI_CHAN_TRIGGER, the following registers have the same order on both chips
            public int CountBits;
            public uint Writable; // Bits of CTRL that read back as written
            public uint Busy;
            public bool AbortRaisesInterrupt;
            public bool SkipsLowPriority;
            public bool WriteErrorAdvancesTwice;
            public Region[] Unused;
            public Field DataSize;
            public Field IncrementRead;
            public Field ReverseRead;
            public Field IncrementWrite;
            public Field ReverseWrite;
            public Field RingSize;
            public Field RingOnWrite;
            public Field ChainTo;
            public Field Request;
            public Field IrqQuiet;
            public Field ByteSwap;
            public Field SniffEnable;

            public static readonly Layout RP2040 = new Layout
            {
                Channels = 12, Interrupts = 2, TimerOffset = 0x420, CommonOffset = 0x430, CountBits = 32,
                Writable = 0x00FFFFFF, Busy = 1u << 24, AbortRaisesInterrupt = true, WriteErrorAdvancesTwice = true,
                Unused = new[] { new Region { Start = 0x40070000, End = 0x50000000 }, new Region { Start = 0x50500000, End = 0x60000000 } },
                DataSize = new Field(2, 2), IncrementRead = new Field(4, 1), IncrementWrite = new Field(5, 1),
                RingSize = new Field(6, 4), RingOnWrite = new Field(10, 1), ChainTo = new Field(11, 4),
                Request = new Field(15, 6), IrqQuiet = new Field(21, 1), ByteSwap = new Field(22, 1), SniffEnable = new Field(23, 1),
            };

            public static readonly Layout RP2350 = new Layout
            {
                Channels = 16, Interrupts = 4, TimerOffset = 0x440, CommonOffset = 0x450, CountBits = 28,
                Writable = 0x03FFFFFF, Busy = 1u << 26, SkipsLowPriority = true,
                Unused = new[]
                {
                    new Region { Start = 0x40110000, End = 0x40120000 }, new Region { Start = 0x40168000, End = 0x50000000 },
                    new Region { Start = 0x50800000, End = 0x60000000 },
                },
                DataSize = new Field(2, 2), IncrementRead = new Field(4, 1), ReverseRead = new Field(5, 1),
                IncrementWrite = new Field(6, 1), ReverseWrite = new Field(7, 1),
                RingSize = new Field(8, 4), RingOnWrite = new Field(12, 1), ChainTo = new Field(13, 4),
                Request = new Field(17, 6), IrqQuiet = new Field(23, 1), ByteSwap = new Field(24, 1), SniffEnable = new Field(25, 1),
            };
        }
    }
}
