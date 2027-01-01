/**
 * rp_pwm_base.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // PWM slices shared by RP2040 and RP2350: the five slice registers at
    // stride 0x14, the EN and INTR globals and one INTE/INTF/INTS group per
    // IRQ line. The chips differ in the number of slices (8 vs 12), the
    // global offsets and the number of IRQ groups, passed by the derived
    // classes.
    //
    // The counter is advanced lazily from virtual time: Refresh() runs on
    // every register access, on a GPIO function change and at the end of
    // every quantum, and advances every enabled slice by the system-clock
    // cycles since the last refresh through its fractional divider.
    // It jumps from one event to the next (a compare level, TOP, 0). When the
    // pins of a slice are followed (a hook, an interrupt, an override) every
    // output edge is driven with its cycle, otherwise whole periods are
    // skipped and only the last level is driven, with the edges latched for
    // GPIO interrupts.
    // What the datasheets leave open follows measurements on RP2350, see
    // tests/hardware/pwm_questions.
    // DIVMODE 1-3 makes the B pin an input, the OR of its pins: the divider
    // gets a pulse in every cycle in which it is high, or one per rising or
    // falling edge. Changes from outside come through the events of
    // RpGpioBase: LevelsChanging advances with the old level, LevelChanged
    // takes the new one. While a slice has such an input, Refresh() moves all
    // followed slices together from one output edge to the next, so that a
    // slice can measure another one.
    public abstract class RpPwmBase : RP2040PeripheralBase, IBlockResettable, INumberedGPIOOutput
    {
        protected RpPwmBase(Machine machine, ulong address, int sliceCount, RpGpioBase gpio, IRPClocks clocks,
            long enOffset, long intrOffset, int interruptGroups) : base(machine, address)
        {
            this.sliceCount = sliceCount;
            this.gpio = gpio;
            this.clocks = clocks;
            this.enOffset = enOffset;
            this.intrOffset = intrOffset;
            this.sliceMask = (1u << sliceCount) - 1;
            csr = new uint[sliceCount];
            div = new uint[sliceCount];
            ctr = new uint[sliceCount];
            cc = new uint[sliceCount];
            top = new uint[sliceCount];
            latchedTop = new uint[sliceCount];
            latchedCc = new uint[sliceCount];
            direction = new bool[sliceCount];
            dividerAccumulator = new ulong[sliceCount];
            drivenLevel = new bool[sliceCount, 2];
            driven = new bool[sliceCount, 2];
            frozenLevel = new bool[sliceCount, 2];
            retard = new bool[sliceCount];
            bHigh = new bool[sliceCount];
            dreq = Enumerable.Range(0, sliceCount).Select(_ => new GPIO()).ToArray();
            Connections = new ReadOnlyDictionary<int, IGPIO>(Enumerable.Range(0, sliceCount).ToDictionary(i => i, i => (IGPIO)dreq[i]));
            inte = new uint[interruptGroups];
            intf = new uint[interruptGroups];
            irqLines = new GPIO[interruptGroups];
            for (var i = 0; i < interruptGroups; ++i)
            {
                irqLines[i] = new GPIO();
            }
            frequency = clocks?.SystemClockFrequency ?? 0;
            clocks?.OnSystemClockChange(OnSystemClockChange);
            wrapTimers = new LimitTimer[sliceCount];
            for (var k = 0; k < sliceCount; ++k)
            {
                var id = k;
                wrapTimers[k] = new LimitTimer(machine.ClockSource, Math.Max(1, frequency), this, "PWM_WRAP" + k,
                    direction: Direction.Ascending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true, autoUpdate: true)
                {
                    Value = 0,
                };
                wrapTimers[k].LimitReached += () => OnWrapTimerFired(id);
            }
            gpio.SubscribeOnFunctionChange(OnFunctionChange);
            gpio.LevelsChanging += OnLevelsChanging;
            gpio.LevelChanged += OnLevelChanged;
            machine.StateChanged += OnMachineStateChanged;
            DefineSliceRegisters();
            DefineEnAndIntr();
        }

        public override void Reset()
        {
            base.Reset();
            for (var i = 0; i < sliceCount; ++i)
            {
                csr[i] = 0;
                div[i] = 0x10;
                ctr[i] = 0;
                cc[i] = 0;
                top[i] = 0xffff;
                latchedTop[i] = 0xffff;
                latchedCc[i] = 0;
                direction[i] = true;
                dividerAccumulator[i] = 0;
                drivenLevel[i, 0] = drivenLevel[i, 1] = false;
                driven[i, 0] = driven[i, 1] = false;
                frozenLevel[i, 0] = frozenLevel[i, 1] = false;
                retard[i] = false;
                bHigh[i] = false;
                wrapTimers[i].Enabled = false;
                wrapTimers[i].Limit = 0;
                wrapTimers[i].Value = 0;
            }
            intr = 0;
            for (var i = 0; i < inte.Length; ++i)
            {
                inte[i] = 0;
                intf[i] = 0;
                irqLines[i].Unset();
            }
        }

        // RESETS resets the PWM while its pins are in use, they follow the cleared counters at once
        public void ResetBlock()
        {
            Refresh(Now());
            Reset();
            AfterWrite();
        }

        // INTR is write-one-to-clear. The XOR and CLEAR aliases clear a bit
        // when the write names it, the SET alias never does (base class).
        protected override uint WriteOneToClearMask(long offset)
        {
            return offset == intrOffset ? sliceMask : 0;
        }

        // IO registers ignore the width of a write: an 8- or 16-bit value is
        // replicated over all 32 bits (RP2040 2.1.4, RP2350 2.1.5).
        public override void WriteByte(long offset, byte value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x01010101u);
        }

        public override void WriteWord(long offset, ushort value)
        {
            WriteDoubleWord(offset & ~3L, value * 0x00010001u);
        }

        public override uint ReadDoubleWord(long offset)
        {
            Refresh(Now());
            return base.ReadDoubleWord(offset);
        }

        public override void WriteDoubleWord(long offset, uint value)
        {
            Refresh(Now());
            base.WriteDoubleWord(offset, value);
            AfterWrite();
        }

        public override void WriteDoubleWordXor(long offset, uint value)
        {
            Refresh(Now());
            base.WriteDoubleWordXor(offset, value);
            AfterWrite();
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            Refresh(Now());
            base.WriteDoubleWordSet(offset, value);
            AfterWrite();
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            Refresh(Now());
            base.WriteDoubleWordClear(offset, value);
            AfterWrite();
        }

        // The outputs react to a write at once, not at the next refresh
        private void AfterWrite()
        {
            if (refreshing)
            {
                // From the DMA or an interrupt hook at a wrap, while the slices
                // are at different cycles: the refresh does it at its end
                writtenInRefresh = writtenInWrap = true;
                return;
            }
            for (var k = 0; k < sliceCount; ++k)
            {
                DriveOutputs(k, cycle);
            }
            // A write may have changed DIVMODE, this is not an edge
            SampleBInputs();
            UpdateWrapTimers();
        }

        private void SampleBInputs()
        {
            for (var k = 0; k < sliceCount; ++k)
            {
                bHigh[k] = BInputLevel(k);
            }
        }

        // A pin, the level and the system-clock cycle of the change. Pins
        // driven inside one refresh share its virtual time, so devices and
        // testers that measure a waveform need the cycle.
        public event Action<int, bool, ulong> Driven;

        // DREQ_PWM_WRAPn, one pulse per wrap
        public IReadOnlyDictionary<int, IGPIO> Connections { get; }

        protected void DefineInterruptGroup(int group, long inteOffset, long intfOffset, long intsOffset)
        {
            RegistersCollection.DefineRegister(inteOffset)
                .WithValueField(0, sliceCount, valueProviderCallback: _ => inte[group],
                    writeCallback: (_, value) => { inte[group] = (uint)value; UpdateInterrupts(); UpdateWrapTimers(); },
                    name: "PWM_IRQ" + group + "_INTE")
                .WithReservedBits(sliceCount, 32 - sliceCount);
            RegistersCollection.DefineRegister(intfOffset)
                .WithValueField(0, sliceCount, valueProviderCallback: _ => intf[group],
                    writeCallback: (_, value) => { intf[group] = (uint)value; UpdateInterrupts(); },
                    name: "PWM_IRQ" + group + "_INTF")
                .WithReservedBits(sliceCount, 32 - sliceCount);
            // The datasheet only says "interrupt status after masking & forcing",
            // the formula is measured
            RegistersCollection.DefineRegister(intsOffset)
                .WithValueField(0, sliceCount, FieldMode.Read,
                    valueProviderCallback: _ => (intr & inte[group]) | intf[group], name: "PWM_IRQ" + group + "_INTS")
                .WithReservedBits(sliceCount, 32 - sliceCount);
        }

        private void DefineSliceRegisters()
        {
            for (var k = 0; k < sliceCount; ++k)
            {
                var id = k;
                var first = k * 0x14;
                RegistersCollection.DefineRegister(first)
                    .WithFlag(0, valueProviderCallback: _ => GetBit(csr, id, 1),
                        writeCallback: (_, value) => SetEnabled(id, value), name: "PWM_CH" + id + "_CSR_EN")
                    .WithFlag(1, valueProviderCallback: _ => GetBit(csr, id, 2),
                        writeCallback: (_, value) => SetBit(csr, id, 2, value), name: "PWM_CH" + id + "_CSR_PH_CORRECT")
                    .WithFlag(2, valueProviderCallback: _ => GetBit(csr, id, 4),
                        writeCallback: (_, value) => SetBit(csr, id, 4, value), name: "PWM_CH" + id + "_CSR_A_INV")
                    .WithFlag(3, valueProviderCallback: _ => GetBit(csr, id, 8),
                        writeCallback: (_, value) => SetBit(csr, id, 8, value), name: "PWM_CH" + id + "_CSR_B_INV")
                    .WithValueField(4, 2, valueProviderCallback: _ => (csr[id] >> 4) & 3,
                        writeCallback: (_, value) => csr[id] = (csr[id] & ~0x30u) | ((uint)(value & 3) << 4),
                        name: "PWM_CH" + id + "_CSR_DIVMODE")
                    // Self-clearing. PH_ADV moves the counter at once, PH_RET
                    // waits for the next count and swallows it
                    .WithFlag(6, valueProviderCallback: _ => retard[id],
                        writeCallback: (_, value) => { if (value) retard[id] = true; }, name: "PWM_CH" + id + "_CSR_PH_RET")
                    .WithFlag(7, valueProviderCallback: _ => false,
                        writeCallback: (_, value) => { if (value) AdvancePhase(id); }, name: "PWM_CH" + id + "_CSR_PH_ADV")
                    .WithReservedBits(8, 24);
                RegistersCollection.DefineRegister(first + 0x4)
                    .WithValueField(0, 4, valueProviderCallback: _ => div[id] & 0xf,
                        writeCallback: (_, value) => SetDivider(id, (div[id] & ~0xfu) | (uint)value),
                        name: "PWM_CH" + id + "_DIV_FRAC")
                    .WithValueField(4, 8, valueProviderCallback: _ => (div[id] >> 4) & 0xff,
                        writeCallback: (_, value) => SetDivider(id, (div[id] & 0xfu) | ((uint)value << 4)),
                        name: "PWM_CH" + id + "_DIV_INT")
                    .WithReservedBits(12, 20);
                RegistersCollection.DefineRegister(first + 0x8)
                    .WithValueField(0, 16, valueProviderCallback: _ => ctr[id],
                        writeCallback: (_, value) => { ctr[id] = (uint)value; direction[id] = true; },
                        name: "PWM_CH" + id + "_CTR")
                    .WithReservedBits(16, 16);
                RegistersCollection.DefineRegister(first + 0xc)
                    .WithValueField(0, 16, valueProviderCallback: _ => cc[id] & 0xffff,
                        writeCallback: (_, value) => cc[id] = (cc[id] & 0xffff0000u) | (uint)value,
                        name: "PWM_CH" + id + "_CC_A")
                    .WithValueField(16, 16, valueProviderCallback: _ => (cc[id] >> 16) & 0xffff,
                        writeCallback: (_, value) => cc[id] = (cc[id] & 0xffffu) | ((uint)value << 16),
                        name: "PWM_CH" + id + "_CC_B");
                RegistersCollection.DefineRegister(first + 0x10)
                    .WithValueField(0, 16, valueProviderCallback: _ => top[id],
                        // A TOP written while disabled is used from the start,
                        // measured on RP2350 with tests/hardware/pwm_questions
                        writeCallback: (_, value) => { top[id] = (uint)value; if (!GetBit(csr, id, 1)) latchedTop[id] = top[id]; },
                        name: "PWM_CH" + id + "_TOP")
                    .WithReservedBits(16, 16);
            }
        }

        private void DefineEnAndIntr()
        {
            // EN aliases the EN bit of every CHk_CSR, both ways.
            RegistersCollection.DefineRegister(enOffset)
                .WithValueField(0, sliceCount,
                    valueProviderCallback: _ =>
                    {
                        uint mask = 0;
                        for (var i = 0; i < sliceCount; ++i)
                        {
                            if ((csr[i] & 1) != 0)
                            {
                                mask |= 1u << i;
                            }
                        }
                        return mask;
                    },
                    writeCallback: (_, value) =>
                    {
                        for (var i = 0; i < sliceCount; ++i)
                        {
                            SetEnabled(i, ((uint)value >> i & 1) != 0);
                        }
                    }, name: "PWM_EN")
                .WithReservedBits(sliceCount, 32 - sliceCount);
            RegistersCollection.DefineRegister(intrOffset)
                .WithValueField(0, sliceCount, valueProviderCallback: _ => intr,
                    // Writing a 1 clears the flag, writing 0 keeps it.
                    writeCallback: (_, value) => { intr &= ~((uint)value & sliceMask); UpdateInterrupts(); }, name: "PWM_INTR")
                .WithReservedBits(sliceCount, 32 - sliceCount);
        }

        // CC and TOP are double-buffered: a write takes effect at the next
        // wrap. Measured on RP2350 with tests/hardware/pwm_questions: TOP
        // written while disabled is used from the start, CC only if the
        // slice starts at CTR = 0, otherwise after the next wrap.
        private void SetEnabled(int k, bool value)
        {
            if (GetBit(csr, k, 1) == value)
            {
                return;
            }
            if (!value)
            {
                FreezeOutputs(k);
            }
            SetBit(csr, k, 1, value);
            if (value)
            {
                latchedTop[k] = top[k];
                if (ctr[k] == 0)
                {
                    latchedCc[k] = cc[k];
                }
                // A stop clears the phase of the divider. The first count comes
                // at once and leaves FRAC + 15, measured on RP2350 with edges
                // of the B input
                dividerAccumulator[k] = Divisor16(k) + (div[k] & 0xf) - 1;
            }
        }

        private void SetDivider(int k, uint value)
        {
            div[k] = value;
            dividerAccumulator[k] = Math.Min(dividerAccumulator[k], Divisor16(k) - 1);
        }

        // The outputs of a disabled slice keep their level, only the inversion still works
        private void FreezeOutputs(int k)
        {
            frozenLevel[k, 0] = ctr[k] < Compare(k, false);
            frozenLevel[k, 1] = ctr[k] < Compare(k, true);
        }

        // --- Time ---

        // The time of the core that makes the access, it may be ahead of the
        // global one by up to a quantum. SyncTime() of a halted core runs one
        // quantum ahead, accesses from the monitor use the global time.
        private TimeInterval Now()
        {
            if (sysbus.TryGetCurrentCPU(out var cpu) && cpu is BaseCPU core && !core.IsHalted)
            {
                core.SyncTime();
                return core.TimeHandle.TotalElapsedTime;
            }
            return timeSource?.ElapsedVirtualTime ?? machine.LocalTimeSource?.ElapsedVirtualTime ?? TimeInterval.Empty;
        }

        private void OnMachineStateChanged(IMachine source, MachineStateChangedEventArgs state)
        {
            if (state.CurrentState == MachineStateChangedEventArgs.State.Started && timeSource == null)
            {
                timeSource = machine.LocalTimeSource;
                timeInitialized = true;
                lastTime = timeSource.ElapsedVirtualTime;
                timeSource.SyncHook += OnQuantumEnd;
            }
        }

        private void OnQuantumEnd(TimeInterval now)
        {
            Refresh(now);
        }

        private void OnSystemClockChange(long hz)
        {
            // Advance with the old frequency, then store the new one
            Refresh(Now());
            frequency = hz > 0 ? (ulong)hz : 0;
            foreach (var timer in wrapTimers)
            {
                if (frequency > 0)
                {
                    timer.Frequency = frequency;
                }
            }
            UpdateWrapTimers();
        }

        // The time source moves only at the end of a quantum, the clock source
        // is already at the limit of the timer
        private void OnWrapTimerFired(int k)
        {
            Refresh(machine.ClockSource.CurrentValue);
            UpdateWrapTimers();
        }

        private void Refresh(TimeInterval now)
        {
            if (refreshing || now <= lastTime)
            {
                return;
            }
            if (!timeInitialized)
            {
                // TimeInterval.Empty has Ticks 0, the same as the start of
                // the machine, so initialization needs its own flag
                timeInitialized = true;
                lastTime = now;
                return;
            }
            refreshing = true;
            try
            {
                var elapsed = (now - lastTime).Ticks;
                lastTime = now;
                if (frequency == 0 || elapsed <= 0)
                {
                    return;
                }
                UInt128 total = (UInt128)(ulong)elapsed * frequency + remainder;
                var cycles = (ulong)(total / TicksPerSecond);
                remainder = (ulong)(total % TicksPerSecond);
                if (cycles == 0)
                {
                    return;
                }
                AdvanceSlices(cycles);
                UpdateInterrupts();
            }
            finally
            {
                refreshing = false;
            }
            FinishRefresh();
        }

        private void FinishRefresh()
        {
            if (writtenInRefresh)
            {
                writtenInRefresh = false;
                AfterWrite();
                return;
            }
            UpdateWrapTimers();
        }

        private void AdvanceSlices(ulong cycles)
        {
            // Slices that have to move together: the ones with a B input and
            // the ones whose outputs may reach such an input
            var together = 0u;
            var hasInput = false;
            for (var k = 0; k < sliceCount; ++k)
            {
                if (!GetBit(csr, k, 1))
                {
                    continue;
                }
                hasInput |= DivMode(k) != 0;
                if (DivMode(k) != 0 || IsWatched(k))
                {
                    together |= 1u << k;
                }
            }
            var end = cycle + cycles;
            if (hasInput)
            {
                while (cycle < end)
                {
                    var step = end - cycle;
                    for (var k = 0; k < sliceCount; ++k)
                    {
                        if ((together >> k & 1) != 0 && IsClocked(k) && IsWatched(k))
                        {
                            step = Math.Min(step, CyclesOf(k, CountsToEvent(k)));
                        }
                    }
                    cycle += step;
                    for (var k = 0; k < sliceCount; ++k)
                    {
                        if ((together >> k & 1) != 0)
                        {
                            RefreshSlice(k, step);
                        }
                    }
                    // After all slices, edges in the same cycle are not a pulse
                    UpdateBInputs();
                }
            }
            else
            {
                together = 0;
            }
            cycle = end;
            for (var k = 0; k < sliceCount; ++k)
            {
                if ((together >> k & 1) == 0)
                {
                    RefreshSlice(k, cycles);
                }
            }
        }

        // The divider gets a pulse in every cycle
        private bool IsClocked(int k) => GetBit(csr, k, 1) && (DivMode(k) == 0 || (DivMode(k) == 1 && bHigh[k]));

        // System-clock cycles until the divider has given this number of counts, at least one
        private ulong CyclesOf(int k, ulong counts)
        {
            if (retard[k])
            {
                counts++;
            }
            return CyclesOf(counts, Divisor16(k), dividerAccumulator[k]);
        }

        private static ulong CyclesOf(ulong counts, ulong divisor, ulong phase) => Math.Max(1, (counts * divisor + 15 - phase) / 16);

        private void RefreshSlice(int k, ulong cycles)
        {
            if (!GetBit(csr, k, 1))
            {
                // Disabled: the counter stays and the outputs keep their level,
                // A is driven if it was not yet
                DriveOutputs(k, cycle);
                return;
            }
            if (!IsClocked(k))
            {
                // Level mode with a low input, or edges, see UpdateBInputs
                DriveOutputs(k, cycle);
                return;
            }
            Advance(k, cycles, cycle - cycles);
        }

        // Advances by the given number of system-clock cycles, starting at
        // the given cycle, so that edges are reported with their own cycle
        private void Advance(int k, ulong cycles, ulong start)
        {
            var divisor = Divisor16(k);
            var phase = dividerAccumulator[k];
            var total = phase + cycles * 16;
            var counts = total / divisor;
            dividerAccumulator[k] = total % divisor;
            if (counts == 0)
            {
                return;
            }
            ulong done = 0;
            if (retard[k])
            {
                retard[k] = false;
                done = 1;
            }

            var watched = IsWatched(k);
            var rose = new bool[2];
            var fell = new bool[2];
            // A transfer started by a wrap may stop the slice or change its divider
            while (done < counts && GetBit(csr, k, 1) && Divisor16(k) == divisor)
            {
                var period = (PhaseCorrect(k) ? 2UL : 1UL) * (latchedTop[k] + 1UL);
                if (!watched && counts - done >= period && ctr[k] == 0 && (direction[k] || !PhaseCorrect(k))
                    && latchedTop[k] == top[k] && latchedCc[k] == cc[k])
                {
                    // Whole periods, all of them are the same until a transfer
                    // started by a wrap writes to the slice
                    for (var channel = 0; channel < 2; ++channel)
                    {
                        var compare = Compare(k, channel == 1);
                        var toggles = compare > 0 && compare <= latchedTop[k];
                        rose[channel] |= toggles;
                        fell[channel] |= toggles;
                    }
                    writtenInWrap = false;
                    do
                    {
                        done += period;
                        Wrap(k);
                    }
                    while (counts - done >= period && !writtenInWrap);
                    continue;
                }

                var a = RawLevel(k, false);
                var b = RawLevel(k, true);
                done += MoveToEvent(k, counts - done);
                MarkEdge(a, RawLevel(k, false), 0);
                MarkEdge(b, RawLevel(k, true), 1);
                if (watched)
                {
                    // The cycle in which the divider has given this number of counts
                    DriveOutputs(k, start + CyclesOf(done, divisor, phase));
                }
            }
            if (done < counts && GetBit(csr, k, 1))
            {
                // The rest runs with the new divider
                var used = CyclesOf(done, divisor, phase);
                dividerAccumulator[k] = 0;
                Advance(k, cycles - used, start + used);
            }
            if (!watched)
            {
                gpio.LatchEdges(EdgePins(rose), EdgePins(fell));
                DriveOutputs(k, cycle);
            }

            void MarkEdge(bool before, bool after, int channel)
            {
                rose[channel] |= !before && after;
                fell[channel] |= before && !after;
            }

            ulong EdgePins(bool[] edges)
            {
                return (edges[0] ? FunctionBitmask(k, false) : 0) | (edges[1] && DivMode(k) == 0 ? FunctionBitmask(k, true) : 0);
            }
        }

        // Moves by at most the given number of counts, up to the next one that may change an output or wrap
        private ulong MoveToEvent(int k, ulong counts)
        {
            if (IsAtTurn(k))
            {
                StepCounter(k);
                return 1;
            }
            var step = (uint)Math.Min(counts, CountsToEvent(k));
            ctr[k] = PhaseCorrect(k) && !direction[k] ? ctr[k] - step : (ctr[k] + step) % CounterRange;
            return step;
        }

        // The next count is not a plain step up or down
        private bool IsAtTurn(int k) => PhaseCorrect(k) && !direction[k] ? ctr[k] == 0 : ctr[k] == latchedTop[k];

        private ulong CountsToEvent(int k)
        {
            if (IsAtTurn(k))
            {
                return 1;
            }
            var down = PhaseCorrect(k) && !direction[k];
            // Counting up an output changes at its compare level, counting down below it
            uint target = down ? 0u : CounterRange;
            foreach (var level in new[] { Compare(k, false), Compare(k, true), latchedTop[k] })
            {
                if (down)
                {
                    if (level > 0 && level - 1 < ctr[k])
                    {
                        target = Math.Max(target, level - 1);
                    }
                }
                else if (level > ctr[k])
                {
                    target = Math.Min(target, level);
                }
            }
            return down ? ctr[k] - target : target - ctr[k];
        }

        // One count. At a wrap the latched TOP and CC take the written values
        // and INTR is set. The phase-correct mode stays at TOP and at 0 for two
        // counts, the wrap is the second one at 0.
        private void StepCounter(int k)
        {
            if (PhaseCorrect(k) && !direction[k])
            {
                if (ctr[k] > 0)
                {
                    ctr[k]--;
                }
                else
                {
                    direction[k] = true;
                    Latch(k);
                    Wrap(k);
                }
            }
            else if (ctr[k] != latchedTop[k])
            {
                // A counter above TOP counts on up to 0xffff
                ctr[k] = (ctr[k] + 1) % CounterRange;
            }
            else if (PhaseCorrect(k))
            {
                direction[k] = false;
            }
            else
            {
                ctr[k] = 0;
                Latch(k);
                Wrap(k);
            }
        }

        // A wrap: INTR is set and one DREQ pulse is sent per wrap, in
        // order, because a transfer may write the next period's CC or TOP.
        // RpDma counts rising edges.
        private void Wrap(int k)
        {
            SetIntr(k);
            dreq[k].Set(true);
            dreq[k].Set(false);
        }

        // PH_ADV, it works also while the slice is disabled. The outputs take
        // then the level of the count that is left
        private void AdvancePhase(int k)
        {
            if (!GetBit(csr, k, 1))
            {
                if (ctr[k] == 0)
                {
                    latchedCc[k] = cc[k];
                }
                FreezeOutputs(k);
            }
            StepCounter(k);
        }

        private void Latch(int k)
        {
            latchedTop[k] = top[k];
            latchedCc[k] = cc[k];
        }

        private void SetIntr(int k)
        {
            intr |= 1u << k;
            UpdateInterrupts();
        }

        private void UpdateInterrupts()
        {
            for (var g = 0; g < irqLines.Length; ++g)
            {
                irqLines[g].Set(((intr & inte[g]) | intf[g]) != 0);
            }
        }

        // One timer per slice, set to the next wrap, only while the slice
        // counts with its INTE bit set in some IRQ, so that the IRQ is not
        // late by up to a quantum. It may still be late when the B input is
        // driven by another slice, whose edges come at the end of a quantum
        private void UpdateWrapTimers()
        {
            for (var k = 0; k < sliceCount; ++k)
            {
                var timer = wrapTimers[k];
                if (frequency == 0 || !IsClocked(k) || !AnyInte(k))
                {
                    timer.Enabled = false;
                    continue;
                }
                // Up to TOP, also over 0xffff when the counter is above it
                ulong toTop = (latchedTop[k] - ctr[k]) % CounterRange;
                ulong steps = toTop + 1;
                if (PhaseCorrect(k))
                {
                    steps = direction[k] ? toTop + latchedTop[k] + 2 : ctr[k] + 1;
                }
                timer.Value = 0;
                timer.Limit = CyclesOf(k, steps);
                timer.Enabled = true;
            }
        }

        private bool AnyInte(int k)
        {
            for (var g = 0; g < inte.Length; ++g)
            {
                if ((inte[g] >> k & 1) != 0)
                {
                    return true;
                }
            }
            return false;
        }

        // --- Outputs ---

        private bool ChannelLevel(int k, bool isB)
        {
            var level = GetBit(csr, k, 1) ? RawLevel(k, isB) : frozenLevel[k, isB ? 1 : 0];
            return level ^ GetBit(csr, k, isB ? 8u : 4u);
        }

        // Before the inversion
        private bool RawLevel(int k, bool isB) => ctr[k] < Compare(k, isB);

        private uint Compare(int k, bool isB) => isB ? latchedCc[k] >> 16 : latchedCc[k] & 0xffff;

        private RpGpioFunction ChannelFunction(int k, bool isB)
        {
            // PWM0_A is the first of the PWM functions, A and B alternate
            return (RpGpioFunction)((int)RpGpioFunction.PWM0_A + 2 * k + (isB ? 1 : 0));
        }

        private ulong FunctionBitmask(int k, bool isB)
        {
            return gpio.GetFunctionBitmask(ChannelFunction(k, isB));
        }

        private bool IsWatched(int k) => Driven != null || AnyPinWatched(k, false) || AnyPinWatched(k, true);

        private bool AnyPinWatched(int k, bool isB)
        {
            for (var pins = FunctionBitmask(k, isB); pins != 0; pins &= pins - 1)
            {
                var pin = System.Numerics.BitOperations.TrailingZeroCount(pins);
                if (pin < gpio.NumberOfPins && gpio.IsPinWatched(pin))
                {
                    return true;
                }
            }
            return false;
        }

        // Drives every pin of a channel whose level changed since the last
        // drive, or that was not driven yet. B is driven only in
        // free-running mode, where it is an output.
        private void DriveOutputs(int k, ulong cycle)
        {
            DriveChannel(k, false, cycle);
            if (DivMode(k) == 0)
            {
                DriveChannel(k, true, cycle);
            }
        }

        private void DriveChannel(int k, bool isB, ulong cycle)
        {
            var channel = isB ? 1 : 0;
            var level = ChannelLevel(k, isB);
            if (driven[k, channel] && drivenLevel[k, channel] == level)
            {
                return;
            }
            driven[k, channel] = true;
            drivenLevel[k, channel] = level;
            for (var pins = FunctionBitmask(k, isB); pins != 0; pins &= pins - 1)
            {
                var pin = System.Numerics.BitOperations.TrailingZeroCount(pins);
                if (pin < gpio.NumberOfPins)
                {
                    gpio.DrivePin(pin, level, true, ChannelFunction(k, isB));
                    Driven?.Invoke(pin, level, cycle);
                }
            }
        }

        private void OnFunctionChange(int pin, RpGpioFunction function)
        {
            var index = (int)function - (int)RpGpioFunction.PWM0_A;
            Refresh(Now());
            if (index < 0 || index >= 2 * sliceCount)
            {
                // The pin left a PWM channel: take the B inputs as they are
                SampleBInputs();
                UpdateWrapTimers();
                return;
            }
            var k = index / 2;
            var isB = (index & 1) != 0;
            if (isB && DivMode(k) != 0)
            {
                // A B pin of an input slice is not driven; take its level
                bHigh[k] = BInputLevel(k);
                UpdateWrapTimers();
                return;
            }
            var level = ChannelLevel(k, isB);
            var channel = isB ? 1 : 0;
            driven[k, channel] = true;
            drivenLevel[k, channel] = level;
            gpio.DrivePin(pin, level, true, function);
            Driven?.Invoke(pin, level, cycle);
        }

        // The OR of the pins selected for the B channel of a slice
        private bool BInputLevel(int k)
        {
            return ((ulong)gpio.GetGpioStateBitmap() & FunctionBitmask(k, true)) != 0;
        }

        // Levels are about to change: advance every slice with the old B
        // level, before any pin moves
        private void OnLevelsChanging()
        {
            Refresh(Now());
        }

        private void OnLevelChanged(int pin, bool level)
        {
            // Inside a refresh all slices have to reach this cycle first
            if (refreshing || pin >= gpio.NumberOfPins || !IsBInput(pin))
            {
                return;
            }
            refreshing = true;
            try
            {
                UpdateBInputs();
            }
            finally
            {
                refreshing = false;
            }
            FinishRefresh();
        }

        private bool IsBInput(int pin)
        {
            for (var k = 0; k < sliceCount; ++k)
            {
                if (DivMode(k) != 0 && (FunctionBitmask(k, true) >> pin & 1UL) != 0)
                {
                    return true;
                }
            }
            return false;
        }

        // Takes the levels of the B inputs, an edge gives the divider one
        // pulse. It may change an output that is the input of another slice,
        // a chain can't be longer than the number of slices
        private void UpdateBInputs()
        {
            var changed = true;
            for (var pass = 0; changed && pass < sliceCount; ++pass)
            {
                changed = false;
                for (var k = 0; k < sliceCount; ++k)
                {
                    if (DivMode(k) == 0 || BInputLevel(k) == bHigh[k])
                    {
                        continue;
                    }
                    bHigh[k] = !bHigh[k];
                    changed = true;
                    if (GetBit(csr, k, 1) && DivMode(k) == (bHigh[k] ? 2 : 3))
                    {
                        Advance(k, 1, cycle - 1);
                    }
                }
            }
        }

        private int DivMode(int k) => (int)((csr[k] >> 4) & 3);

        private bool PhaseCorrect(int k) => GetBit(csr, k, 2);

        // The divider in sixteenths: DIV_INT = 0 divides by 256
        private ulong Divisor16(int k)
        {
            var intPart = (div[k] >> 4) & 0xff;
            return (ulong)((intPart == 0 ? 256 : (int)intPart) * 16 + (div[k] & 0xf));
        }

        private static bool GetBit(uint[] values, int index, uint mask)
        {
            return (values[index] & mask) != 0;
        }

        private static void SetBit(uint[] values, int index, uint mask, bool value)
        {
            values[index] = value ? values[index] | mask : values[index] & ~mask;
        }

        private const uint CounterRange = 0x10000;
        private const ulong TicksPerSecond = 1000000000; // of TimeInterval

        protected readonly int sliceCount;
        protected readonly uint sliceMask;
        protected readonly GPIO[] irqLines;
        private readonly GPIO[] dreq;
        private readonly RpGpioBase gpio;
        private readonly IRPClocks clocks;
        private readonly long enOffset;
        private readonly long intrOffset;
        private readonly uint[] csr;
        private readonly uint[] div;
        private readonly uint[] ctr;
        private readonly uint[] cc;
        private readonly uint[] top;
        private readonly uint[] latchedTop;
        private readonly uint[] latchedCc;
        private readonly bool[] direction;
        private readonly ulong[] dividerAccumulator;
        private readonly bool[,] drivenLevel;
        private readonly bool[,] driven;
        private readonly bool[,] frozenLevel;
        private readonly bool[] retard;
        private readonly bool[] bHigh;
        private bool writtenInRefresh;
        private bool writtenInWrap;
        private uint intr;
        private readonly uint[] inte;
        private readonly uint[] intf;
        private readonly LimitTimer[] wrapTimers;
        private ulong frequency;
        private ulong cycle;
        private ulong remainder;
        private TimeInterval lastTime;
        private bool timeInitialized;
        private TimeSourceBase timeSource;
        private bool refreshing;
    }
}
