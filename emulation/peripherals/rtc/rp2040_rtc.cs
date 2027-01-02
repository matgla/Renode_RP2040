/**
 * rp2040_rtc.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Exceptions;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Timers
{
    // Real-time clock of RP2040 (datasheet 4.8), RP2350 has none. Nothing here is measured: the rules come from the
    // datasheet and the SDK. Assumed, because both are silent:
    // - the first second is a whole one: the divider starts when RTC_ACTIVE is set, LOAD does not restart it
    // - the alarm is compared when the time changes and not when it is enabled. The handler of the SDK enables a
    //   repeating alarm again in the second that has matched, and it does not come twice
    // - an alarm without any enabled field matches every second
    //
    // The time starts from zeros and never comes from the host.
    public class RP2040Rtc : RP2040PeripheralBase
    {
        public RP2040Rtc(Machine machine, ulong address, RP2040Clocks clocks) : base(machine, address)
        {
            this.clocks = clocks;
            clockSource = machine.ClockSource;
            IRQ = new GPIO();
            second = CreateTimer(machine, "RTC_SECOND", WorkMode.Periodic, 1, OnSecond);
            controlDelay = new Delay { Timer = CreateTimer(machine, "RTC_CTRL_DELAY", WorkMode.OneShot, SynchronizationPeriods, OnControlArrived) };
            matchDelay = new Delay { Timer = CreateTimer(machine, "RTC_MATCH_DELAY", WorkMode.OneShot, SynchronizationPeriods, OnMatchArrived) };
            DefineRegisters();
            Reset();
            clocks.OnRtcChange(_ => Change(UpdateFrequency));
        }

        public override void Reset()
        {
            Change(() =>
            {
                base.Reset();
                active = false;
                loadPending = false;
                matchActive = false;
                matched = false;
                time = default(DateAndTime);
                latchedDate = 0;
                controlDelay.Pending = false;
                matchDelay.Pending = false;
                UpdateFrequency();
            });
        }

        public GPIO IRQ { get; }

        // For scripts, works at once and also while the clock is stopped. Sunday is 0
        public void SetDateTime(uint year, uint month, uint day, uint dayOfWeek, uint hour, uint minute, uint second)
        {
            if (year > 4095 || month < 1 || month > 12 || day < 1 || day > DaysInMonth(year, month, false) || dayOfWeek > 6
                || hour > 23 || minute > 59 || second > 59)
            {
                throw new RecoverableException("Not a valid date and time, expected: year month day dayOfWeek hour minute second");
            }
            Change(() =>
            {
                time = new DateAndTime { Year = year, Month = month, Day = day, DayOfWeek = dayOfWeek, Hour = hour, Minute = minute, Second = second };
                UpdateMatch();
            });
        }

        public string GetDateTime()
        {
            var now = default(DateAndTime);
            Locked(() => now = time);
            return $"{now.Year:D4}-{now.Month:D2}-{now.Day:D2} {now.Hour:D2}:{now.Minute:D2}:{now.Second:D2}";
        }

        public override uint ReadDoubleWord(long offset)
        {
            var value = 0u;
            Locked(() => value = base.ReadDoubleWord(offset));
            return value;
        }

        public override void WriteDoubleWord(long offset, uint value)
        {
            Change(() => base.WriteDoubleWord(offset, value));
        }

        public override void WriteDoubleWordXor(long offset, uint value)
        {
            Change(() => base.WriteDoubleWordXor(offset, value));
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            Change(() => base.WriteDoubleWordSet(offset, value));
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            Change(() => base.WriteDoubleWordClear(offset, value));
        }

        private LimitTimer CreateTimer(Machine machine, string name, WorkMode mode, ulong limit, Action action)
        {
            var timer = new LimitTimer(machine.ClockSource, 1, this, name, limit: limit, direction: Direction.Ascending,
                enabled: false, workMode: mode, eventEnabled: true);
            timer.LimitReached += () => Change(action);
            return timer;
        }

        private void DefineRegisters()
        {
            Registers.CLKDIV_M1.Define(this)
                .WithValueField(0, 16, out clkdivM1, name: "CLKDIV_M1")
                .WithReservedBits(16, 16);

            Registers.SETUP_0.Define(this)
                .WithValueField(0, 5, out setupDay, name: "DAY")
                .WithReservedBits(5, 3)
                .WithValueField(8, 4, out setupMonth, name: "MONTH")
                .WithValueField(12, 12, out setupYear, name: "YEAR")
                .WithReservedBits(24, 8);

            Registers.SETUP_1.Define(this)
                .WithValueField(0, 6, out setupSecond, name: "SEC")
                .WithReservedBits(6, 2)
                .WithValueField(8, 6, out setupMinute, name: "MIN")
                .WithReservedBits(14, 2)
                .WithValueField(16, 5, out setupHour, name: "HOUR")
                .WithReservedBits(21, 3)
                .WithValueField(24, 3, out setupDayOfWeek, name: "DOTW")
                .WithReservedBits(27, 5);

            Registers.CTRL.Define(this)
                .WithFlag(0, out enable, name: "RTC_ENABLE")
                .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => active, name: "RTC_ACTIVE")
                .WithReservedBits(2, 2)
                .WithFlag(4, FieldMode.Write | FieldMode.Read, valueProviderCallback: _ => false,
                    writeCallback: (_, value) => loadPending |= value, name: "LOAD")
                .WithReservedBits(5, 3)
                .WithFlag(8, out forceNotLeapYear, name: "FORCE_NOTLEAPYEAR")
                .WithReservedBits(9, 23)
                .WithWriteCallback((_, __) => Start(controlDelay));

            Registers.IRQ_SETUP_0.Define(this)
                .WithValueField(0, 5, out matchDay, name: "DAY")
                .WithReservedBits(5, 3)
                .WithValueField(8, 4, out matchMonth, name: "MONTH")
                .WithValueField(12, 12, out matchYear, name: "YEAR")
                .WithFlag(24, out matchDayEnable, name: "DAY_ENA")
                .WithFlag(25, out matchMonthEnable, name: "MONTH_ENA")
                .WithFlag(26, out matchYearEnable, name: "YEAR_ENA")
                .WithReservedBits(27, 1)
                .WithFlag(28, out matchEnable, name: "MATCH_ENA")
                .WithFlag(29, FieldMode.Read, valueProviderCallback: _ => matchActive, name: "MATCH_ACTIVE")
                .WithReservedBits(30, 2)
                .WithWriteCallback((_, __) => Start(matchDelay));

            Registers.IRQ_SETUP_1.Define(this)
                .WithValueField(0, 6, out matchSecond, name: "SEC")
                .WithReservedBits(6, 2)
                .WithValueField(8, 6, out matchMinute, name: "MIN")
                .WithReservedBits(14, 2)
                .WithValueField(16, 5, out matchHour, name: "HOUR")
                .WithReservedBits(21, 3)
                .WithValueField(24, 3, out matchDayOfWeek, name: "DOTW")
                .WithReservedBits(27, 1)
                .WithFlag(28, out matchSecondEnable, name: "SEC_ENA")
                .WithFlag(29, out matchMinuteEnable, name: "MIN_ENA")
                .WithFlag(30, out matchHourEnable, name: "HOUR_ENA")
                .WithFlag(31, out matchDayOfWeekEnable, name: "DOTW_ENA");

            // A read of RTC_0 latches RTC_1
            Registers.RTC_1.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => latchedDate, name: "RTC_1");

            Registers.RTC_0.Define(this)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ =>
                {
                    latchedDate = (time.Year << 12) | (time.Month << 8) | time.Day;
                    return (time.DayOfWeek << 24) | (time.Hour << 16) | (time.Minute << 8) | time.Second;
                }, name: "RTC_0");

            Registers.INTR.Define(this)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => matched, name: "INTR_RTC")
                .WithReservedBits(1, 31);

            Registers.INTE.Define(this)
                .WithFlag(0, out interruptEnable, name: "INTE_RTC")
                .WithReservedBits(1, 31);

            Registers.INTF.Define(this)
                .WithFlag(0, out interruptForce, name: "INTF_RTC")
                .WithReservedBits(1, 31);

            Registers.INTS.Define(this)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => InterruptStatus, name: "INTS_RTC")
                .WithReservedBits(1, 31);
        }

        private bool InterruptStatus => (matched && interruptEnable.Value) || interruptForce.Value;

        private void OnControlArrived()
        {
            controlDelay.Pending = false;
            if (loadPending)
            {
                loadPending = false;
                time = new DateAndTime
                {
                    Year = (uint)setupYear.Value,
                    Month = (uint)setupMonth.Value,
                    Day = (uint)setupDay.Value,
                    DayOfWeek = (uint)setupDayOfWeek.Value,
                    Hour = (uint)setupHour.Value,
                    Minute = (uint)setupMinute.Value,
                    Second = (uint)setupSecond.Value,
                };
                UpdateMatch();
            }
            if (active != enable.Value)
            {
                active = enable.Value;
                second.Enabled = false;
                second.Value = 0;
                second.Limit = clkdivM1.Value + 1;
            }
            UpdateFrequency();
        }

        private void OnMatchArrived()
        {
            matchDelay.Pending = false;
            matchActive = matchEnable.Value;
            if (!matchActive)
            {
                // The only way to clear the interrupt before the next second
                matched = false;
            }
        }

        private void OnSecond()
        {
            if (!active)
            {
                return;
            }
            // A divider changed while the clock runs works from the next second
            var limit = clkdivM1.Value + 1;
            if (second.Limit != limit)
            {
                second.Limit = limit;
            }
            AddSecond();
            UpdateMatch();
        }

        // Values out of range are not checked by the hardware. Here they end like the last valid one
        private void AddSecond()
        {
            if (++time.Second < 60)
            {
                return;
            }
            time.Second = 0;
            if (++time.Minute < 60)
            {
                return;
            }
            time.Minute = 0;
            if (++time.Hour < 24)
            {
                return;
            }
            time.Hour = 0;
            // No calendar: a wrong day of the week stays wrong
            time.DayOfWeek = time.DayOfWeek >= 6 ? 0 : time.DayOfWeek + 1;
            if (++time.Day <= DaysInMonth(time.Year, time.Month, forceNotLeapYear.Value))
            {
                return;
            }
            time.Day = 1;
            if (++time.Month <= 12)
            {
                return;
            }
            time.Month = 1;
            time.Year = (time.Year + 1) & 0xfff;
        }

        // Every fourth year is a leap year, also 2100, until FORCE_NOTLEAPYEAR is set [DS 4.8.2]
        private static uint DaysInMonth(uint year, uint month, bool forceNotLeapYear)
        {
            switch (month)
            {
                case 2: return year % 4 == 0 && !forceNotLeapYear ? 29u : 28u;
                case 4:
                case 6:
                case 9:
                case 11: return 30;
                default: return 31;
            }
        }

        private void UpdateMatch()
        {
            matched = matchActive
                && (!matchYearEnable.Value || matchYear.Value == time.Year)
                && (!matchMonthEnable.Value || matchMonth.Value == time.Month)
                && (!matchDayEnable.Value || matchDay.Value == time.Day)
                && (!matchDayOfWeekEnable.Value || matchDayOfWeek.Value == time.DayOfWeek)
                && (!matchHourEnable.Value || matchHour.Value == time.Hour)
                && (!matchMinuteEnable.Value || matchMinute.Value == time.Minute)
                && (!matchSecondEnable.Value || matchSecond.Value == time.Second);
        }

        private void UpdateFrequency()
        {
            var frequency = clocks.RtcClockFrequency;
            Run(second, frequency, active);
            Run(controlDelay.Timer, frequency, controlDelay.Pending);
            Run(matchDelay.Timer, frequency, matchDelay.Pending);
        }

        private static void Run(LimitTimer timer, ulong frequency, bool needed)
        {
            if (frequency == 0 || !needed)
            {
                timer.Enabled = false;
                return;
            }
            if (timer.Frequency != frequency)
            {
                timer.Frequency = frequency;
            }
            timer.Enabled = true;
        }

        // A write reaches the RTC after 2 periods of clk_rtc [DS 4.8.4]. The next write before that starts them again,
        // a LOAD that is on its way is not lost
        private void Start(Delay delay)
        {
            delay.Timer.Enabled = false;
            delay.Timer.Value = 0;
            delay.Pending = true;
            Run(delay.Timer, clocks.RtcClockFrequency, true);
        }

        private void Change(Action action)
        {
            var status = false;
            Locked(() =>
            {
                action();
                status = InterruptStatus;
            });
            IRQ.Set(status);
        }

        // The clock source calls back with its own lock held, so it is always taken first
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

        private readonly RP2040Clocks clocks;
        private readonly IClockSource clockSource;
        private readonly object state = new object();
        private readonly LimitTimer second;
        private readonly Delay controlDelay;
        private readonly Delay matchDelay;

        private bool active;
        private bool loadPending;
        private bool matchActive;
        private bool matched;
        private DateAndTime time;
        private uint latchedDate;

        private IValueRegisterField clkdivM1;
        private IValueRegisterField setupYear;
        private IValueRegisterField setupMonth;
        private IValueRegisterField setupDay;
        private IValueRegisterField setupDayOfWeek;
        private IValueRegisterField setupHour;
        private IValueRegisterField setupMinute;
        private IValueRegisterField setupSecond;
        private IFlagRegisterField enable;
        private IFlagRegisterField forceNotLeapYear;
        private IFlagRegisterField matchEnable;
        private IValueRegisterField matchYear;
        private IValueRegisterField matchMonth;
        private IValueRegisterField matchDay;
        private IValueRegisterField matchDayOfWeek;
        private IValueRegisterField matchHour;
        private IValueRegisterField matchMinute;
        private IValueRegisterField matchSecond;
        private IFlagRegisterField matchYearEnable;
        private IFlagRegisterField matchMonthEnable;
        private IFlagRegisterField matchDayEnable;
        private IFlagRegisterField matchDayOfWeekEnable;
        private IFlagRegisterField matchHourEnable;
        private IFlagRegisterField matchMinuteEnable;
        private IFlagRegisterField matchSecondEnable;
        private IFlagRegisterField interruptEnable;
        private IFlagRegisterField interruptForce;

        private const ulong SynchronizationPeriods = 2;

        private class Delay
        {
            public LimitTimer Timer;
            public bool Pending;
        }

        private struct DateAndTime
        {
            public uint Year;
            public uint Month;
            public uint Day;
            public uint DayOfWeek;
            public uint Hour;
            public uint Minute;
            public uint Second;
        }

        private enum Registers
        {
            CLKDIV_M1 = 0x00,
            SETUP_0 = 0x04,
            SETUP_1 = 0x08,
            CTRL = 0x0c,
            IRQ_SETUP_0 = 0x10,
            IRQ_SETUP_1 = 0x14,
            RTC_1 = 0x18,
            RTC_0 = 0x1c,
            INTR = 0x20,
            INTE = 0x24,
            INTF = 0x28,
            INTS = 0x2c,
        }
    }
}
