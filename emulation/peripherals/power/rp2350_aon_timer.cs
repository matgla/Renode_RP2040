/**
 * rp2350_aon_timer.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Timers;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Always-on timer of RP2350 (datasheet 12.10), a part of RP2350Powman, which owns its registers and its lock.
    // Measured with tests/hardware/aon_questions:
    // - the divider of the tick runs freely: RUN and CLEAR change the counter, not the phase of the next tick
    // - RUN loads SET_TIME only when it changes from 0 to 1, a load wins over CLEAR of the same write
    // - after a reset of POWMAN there is no source until the first RUN, then a stopped timer changes it, too
    // - the alarm is a level: while it is enabled and the time is not before ALARM_TIME the flag can not be cleared
    //
    // The counter is calculated from the cycles of the source, so reads are exact. A LimitTimer only finds the alarm.
    public class RP2350AonTimer
    {
        public RP2350AonTimer(IMachine machine, IPeripheral owner, Func<ulong> referenceClock, Action alarmClockExpired)
        {
            this.referenceClock = referenceClock;
            sourceClock = new LimitTimer(machine.ClockSource, 1, owner, "AON_SOURCE", limit: ulong.MaxValue,
                direction: Direction.Ascending, enabled: false, workMode: WorkMode.Periodic, eventEnabled: false);
            alarmClock = new LimitTimer(machine.ClockSource, 1, owner, "AON_ALARM", limit: ulong.MaxValue,
                direction: Direction.Ascending, enabled: false, workMode: WorkMode.OneShot, eventEnabled: true);
            alarmClock.LimitReached += alarmClockExpired;
        }

        // Everything but the frequencies, which come from outside of POWMAN
        public void Reset()
        {
            sourceClock.Enabled = false;
            alarmClock.Enabled = false;
            source = Source.Lposc;
            started = false;
            running = false;
            alarmEnabled = false;
            Alarm = false;
            counter = 0;
            fraction = 0;
            frequency = 0;
            divider = 0;
            origin = sourceClock.Value;
        }

        // Write of the TIMER register
        public void Control(uint value)
        {
            Synchronize();
            if ((value & ClearBit) != 0)
            {
                counter = 0;
            }
            var run = (value & RunBit) != 0;
            if (run && !running)
            {
                counter = SetTime;
                started = true;
            }
            running = run;

            if ((value & UseLposcBit) != 0)
            {
                source = Source.Lposc;
            }
            if ((value & UseXoscBit) != 0)
            {
                source = Source.Xosc;
            }
            if ((value & UseGpio1KhzBit) != 0)
            {
                source = Source.Gpio;
            }

            alarmEnabled = (value & AlarmEnableBit) != 0;
            if ((value & AlarmBit) != 0)
            {
                Alarm = false;
            }
            Update();
        }

        // Has to be called after every change of the properties and frequencies. A new source or divider takes over in
        // the middle of a tick, the part that has passed is kept
        public void Update()
        {
            Synchronize();
            var newFrequency = started ? SourceFrequency : 0;
            var newDivider = SourceDivider;
            if (newDivider == 0)
            {
                newFrequency = 0;
            }
            if (newDivider != divider)
            {
                fraction = divider == 0 ? 0 : (ulong)((UInt128)fraction * newDivider / divider);
                divider = newDivider;
            }
            if (newFrequency != frequency)
            {
                frequency = newFrequency;
                sourceClock.Enabled = false;
                if (frequency != 0)
                {
                    sourceClock.Frequency = frequency;
                    sourceClock.Enabled = true;
                }
            }
            UpdateAlarm();
        }

        // Sets the flag when the time has come, otherwise waits for it
        public void UpdateAlarm()
        {
            alarmClock.Enabled = false;
            if (!alarmEnabled || Alarm)
            {
                return;
            }
            Synchronize();
            if (counter >= AlarmTime)
            {
                Alarm = true;
                return;
            }
            if (!running || frequency == 0)
            {
                return;
            }
            var cycles = ((UInt128)(AlarmTime - counter) * divider - fraction + 0xffff) >> 16;
            alarmClock.Frequency = frequency;
            alarmClock.Value = 0;
            alarmClock.Limit = (ulong)UInt128.Max(1, UInt128.Min(cycles, LongestWait));
            alarmClock.Enabled = true;
        }

        public ulong Time
        {
            get
            {
                Synchronize();
                return counter;
            }
        }

        // ALARM and the USING_* bits of TIMER
        public uint Status
        {
            get
            {
                var status = Alarm ? AlarmBit : 0;
                if (!started)
                {
                    return status;
                }
                switch (source)
                {
                    case Source.Xosc: return status | UsingXoscBit;
                    case Source.Gpio: return status | UsingGpio1KhzBit;
                    default: return status | UsingLposcBit;
                }
            }
        }

        public bool Started => started;
        public bool Alarm { get; private set; }

        public ulong SetTime { get; set; }
        public ulong AlarmTime { get; set; }
        // 16 fractional bits
        public ulong LposcDivider { get; set; }
        public ulong XoscDivider { get; set; }
        // EXT_TIME_REF.DRIVE_LPCK, the pin replaces LPOSC
        public bool ExternalLowPowerClock { get; set; }
        public ulong LposcFrequency { get; set; } = 32768;
        public ulong ExternalFrequency { get; set; }

        // Moves the ticks that have passed to the counter
        private void Synchronize()
        {
            var now = sourceClock.Value;
            var cycles = unchecked(now - origin);
            origin = now;
            if (divider == 0 || cycles == 0)
            {
                return;
            }
            var passed = ((UInt128)cycles << 16) + fraction;
            fraction = (ulong)(passed % divider);
            if (running)
            {
                counter = unchecked(counter + (ulong)(passed / divider));
            }
        }

        private ulong SourceFrequency
        {
            get
            {
                switch (source)
                {
                    case Source.Xosc: return referenceClock();
                    case Source.Gpio: return ExternalFrequency;
                    default: return ExternalLowPowerClock ? ExternalFrequency : LposcFrequency;
                }
            }
        }

        private ulong SourceDivider
        {
            get
            {
                switch (source)
                {
                    case Source.Xosc: return XoscDivider;
                    case Source.Gpio: return 1ul << 16;
                    default: return LposcDivider;
                }
            }
        }

        private enum Source
        {
            Lposc,
            Xosc,
            Gpio,
        }

        public const uint RunBit = 1u << 1;
        public const uint ClearBit = 1u << 2;
        public const uint AlarmEnableBit = 1u << 4;
        public const uint AlarmBit = 1u << 6;
        public const uint UseLposcBit = 1u << 8;
        public const uint UseXoscBit = 1u << 9;
        public const uint UseGpio1KhzBit = 1u << 10;
        public const uint UseGpio1HzBit = 1u << 13;
        public const uint UsingXoscBit = 1u << 16;
        public const uint UsingLposcBit = 1u << 17;
        public const uint UsingGpio1KhzBit = 1u << 18;
        public const uint UsingGpio1HzBit = 1u << 19;

        // The alarm is checked again when it ends
        private const ulong LongestWait = 1ul << 60;

        private readonly Func<ulong> referenceClock;
        private readonly LimitTimer sourceClock;
        private readonly LimitTimer alarmClock;
        private Source source;
        private bool started;
        private bool running;
        private bool alarmEnabled;
        private ulong counter;
        private ulong origin;
        // Part of a tick that has passed, in 1/65536 of a cycle
        private ulong fraction;
        private ulong divider;
        private ulong frequency;
    }
}
