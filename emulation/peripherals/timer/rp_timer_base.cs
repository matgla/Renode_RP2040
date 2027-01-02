/**
 * rp_timer_base.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Linq;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Timers
{
    // The timer and its four alarms are shared by RP2040 and RP2350. The
    // concrete classes only provide the tick source and the interrupt-register
    // offset. With no tick source the counter keeps the old 1 MHz behaviour,
    // which also makes the register tests independent of the rest of the board.
    public abstract class RpTimerBase : RP2040PeripheralBase, IKnownSize
    {
        private const uint AlarmMask = 0xf;
        private const ulong DefaultFrequency = 1000000;
        private const uint DebugPauseMask = 0x7;
        private const ulong DebugPollFrequency = 10000;

        private enum Registers
        {
            TIMEHW = 0x00,
            TIMELW = 0x04,
            TIMEHR = 0x08,
            TIMELR = 0x0c,
            ALARM0 = 0x10,
            ALARM1 = 0x14,
            ALARM2 = 0x18,
            ALARM3 = 0x1c,
            ARMED = 0x20,
            TIMERAWH = 0x24,
            TIMERAWL = 0x28,
            DBGPAUSE = 0x2c,
            PAUSE = 0x30,
        }

        private enum InterruptRegisters
        {
            INTR = 0x0,
            INTE = 0x4,
            INTF = 0x8,
            INTS = 0xc,
        }

        private class Alarm
        {
            public Alarm(RpTimerBase timer, IMachine machine, int id)
            {
                Clock = new LimitTimer(machine.ClockSource, DefaultFrequency, timer, "AlarmTimer" + id,
                    direction: Direction.Ascending, enabled: false, workMode: WorkMode.OneShot,
                    eventEnabled: true, autoUpdate: true)
                {
                    Value = 0
                };
            }

            public uint Target { get; set; }
            public bool Armed { get; set; }
            public bool RawInterrupt { get; set; }
            public bool IrqEnabled { get; set; }
            public bool Forced { get; set; }
            public LimitTimer Clock { get; private set; }

            public void Reset()
            {
                Target = 0;
                Armed = false;
                RawInterrupt = false;
                IrqEnabled = false;
                Forced = false;
                Clock.Enabled = false;
                Clock.Value = 0;
                Clock.Limit = 0;
            }
        }

        protected RpTimerBase(Machine machine, ulong address, long interruptRegistersOffset,
            Func<ulong> tickSource, Action<Action<ulong>> subscribeToTickChanges) : base(machine, address)
        {
            this.interruptRegistersOffset = interruptRegistersOffset;
            clockSource = machine.ClockSource;
            this.tickSource = tickSource ?? (() => DefaultFrequency);
            this.subscribeToTickChanges = subscribeToTickChanges ?? (_ => { });

            IRQs = new GPIO[4];
            alarms = new Alarm[4];
            for (var i = 0; i < alarms.Length; ++i)
            {
                IRQs[i] = new GPIO();
                alarms[i] = new Alarm(this, machine, i);
                var id = i;
                alarms[i].Clock.LimitReached += () => OnAlarmFired(id);
            }

            clock = new LimitTimer(machine.ClockSource, DefaultFrequency, this, "SystemClock",
                limit: ulong.MaxValue, direction: Direction.Ascending, eventEnabled: false,
                enabled: true, workMode: WorkMode.Periodic);
            debugTimer = new LimitTimer(machine.ClockSource, DebugPollFrequency, this, "TimerDebug",
                direction: Direction.Descending, enabled: false, workMode: WorkMode.OneShot,
                eventEnabled: true, autoUpdate: true);
            debugTimer.LimitReached += DebugPoll;
            DefineRegisters();
            Reset();
            this.subscribeToTickChanges(UpdateTickFrequency);
        }

        public override void Reset()
        {
            base.Reset();
            Locked(() =>
            {
                timeLowLatch = 0;
                timeHighLatch = 0;
                paused = false;
                debugPause = DebugPauseMask;
                debugPaused = false;
                debugTimer.Enabled = false;
                clock.Value = 0;
                foreach (var alarm in alarms)
                {
                    alarm.Reset();
                }
            });
            // GPIO callbacks can re-enter the timer, so do them outside state.
            for (var i = 0; i < IRQs.Length; ++i)
            {
                IRQs[i].Unset();
            }
            HookCpus();
            // The tick generator belongs to another block and may still run.
            UpdateTickFrequency(tickSource());
        }

        // ARMED and INTR are write-one-to-clear: the XOR and CLEAR aliases clear
        // the named bits, the SET alias of INTR clears nothing. The SET alias of
        // ARMED differs, see WriteDoubleWordSet. Measured on RP2350
        // (tests/hardware/timer_questions Q1, Q3), RP2040 is assumed the same.
        protected override uint WriteOneToClearMask(long offset)
        {
            if (offset == (long)Registers.ARMED || offset == interruptRegistersOffset + (long)InterruptRegisters.INTR)
            {
                return AlarmMask;
            }
            return 0;
        }

        public override uint ReadDoubleWord(long offset)
        {
            return Locked(() => base.ReadDoubleWord(offset));
        }

        public override void WriteDoubleWord(long offset, uint value)
        {
            Locked(() => base.WriteDoubleWord(offset, value));
            UpdateInterrupts();
        }

        public override void WriteDoubleWordXor(long offset, uint value)
        {
            Locked(() => base.WriteDoubleWordXor(offset, value));
            UpdateInterrupts();
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            Locked(() =>
            {
                if (offset == (long)Registers.ARMED)
                {
                    // Measured on RP2350 (timer_questions Q1): the SET alias of
                    // ARMED disarms the named alarms like a plain write, unlike
                    // the SET alias of INTR, which clears nothing.
                    base.WriteDoubleWord(offset, value);
                }
                else
                {
                    base.WriteDoubleWordSet(offset, value);
                }
            });
            UpdateInterrupts();
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            Locked(() => base.WriteDoubleWordClear(offset, value));
            UpdateInterrupts();
        }

        public override void WriteByte(long offset, byte value)
        {
            Locked(() => base.WriteByte(offset, value));
            UpdateInterrupts();
        }

        public override void WriteWord(long offset, ushort value)
        {
            Locked(() => base.WriteWord(offset, value));
            UpdateInterrupts();
        }

        // The clock source calls LimitReached with its own lock held, and every
        // access to a LimitTimer takes that lock. Take it first everywhere, then
        // state, so a core and the time thread never wait for each other.
        private void Locked(Action action)
        {
            clockSource.ExecuteInLock(() =>
            {
                lock (state)
                {
                    action();
                }
            });
        }

        private T Locked<T>(Func<T> function)
        {
            var result = default(T);
            Locked(() => { result = function(); });
            return result;
        }

        private void DefineRegisters()
        {
            // TIMELW is only a latch. Writing TIMEHW copies both halves to the
            // counter, as specified by the timer register descriptions [DS].
            Registers.TIMELW.Define(this)
                .WithValueField(0, 32, FieldMode.Write,
                    writeCallback: (_, value) =>
                    {
                        lock (state)
                        {
                            timeLowLatch = (uint)value;
                        }
                    }, name: "TIMELW");
            Registers.TIMEHW.Define(this)
                .WithValueField(0, 32, FieldMode.Write,
                    writeCallback: (_, value) => SetCounter((uint)value), name: "TIMEHW");

            // Reading TIMELR latches the high half, TIMEHR returns the latch and never
            // the live value. One latch is shared by both cores [DS]. Measured on RP2350
            // (tests/hardware/id_questions Q6), RP2040 is assumed the same.
            Registers.TIMEHR.Define(this)
                .WithValueField(0, 32, FieldMode.Read,
                    valueProviderCallback: _ => timeHighLatch, name: "TIMEHR");
            Registers.TIMELR.Define(this)
                .WithValueField(0, 32, FieldMode.Read,
                    valueProviderCallback: _ =>
                    {
                        var time = clock.Value;
                        timeHighLatch = (uint)(time >> 32);
                        return (uint)time;
                    }, name: "TIMELR");

            // Bit 1 is DBG0, bit 2 DBG1. Bit 0 has no function, but it is stored (Q7)
            Registers.DBGPAUSE.Define(this)
                .WithValueField(0, 3, valueProviderCallback: _ => debugPause,
                    writeCallback: (_, value) =>
                    {
                        debugPause = (uint)value;
                        UpdateDebugPause();
                    }, name: "DBGPAUSE")
                .WithReservedBits(3, 29);
            Registers.PAUSE.Define(this)
                .WithFlag(0, valueProviderCallback: _ => paused,
                    writeCallback: (_, value) =>
                    {
                        paused = value;
                        UpdateCounters();
                    }, name: "PAUSE")
                .WithReservedBits(1, 31);

            Registers.TIMERAWH.Define(this)
                .WithValueField(0, 32, FieldMode.Read,
                    valueProviderCallback: _ => (uint)(clock.Value >> 32), name: "TIMERAWH");
            Registers.TIMERAWL.Define(this)
                .WithValueField(0, 32, FieldMode.Read,
                    valueProviderCallback: _ => (uint)clock.Value, name: "TIMERAWL");

            DefineInterruptRegister(InterruptRegisters.INTR)
                .WithValueField(0, 4, FieldMode.Write | FieldMode.Read,
                    valueProviderCallback: _ => RawInterruptMask(),
                    writeCallback: (_, value) => ClearRawInterrupts((uint)value), name: "INTR")
                .WithReservedBits(4, 28);
            DefineInterruptRegister(InterruptRegisters.INTE)
                .WithValueField(0, 4, FieldMode.Write | FieldMode.Read,
                    valueProviderCallback: _ => EnabledMask(),
                    writeCallback: (_, value) => SetEnabled((uint)value), name: "INTE")
                .WithReservedBits(4, 28);
            DefineInterruptRegister(InterruptRegisters.INTF)
                .WithValueField(0, 4, FieldMode.Write | FieldMode.Read,
                    valueProviderCallback: _ => ForcedMask(),
                    writeCallback: (_, value) => SetForced((uint)value), name: "INTF")
                .WithReservedBits(4, 28);
            DefineInterruptRegister(InterruptRegisters.INTS)
                .WithValueField(0, 4, FieldMode.Read,
                    valueProviderCallback: _ => InterruptStatus(), name: "INTS")
                .WithReservedBits(4, 28);

            Registers.ARMED.Define(this)
                .WithValueField(0, 4, FieldMode.Write | FieldMode.Read,
                    valueProviderCallback: _ => ArmedMask(),
                    writeCallback: (_, value) => Disarm((uint)value), name: "ARMED")
                .WithReservedBits(4, 28);

            for (var i = 0; i < alarms.Length; ++i)
            {
                var id = i;
                RegistersCollection.DefineRegister((long)Registers.ALARM0 + id * 4)
                    .WithValueField(0, 32, FieldMode.Write | FieldMode.Read,
                        valueProviderCallback: _ => alarms[id].Target,
                        writeCallback: (_, value) => SetAlarm(id, (uint)value), name: "ALARM" + id);
            }
        }

        private DoubleWordRegister DefineInterruptRegister(InterruptRegisters register)
        {
            return RegistersCollection.DefineRegister(interruptRegistersOffset + (long)register);
        }

        private void SetAlarm(int id, uint target)
        {
            lock (state)
            {
                var alarm = alarms[id];
                alarm.Target = target;
                alarm.Armed = true;

                // The hardware compares only the low 32 bits. An unsigned
                // difference also makes a target in the past wait for the next
                // low-word wrap instead of firing immediately.
                var delta = unchecked(target - (uint)clock.Value);
                alarm.Clock.Value = 0;
                alarm.Clock.Limit = delta;
                if (delta == 0)
                {
                    // Equality at the write is the documented default for Q4;
                    // the exact border remains a hardware question.
                    FireAlarm(id);
                }
                else if (counterFrequency != 0)
                {
                    alarm.Clock.Frequency = counterFrequency;
                    alarm.Clock.Enabled = true;
                }
                else
                {
                    alarm.Clock.Enabled = false;
                }
            }
        }

        private void SetCounter(uint high)
        {
            lock (state)
            {
                if (TimeIsLocked)
                {
                    this.Log(LogLevel.Warning, "TIMEHW is ignored, LOCKED is set");
                    return;
                }
                clock.Value = ((ulong)high << 32) | timeLowLatch;
                // Keep armed alarms meaningful if software changes the counter
                // directly, as the wrap tests do.
                for (var i = 0; i < alarms.Length; ++i)
                {
                    var alarm = alarms[i];
                    if (!alarm.Armed)
                    {
                        continue;
                    }
                    var delta = unchecked(alarm.Target - (uint)clock.Value);
                    alarm.Clock.Value = 0;
                    alarm.Clock.Limit = delta;
                    if (delta == 0)
                    {
                        FireAlarm(i);
                    }
                    else if (counterFrequency != 0)
                    {
                        alarm.Clock.Frequency = counterFrequency;
                        alarm.Clock.Enabled = true;
                    }
                    else
                    {
                        alarm.Clock.Enabled = false;
                    }
                }
            }
        }

        private void Disarm(uint value)
        {
            lock (state)
            {
                for (var i = 0; i < alarms.Length; ++i)
                {
                    if ((value & (1u << i)) == 0)
                    {
                        continue;
                    }
                    alarms[i].Armed = false;
                    alarms[i].Clock.Enabled = false;
                }
            }
        }

        private void ClearRawInterrupts(uint value)
        {
            lock (state)
            {
                for (var i = 0; i < alarms.Length; ++i)
                {
                    if ((value & (1u << i)) != 0)
                    {
                        alarms[i].RawInterrupt = false;
                    }
                }
            }
        }

        private void SetEnabled(uint value)
        {
            lock (state)
            {
                for (var i = 0; i < alarms.Length; ++i)
                {
                    alarms[i].IrqEnabled = (value & (1u << i)) != 0;
                }
            }
        }

        private void SetForced(uint value)
        {
            lock (state)
            {
                for (var i = 0; i < alarms.Length; ++i)
                {
                    alarms[i].Forced = (value & (1u << i)) != 0;
                }
            }
        }

        private void OnAlarmFired(int id)
        {
            Locked(() => FireAlarm(id));
            // Do not raise or lower an IRQ while holding the state lock.
            UpdateInterrupts();
        }

        // Must be called with state held. A stale event after cancellation is
        // ignored; a newly armed alarm has its own LimitTimer value and limit.
        private void FireAlarm(int id)
        {
            var alarm = alarms[id];
            if (!alarm.Armed)
            {
                return;
            }
            alarm.Armed = false;
            alarm.RawInterrupt = true;
            alarm.Clock.Enabled = false;
        }

        private void UpdateTickFrequency(ulong frequency)
        {
            Locked(() =>
            {
                tickFrequency = frequency;
                UpdateCounters();
            });
        }

        // The frequency that the counter counts while it is not paused
        protected virtual ulong SelectFrequency(ulong tick)
        {
            return tick;
        }

        // LOCKED of RP2350
        protected virtual bool TimeIsLocked => false;

        // Counter and alarms stop and run together, so an armed alarm keeps the
        // rest of its time over a pause and over a stopped tick.
        protected void UpdateCounters()
        {
            Locked(() =>
            {
                counterFrequency = paused || debugPaused ? 0 : SelectFrequency(tickFrequency);
                if (counterFrequency == 0)
                {
                    clock.Enabled = false;
                    foreach (var alarm in alarms)
                    {
                        alarm.Clock.Enabled = false;
                    }
                    return;
                }
                clock.Frequency = counterFrequency;
                clock.Enabled = true;
                foreach (var alarm in alarms)
                {
                    if (alarm.Armed)
                    {
                        alarm.Clock.Frequency = counterFrequency;
                        alarm.Clock.Enabled = true;
                    }
                    else
                    {
                        alarm.Clock.Enabled = false;
                    }
                }
            });
        }

        // CPUs are created before or after the timer, so they are looked for at every reset
        private void HookCpus()
        {
            if (cpusHooked)
            {
                return;
            }
            foreach (var cpu in machine.SystemBus.GetCPUs().OfType<ICpuSupportingGdb>())
            {
                cpu.Halted += OnCpuHalted;
                cpusHooked = true;
            }
        }

        // Called from the thread of the CPU or of the debugger
        private void OnCpuHalted(HaltArguments _)
        {
            machine.LocalTimeSource.ExecuteInNearestSyncedState(__ => UpdateDebugPause());
        }

        private void UpdateDebugPause()
        {
            var active = RpWatchdogBase.IsCoreStoppedByDebugger(machine, (debugPause & 2) != 0, (debugPause & 4) != 0);
            Locked(() =>
            {
                debugPaused = active;
                UpdateCounters();
                // There is no event when a core runs on, so it is checked as in the watchdog
                debugTimer.Value = 1;
                debugTimer.Enabled = active;
            });
        }

        private void DebugPoll()
        {
            UpdateDebugPause();
        }

        private uint ArmedMask()
        {
            lock (state)
            {
                uint mask = 0;
                for (var i = 0; i < alarms.Length; ++i)
                {
                    if (alarms[i].Armed)
                    {
                        mask |= 1u << i;
                    }
                }
                return mask;
            }
        }

        private uint RawInterruptMask()
        {
            lock (state)
            {
                uint mask = 0;
                for (var i = 0; i < alarms.Length; ++i)
                {
                    if (alarms[i].RawInterrupt)
                    {
                        mask |= 1u << i;
                    }
                }
                return mask;
            }
        }

        private uint EnabledMask()
        {
            lock (state)
            {
                uint mask = 0;
                for (var i = 0; i < alarms.Length; ++i)
                {
                    if (alarms[i].IrqEnabled)
                    {
                        mask |= 1u << i;
                    }
                }
                return mask;
            }
        }

        private uint ForcedMask()
        {
            lock (state)
            {
                uint mask = 0;
                for (var i = 0; i < alarms.Length; ++i)
                {
                    if (alarms[i].Forced)
                    {
                        mask |= 1u << i;
                    }
                }
                return mask;
            }
        }

        private uint InterruptStatus()
        {
            lock (state)
            {
                uint status = 0;
                for (var i = 0; i < alarms.Length; ++i)
                {
                    var alarm = alarms[i];
                    if ((alarm.RawInterrupt && alarm.IrqEnabled) || alarm.Forced)
                    {
                        status |= 1u << i;
                    }
                }
                return status;
            }
        }

        private void UpdateInterrupts()
        {
            var status = Locked(() => InterruptStatus());
            for (var i = 0; i < IRQs.Length; ++i)
            {
                IRQs[i].Set((status & (1u << i)) != 0);
            }
        }

        public GPIO[] IRQs { get; private set; }
        public GPIO IRQ0 => IRQs[0];
        public GPIO IRQ1 => IRQs[1];
        public GPIO IRQ2 => IRQs[2];
        public GPIO IRQ3 => IRQs[3];

        private readonly Alarm[] alarms;
        private readonly long interruptRegistersOffset;
        private readonly Func<ulong> tickSource;
        private readonly Action<Action<ulong>> subscribeToTickChanges;
        private readonly object state = new object();
        private readonly IClockSource clockSource;
        private LimitTimer clock;
        private ulong tickFrequency = DefaultFrequency;
        private ulong counterFrequency = DefaultFrequency;
        private uint timeLowLatch;
        private uint timeHighLatch;
        private bool paused;
        private uint debugPause;
        private bool debugPaused;
        private bool cpusHooked;
        private readonly LimitTimer debugTimer;
    }
}
