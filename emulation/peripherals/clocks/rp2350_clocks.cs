/**
 * rp2350_clocks.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Clock generators of RP2350: control/divider registers with glitchless mux
    // selection feedback, frequency counter and frequencies derived from XOSC and PLLs.
    // Frequencies are derived on demand, subscribers are notified when a clock
    // configuration or PLL write changes the frequency of the clock they watch.
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    public class RP2350Clocks : RP2040PeripheralBase, IKnownSize, IRPClocks
    {
        public RP2350Clocks(Machine machine, RP2040XOSC xosc, RP2040PLL pll, RP2040PLL pllusb, ulong address) : base(machine, address)
        {
            this.xosc = xosc;
            this.pll = pll;
            this.pllusb = pllusb;
            IRQ = new GPIO();
            ctrl = new IValueRegisterField[NumberOfClocks];
            enable = new IFlagRegisterField[NumberOfClocks];
            div = new IValueRegisterField[NumberOfClocks];
            systemClock = new ClockWatcher(() => SystemClockFrequency);
            referenceClock = new ClockWatcher(() => ReferenceClockFrequency);
            peripheralClock = new ClockWatcher(() => PeripheralClockFrequency);
            adcClock = new ClockWatcher(() => AdcClockFrequency);
            usbClock = new ClockWatcher(() => UsbClockFrequency);
            watchers = new[] { systemClock, referenceClock, peripheralClock, adcClock, usbClock };
            DefineRegisters();
            pll.RegisterClient(NotifyClockChanges);
            pllusb.RegisterClient(NotifyClockChanges);
        }

        public override void Reset()
        {
            base.Reset();
            IRQ.Unset();
            NotifyClockChanges();
        }

        public void OnSystemClockChange(Action<long> action)
        {
            systemClock.Subscribe(action);
        }

        public void OnRefClockChange(Action<long> action)
        {
            referenceClock.Subscribe(action);
        }

        public void OnPeripheralChange(Action<long> action)
        {
            peripheralClock.Subscribe(action);
        }

        public void OnAdcChange(Action<long> action)
        {
            adcClock.Subscribe(action);
        }

        public void OnUsbChange(Action<long> action)
        {
            usbClock.Subscribe(action);
        }

        public long Size => 0x1000;

        public GPIO IRQ { get; }

        public ulong ReferenceClockFrequency => Divide(ReferenceSourceFrequency(), Clock.Ref);
        public ulong SystemClockFrequency => Divide(SystemSourceFrequency(), Clock.Sys);
        public ulong PeripheralClockFrequency => GatedFrequency(Clock.Peri, AuxSourceFrequency(Clock.Peri, SystemClockFrequency, PllSys, PllUsb, RoscFrequency, XoscFrequency));
        public ulong HstxClockFrequency => GatedFrequency(Clock.Hstx, AuxSourceFrequency(Clock.Hstx, SystemClockFrequency, PllSys, PllUsb));
        public ulong UsbClockFrequency => GatedFrequency(Clock.Usb, AuxSourceFrequency(Clock.Usb, PllUsb, PllSys, RoscFrequency, XoscFrequency));
        public ulong AdcClockFrequency => GatedFrequency(Clock.Adc, AuxSourceFrequency(Clock.Adc, PllUsb, PllSys, RoscFrequency, XoscFrequency));

        private void DefineRegisters()
        {
            for (var i = 0; i < NumberOfClocks; ++i)
            {
                var clock = (Clock)i;
                var glitchless = clock == Clock.Ref || clock == Clock.Sys;
                RegistersCollection.DefineRegister(i * 0xc)
                    .WithValueField(0, 11, out ctrl[i], name: clock + "_CTRL")
                    .WithFlag(11, out enable[i], name: clock + "_CTRL_ENABLE")
                    .WithValueField(12, 16, name: clock + "_CTRL_PHASE_NUDGE_DC")
                    .WithFlag(28, FieldMode.Read, valueProviderCallback: _ => glitchless || enable[(int)clock].Value, name: clock + "_CTRL_ENABLED")
                    .WithReservedBits(29, 3)
                    .WithWriteCallback((_, __) => NotifyClockChanges());

                // divisor 1.0 after reset
                RegistersCollection.DefineRegister(i * 0xc + 0x4, resetValue: 0x10000)
                    .WithValueField(0, 32, out div[i], name: clock + "_DIV")
                    .WithWriteCallback((_, __) => NotifyClockChanges());

                RegistersCollection.DefineRegister(i * 0xc + 0x8)
                    .WithValueField(0, 32, FieldMode.Read,
                        valueProviderCallback: _ => glitchless ? 1u << (int)Source(clock) : 1u,
                        name: clock + "_SELECTED");
            }

            Registers.ResusCtrl.Define(this, 0xff)
                .WithValueField(0, 17, name: "CLK_SYS_RESUS_CTRL")
                .WithReservedBits(17, 15);
            Registers.ResusStatus.Define(this)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => false, name: "RESUSSED")
                .WithReservedBits(1, 31);

            Registers.Fc0RefKhz.Define(this).WithValueField(0, 20, name: "FC0_REF_KHZ").WithReservedBits(20, 12);
            Registers.Fc0MinKhz.Define(this).WithValueField(0, 25, name: "FC0_MIN_KHZ").WithReservedBits(25, 7);
            Registers.Fc0MaxKhz.Define(this, 0x1ffffff).WithValueField(0, 25, name: "FC0_MAX_KHZ").WithReservedBits(25, 7);
            Registers.Fc0Delay.Define(this, 0x1).WithValueField(0, 3, name: "FC0_DELAY").WithReservedBits(3, 29);
            Registers.Fc0Interval.Define(this, 0x8).WithValueField(0, 4, name: "FC0_INTERVAL").WithReservedBits(4, 28);
            Registers.Fc0Src.Define(this)
                .WithValueField(0, 8, out fc0Source, name: "FC0_SRC")
                .WithReservedBits(8, 24);
            Registers.Fc0Status.Define(this)
                // measurement completes immediately
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => fc0Source.Value != 0, name: "PASS")
                .WithReservedBits(1, 3)
                .WithFlag(4, FieldMode.Read, valueProviderCallback: _ => fc0Source.Value != 0, name: "DONE")
                .WithReservedBits(5, 27);
            Registers.Fc0Result.Define(this)
                .WithValueField(0, 30, FieldMode.Read, valueProviderCallback: _ => (MeasuredFrequency() / 1000) << 5, name: "FC0_RESULT")
                .WithReservedBits(30, 2);

            Registers.WakeEn0.Define(this, 0xffffffff).WithValueField(0, 32, name: "WAKE_EN0");
            Registers.WakeEn1.Define(this, 0x7fffffff).WithValueField(0, 31, name: "WAKE_EN1").WithReservedBits(31, 1);
            Registers.SleepEn0.Define(this, 0xffffffff).WithValueField(0, 32, name: "SLEEP_EN0");
            Registers.SleepEn1.Define(this, 0x7fffffff).WithValueField(0, 31, name: "SLEEP_EN1").WithReservedBits(31, 1);
            Registers.Enabled0.Define(this).WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => 0xffffffff, name: "ENABLED0");
            Registers.Enabled1.Define(this).WithValueField(0, 31, FieldMode.Read, valueProviderCallback: _ => 0x7fffffff, name: "ENABLED1").WithReservedBits(31, 1);

            // only resus interrupt, resus never happens
            Registers.Intr.Define(this).WithFlag(0, FieldMode.Read, name: "INTR_CLK_SYS_RESUS").WithReservedBits(1, 31);
            Registers.Inte.Define(this).WithFlag(0, out interruptEnable, name: "INTE_CLK_SYS_RESUS").WithReservedBits(1, 31)
                .WithWriteCallback((_, __) => UpdateInterrupt());
            Registers.Intf.Define(this).WithFlag(0, out interruptForce, name: "INTF_CLK_SYS_RESUS").WithReservedBits(1, 31)
                .WithWriteCallback((_, __) => UpdateInterrupt());
            Registers.Ints.Define(this)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => interruptEnable.Value && interruptForce.Value, name: "INTS_CLK_SYS_RESUS")
                .WithReservedBits(1, 31);
        }

        private void NotifyClockChanges()
        {
            foreach (var watcher in watchers)
            {
                watcher.Update();
            }
        }

        private void UpdateInterrupt()
        {
            IRQ.Set(interruptEnable.Value && interruptForce.Value);
        }

        private uint Source(Clock clock)
        {
            // SRC field: ref [1:0], sys [0]
            return (uint)(ctrl[(int)clock].Value & (clock == Clock.Ref ? 0x3u : 0x1u));
        }

        private ulong AuxSource(Clock clock)
        {
            // AUXSRC field: ref [6:5], others [7:5]
            return (ctrl[(int)clock].Value >> 5) & (clock == Clock.Ref ? 0x3u : 0x7u);
        }

        private ulong AuxSourceFrequency(Clock clock, params ulong[] sources)
        {
            var source = AuxSource(clock);
            // not listed sources are GPIN inputs, not modelled
            return source < (ulong)sources.Length ? sources[source] : 0;
        }

        private ulong ReferenceSourceFrequency()
        {
            switch (Source(Clock.Ref))
            {
                case 0: return RoscFrequency;
                case 1: return AuxSource(Clock.Ref) == 0 || AuxSource(Clock.Ref) == 3 ? PllUsb : 0;
                case 2: return XoscFrequency;
                default: return LposcFrequency;
            }
        }

        private ulong SystemSourceFrequency()
        {
            if (Source(Clock.Sys) == 0)
            {
                return ReferenceClockFrequency;
            }
            return AuxSourceFrequency(Clock.Sys, PllSys, PllUsb, RoscFrequency, XoscFrequency);
        }

        private ulong GatedFrequency(Clock clock, ulong frequency)
        {
            return enable[(int)clock].Value ? Divide(frequency, clock) : 0;
        }

        private ulong Divide(ulong frequency, Clock clock)
        {
            // 16.16 fixed point, integer part 0 means 2^16
            var divisor = div[(int)clock].Value;
            if (divisor >> 16 == 0)
            {
                divisor |= 1ul << 32;
            }
            return (frequency << 16) / divisor;
        }

        private ulong MeasuredFrequency()
        {
            switch (fc0Source.Value)
            {
                case 0x01: return PllSys;
                case 0x02: return PllUsb;
                case 0x03:
                case 0x04: return RoscFrequency;
                case 0x05: return XoscFrequency;
                case 0x08: return ReferenceClockFrequency;
                case 0x09: return SystemClockFrequency;
                case 0x0a: return PeripheralClockFrequency;
                case 0x0b: return UsbClockFrequency;
                case 0x0c: return AdcClockFrequency;
                case 0x0d: return HstxClockFrequency;
                case 0x0e: return LposcFrequency;
                default: return 0;
            }
        }

        private ulong XoscFrequency => xosc.Frequency;
        private ulong PllSys => pll.CalculateOutputFrequency(xosc.Frequency);
        private ulong PllUsb => pllusb.CalculateOutputFrequency(xosc.Frequency);

        private readonly RP2040XOSC xosc;
        private readonly RP2040PLL pll;
        private readonly RP2040PLL pllusb;
        private readonly IValueRegisterField[] ctrl;
        private readonly IFlagRegisterField[] enable;
        private readonly IValueRegisterField[] div;
        private IValueRegisterField fc0Source;
        private IFlagRegisterField interruptEnable;
        private IFlagRegisterField interruptForce;
        private readonly ClockWatcher systemClock;
        private readonly ClockWatcher referenceClock;
        private readonly ClockWatcher peripheralClock;
        private readonly ClockWatcher adcClock;
        private readonly ClockWatcher usbClock;
        private readonly ClockWatcher[] watchers;

        private const int NumberOfClocks = 10;
        // nominal frequencies of not modelled oscillators
        private const ulong RoscFrequency = 11000000;
        private const ulong LposcFrequency = 32768;

        private class ClockWatcher
        {
            public ClockWatcher(Func<ulong> frequency)
            {
                this.frequency = frequency;
            }

            public void Subscribe(Action<long> action)
            {
                subscribers.Add(action);
            }

            public void Update()
            {
                var current = frequency();
                if (current == last)
                {
                    return;
                }
                last = current;
                foreach (var subscriber in subscribers)
                {
                    subscriber((long)current);
                }
            }

            private readonly Func<ulong> frequency;
            private readonly List<Action<long>> subscribers = new List<Action<long>>();
            private ulong last;
        }

        private enum Clock
        {
            Gpout0,
            Gpout1,
            Gpout2,
            Gpout3,
            Ref,
            Sys,
            Peri,
            Hstx,
            Usb,
            Adc,
        }

        private enum Registers
        {
            ResusCtrl = 0x84,
            ResusStatus = 0x88,
            Fc0RefKhz = 0x8c,
            Fc0MinKhz = 0x90,
            Fc0MaxKhz = 0x94,
            Fc0Delay = 0x98,
            Fc0Interval = 0x9c,
            Fc0Src = 0xa0,
            Fc0Status = 0xa4,
            Fc0Result = 0xa8,
            WakeEn0 = 0xac,
            WakeEn1 = 0xb0,
            SleepEn0 = 0xb4,
            SleepEn1 = 0xb8,
            Enabled0 = 0xbc,
            Enabled1 = 0xc0,
            Intr = 0xc4,
            Inte = 0xc8,
            Intf = 0xcc,
            Ints = 0xd0,
        }
    }
}
