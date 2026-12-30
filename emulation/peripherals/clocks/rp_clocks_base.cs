/**
 * rp_clocks_base.cs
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
using Antmicro.Renode.Peripherals.IRQControllers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Clock generators shared by RP2040 and RP2350: CTRL/DIV/SELECTED registers,
    // frequencies derived on demand, subscribers notified when a frequency
    // changes, frequency counter, WAKE_EN/SLEEP_EN and the resus interrupt.
    // The chip passes a table of its clocks; the differences that remain
    // (ROSC and LPOSC sources, FC0 sources, resus offset and EN1 masks)
    // are parameters or overridden properties.
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    public abstract class RpClocksBase : RP2040PeripheralBase, IKnownSize, IRPClocks
    {
        protected RpClocksBase(Machine machine, RP2040XOSC xosc, RP2040PLL pll, RP2040PLL pllusb, ulong address,
            ClockGenerator[] clocks, long resusOffset, uint en1Mask, ClockSource[] fc0Sources,
            NVIC nvic0 = null, NVIC nvic1 = null, uint enabled0ForcedMask = 0, bool hasEnabledStatus = false) : base(machine, address)
        {
            this.xosc = xosc;
            this.pll = pll;
            this.pllusb = pllusb;
            this.clocks = clocks;
            this.resusOffset = resusOffset;
            this.en1Mask = en1Mask;
            this.enabled0ForcedMask = enabled0ForcedMask;
            this.hasEnabledStatus = hasEnabledStatus;
            this.fc0Sources = fc0Sources;
            this.nvic = new[] { nvic0, nvic1 };
            IRQ = new GPIO();
            ctrl = new IValueRegisterField[clocks.Length];
            enable = new IFlagRegisterField[clocks.Length];
            ctrlHigh = new IValueRegisterField[clocks.Length];
            div = new IValueRegisterField[clocks.Length];
            indexByName = new Dictionary<string, int>();
            for (var i = 0; i < clocks.Length; ++i)
            {
                indexByName[clocks[i].Name] = i;
            }
            // Order of notification: ref, sys, peri, usb, adc, rtc/hstx, gpout
            watchersByName = new Dictionary<string, ClockWatcher>();
            watchers = new List<ClockWatcher>();
            foreach (var name in new[] { "Ref", "Sys", "Peri", "Usb", "Adc", "Rtc", "Hstx", "Gpout0", "Gpout1", "Gpout2", "Gpout3" })
            {
                if (!indexByName.ContainsKey(name))
                {
                    continue;
                }
                var watcher = new ClockWatcher(() => Frequency(indexByName[name]));
                watchersByName[name] = watcher;
                watchers.Add(watcher);
            }
        }

        public override void Reset()
        {
            base.Reset();
            IRQ.Unset();
            resussed = false;
            resusEnable = false;
            UpdateClockChanges(force: true);
        }

        public long Size => 0x1000;

        public GPIO IRQ { get; }

        public ulong SystemClockFrequency => Frequency(indexByName["Sys"]);
        public ulong PeripheralClockFrequency => Frequency(indexByName["Peri"]);
        public ulong ReferenceClockFrequency => Frequency(indexByName["Ref"]);
        public ulong AdcClockFrequency => Frequency(indexByName["Adc"]);
        public ulong UsbClockFrequency => Frequency(indexByName["Usb"]);

        public ulong GpoutClockFrequency(int id) => Frequency(indexByName["Gpout" + id]);

        // Input frequencies of the GPIN pins, set from the monitor or a .repl.
        // They count only while a pin has the CLOCK_GPINn function; the chip
        // class reports that through SetGpinActive.
        public ulong Gpin0Frequency
        {
            get => gpinFrequency[0];
            set
            {
                if (gpinFrequency[0] != value)
                {
                    gpinFrequency[0] = value;
                    NotifyClockChanges();
                }
            }
        }

        public ulong Gpin1Frequency
        {
            get => gpinFrequency[1];
            set
            {
                if (gpinFrequency[1] != value)
                {
                    gpinFrequency[1] = value;
                    NotifyClockChanges();
                }
            }
        }

        protected void SetGpinActive(int id, bool active)
        {
            if (gpinActive[id] != active)
            {
                gpinActive[id] = active;
                NotifyClockChanges();
            }
        }

        public void OnSystemClockChange(Action<long> action)
        {
            watchersByName["Sys"].Subscribe(action);
        }

        public void OnRefClockChange(Action<long> action)
        {
            watchersByName["Ref"].Subscribe(action);
        }

        public void OnPeripheralChange(Action<long> action)
        {
            watchersByName["Peri"].Subscribe(action);
        }

        public void OnAdcChange(Action<long> action)
        {
            watchersByName["Adc"].Subscribe(action);
        }

        public void OnUsbChange(Action<long> action)
        {
            watchersByName["Usb"].Subscribe(action);
        }

        protected abstract ulong RoscFrequency { get; }
        protected abstract bool RoscEnabled { get; }
        protected abstract ulong LposcFrequency { get; }

        protected ulong FrequencyOf(string name)
        {
            return Frequency(indexByName[name]);
        }

        protected void SubscribeToClock(string name, Action<long> action)
        {
            watchersByName[name].Subscribe(action);
        }

        protected void DefineRegisters()
        {
            for (var i = 0; i < clocks.Length; ++i)
            {
                var id = i;
                var clock = clocks[id];
                var glitchless = clock.Sources != null;
                RegistersCollection.DefineRegister(clock.Offset, resetValue: clock.CtrlReset)
                    .WithValueField(0, 11, out ctrl[id], name: clock.Name + "_CTRL")
                    .WithFlag(11, out enable[id], name: clock.Name + "_CTRL_ENABLE")
                    .WithValueField(12, 16, out ctrlHigh[id], name: clock.Name + "_CTRL_PHASE_NUDGE_DC")
                    .WithFlag(28, FieldMode.Read, valueProviderCallback: _ => hasEnabledStatus && enable[id].Value, name: clock.Name + "_CTRL_ENABLED")
                    .WithReservedBits(29, 3)
                    .WithWriteCallback((_, __) =>
                    {
                        ctrl[id].Value &= clock.CtrlMask & 0x7ff;
                        enable[id].Value &= (clock.CtrlMask & (1u << 11)) != 0;
                        ctrlHigh[id].Value &= (clock.CtrlMask >> 12) & 0xffff;
                        NotifyClockChanges();
                    });

                // divisor 1.0 after reset
                if (clock.DivIntBits != 0)
                {
                    RegistersCollection.DefineRegister(clock.Offset + 0x4, resetValue: (uint)(1ul << clock.DivIntLsb))
                        .WithValueField(0, 32, out div[id], name: clock.Name + "_DIV")
                        .WithWriteCallback((_, __) =>
                        {
                            div[id].Value &= clock.DivMask;
                            NotifyClockChanges();
                        });
                }

                RegistersCollection.DefineRegister(clock.Offset + 0x8)
                    .WithValueField(0, 32, FieldMode.Read,
                        valueProviderCallback: _ => clock.Name == "Sys" && resussed ? 1u : (glitchless ? 1u << (int)Source(id) : 1u),
                        name: clock.Name + "_SELECTED");
            }

            RegistersCollection.DefineRegister(resusOffset, resetValue: 0xff)
                .WithValueField(0, 8, name: "TIMEOUT")
                .WithFlag(8, name: "ENABLE")
                .WithReservedBits(9, 3)
                .WithFlag(12, name: "FRCE")
                .WithReservedBits(13, 3)
                .WithFlag(16, name: "CLEAR")
                .WithReservedBits(17, 15)
                .WithWriteCallback((_, value) => OnResusCtrlWrite(value));
            RegistersCollection.DefineRegister(resusOffset + 0x4)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => resussed, name: "RESUSSED")
                .WithReservedBits(1, 31);

            RegistersCollection.DefineRegister(resusOffset + 0x8).WithValueField(0, 20, name: "FC0_REF_KHZ").WithReservedBits(20, 12);
            RegistersCollection.DefineRegister(resusOffset + 0xc).WithValueField(0, 25, out fc0Min, name: "FC0_MIN_KHZ").WithReservedBits(25, 7);
            RegistersCollection.DefineRegister(resusOffset + 0x10, resetValue: 0x1ffffff).WithValueField(0, 25, out fc0Max, name: "FC0_MAX_KHZ").WithReservedBits(25, 7);
            RegistersCollection.DefineRegister(resusOffset + 0x14, resetValue: 0x1).WithValueField(0, 3, name: "FC0_DELAY").WithReservedBits(3, 29);
            RegistersCollection.DefineRegister(resusOffset + 0x18, resetValue: 0x8).WithValueField(0, 4, name: "FC0_INTERVAL").WithReservedBits(4, 28);
            RegistersCollection.DefineRegister(resusOffset + 0x1c)
                .WithValueField(0, 8, out fc0Source, name: "FC0_SRC")
                .WithReservedBits(8, 24);
            RegistersCollection.DefineRegister(resusOffset + 0x20)
                // measurement completes immediately
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => Fc0Done && !Fc0Slow && !Fc0Fast, name: "PASS")
                .WithReservedBits(1, 3)
                .WithFlag(4, FieldMode.Read, valueProviderCallback: _ => Fc0Done, name: "DONE")
                .WithReservedBits(5, 3)
                .WithFlag(8, FieldMode.Read, valueProviderCallback: _ => false, name: "RUNNING")
                .WithReservedBits(9, 3)
                .WithFlag(12, FieldMode.Read, valueProviderCallback: _ => false, name: "WAITING")
                .WithReservedBits(13, 3)
                .WithFlag(16, FieldMode.Read, valueProviderCallback: _ => Fc0Slow || Fc0Fast, name: "FAIL")
                .WithReservedBits(17, 3)
                .WithFlag(20, FieldMode.Read, valueProviderCallback: _ => Fc0Slow, name: "SLOW")
                .WithReservedBits(21, 3)
                .WithFlag(24, FieldMode.Read, valueProviderCallback: _ => Fc0Fast, name: "FAST")
                .WithReservedBits(25, 3)
                .WithFlag(28, FieldMode.Read, valueProviderCallback: _ => false, name: "DIED")
                .WithReservedBits(29, 3);
            RegistersCollection.DefineRegister(resusOffset + 0x24)
                .WithValueField(0, 30, FieldMode.Read, valueProviderCallback: _ => Fc0ResultValue(), name: "FC0_RESULT")
                .WithReservedBits(30, 2);

            // 15 bits on RP2040, 31 on RP2350
            var en1Bits = 0;
            while ((en1Mask >> en1Bits) != 0)
            {
                en1Bits++;
            }
            RegistersCollection.DefineRegister(resusOffset + 0x28, resetValue: 0xffffffff).WithValueField(0, 32, out wakeEn0, name: "WAKE_EN0");
            RegistersCollection.DefineRegister(resusOffset + 0x2c, resetValue: en1Mask).WithValueField(0, en1Bits, out wakeEn1, name: "WAKE_EN1").WithReservedBits(en1Bits, 32 - en1Bits);
            RegistersCollection.DefineRegister(resusOffset + 0x30, resetValue: 0xffffffff).WithValueField(0, 32, name: "SLEEP_EN0");
            RegistersCollection.DefineRegister(resusOffset + 0x34, resetValue: en1Mask).WithValueField(0, en1Bits, name: "SLEEP_EN1").WithReservedBits(en1Bits, 32 - en1Bits);
            // ENABLED follows WAKE_EN, except the always-on clocks of
            // register 0 (CLK_SYS_CLOCKS and CLK_SYS_BUSFABRIC)
            RegistersCollection.DefineRegister(resusOffset + 0x38).WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => wakeEn0.Value | enabled0ForcedMask, name: "ENABLED0");
            RegistersCollection.DefineRegister(resusOffset + 0x3c).WithValueField(0, en1Bits, FieldMode.Read, valueProviderCallback: _ => wakeEn1.Value, name: "ENABLED1").WithReservedBits(en1Bits, 32 - en1Bits);

            RegistersCollection.DefineRegister(resusOffset + 0x40).WithFlag(0, FieldMode.Read, valueProviderCallback: _ => resussed, name: "INTR_CLK_SYS_RESUS").WithReservedBits(1, 31);
            RegistersCollection.DefineRegister(resusOffset + 0x44).WithFlag(0, out interruptEnable, name: "INTE_CLK_SYS_RESUS").WithReservedBits(1, 31)
                .WithWriteCallback((_, __) => UpdateInterrupt());
            RegistersCollection.DefineRegister(resusOffset + 0x48).WithFlag(0, out interruptForce, name: "INTF_CLK_SYS_RESUS").WithReservedBits(1, 31)
                .WithWriteCallback((_, __) => UpdateInterrupt());
            RegistersCollection.DefineRegister(resusOffset + 0x4c)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => (resussed && interruptEnable.Value) || interruptForce.Value, name: "INTS_CLK_SYS_RESUS")
                .WithReservedBits(1, 31);
        }

        protected void NotifyClockChanges()
        {
            UpdateClockChanges(force: false);
        }

        // Called once after a CTRL, DIV or RESUS_CTRL write and by PLL, XOSC
        // and ROSC. Resus is checked first, then the NVIC and SysTick entries
        // follow clk_sys, then the watchers in table order.
        protected void UpdateClockChanges(bool force)
        {
            CheckResus();
            UpdateInterrupt();
            UpdateNvicFrequency(force);
            foreach (var watcher in watchers)
            {
                watcher.Update(force);
            }
            OnClockChanged();
        }

        // Resus is a latch, held in reset while ENABLE is 0. FRCE sets it as long
        // as it is 1, also over CLEAR. Otherwise CLEAR clears it. It also
        // starts when resus is enabled, clk_sys is on the aux mux and the
        // aux source is stopped (frequency 0). While it is set, clk_sys
        // runs from clk_ref and SELECTED reads 1, the registers are kept.
        // Measured on RP2350 with tests/hardware/clocks_questions.
        private void CheckResus()
        {
            if (resussed || !resusEnable)
            {
                return;
            }
            var sys = indexByName["Sys"];
            if (SelectedSource(sys) != ClockSource.Aux)
            {
                return;
            }
            var aux = AuxSource(sys);
            if (aux >= (ulong)clocks[sys].AuxSources.Length || clocks[sys].AuxSources[aux] == ClockSource.None)
            {
                return;
            }
            // A stopped source gives frequency 0 in the tree: a powered-down
            // PLL, a disabled XOSC or ROSC, or a clock that is off or killed.
            if (AuxSourceFrequency(sys) == 0)
            {
                resussed = true;
            }
        }

        protected virtual void OnClockChanged()
        {
        }

        private void OnResusCtrlWrite(ulong value)
        {
            resusEnable = ((value >> 8) & 1) != 0;
            var force = ((value >> 12) & 1) != 0;
            var clear = ((value >> 16) & 1) != 0;
            resussed = resusEnable && (force || (resussed && !clear));
            UpdateClockChanges(force: false);
        }

        private void UpdateNvicFrequency(bool force)
        {
            if (nvic[0] == null && nvic[1] == null)
            {
                return;
            }
            var current = Frequency(indexByName["Sys"]);
            if (!force && sysFrequencyKnown && current == lastSysFrequency)
            {
                return;
            }
            sysFrequencyKnown = true;
            lastSysFrequency = current;
            var frequency = Math.Max(1ul, current);
            foreach (var n in nvic)
            {
                if (n != null)
                {
                    n.Frequency = frequency;
                }
            }
            // NVIC.Frequency sets only the Non-secure SysTick (systick_NS). Cortex-M33
            // has also a Secure one (systick_S), which pico-sdk firmware uses.
            foreach (var c in machine.ClockSource.GetAllClockEntries())
            {
                if (c.LocalName == "systick_S")
                {
                    machine.ClockSource.ExchangeClockEntryWith(c.Handler, oldEntry => oldEntry.With(frequency: frequency));
                }
            }
        }

        private void UpdateInterrupt()
        {
            IRQ.Set((resussed && interruptEnable.Value) || interruptForce.Value);
        }

        private uint Source(int index)
        {
            return (uint)(ctrl[index].Value & ((1u << clocks[index].SrcBits) - 1));
        }

        // SRC values that are not listed are reserved, no clock (SRC = 3 of clk_ref on RP2040)
        private ClockSource SelectedSource(int index)
        {
            var source = Source(index);
            return source < clocks[index].Sources.Length ? clocks[index].Sources[source] : ClockSource.None;
        }

        private ulong AuxSource(int index)
        {
            return (ctrl[index].Value >> AuxSourceLsb) & ((1ul << clocks[index].AuxBits) - 1);
        }

        private ulong Frequency(int index)
        {
            var clock = clocks[index];
            ulong sourceFrequency;
            if (clock.Name == "Sys" && resussed)
            {
                return Divide(index, Frequency(indexByName["Ref"]));
            }
            if (clock.Sources != null)
            {
                var source = SelectedSource(index);
                sourceFrequency = source == ClockSource.Aux ? AuxSourceFrequency(index) : SourceFrequency(source);
            }
            else
            {
                if (!enable[index].Value || ((ctrl[index].Value >> 10) & 1) != 0)
                {
                    return 0;
                }
                sourceFrequency = AuxSourceFrequency(index);
            }
            return Divide(index, sourceFrequency);
        }

        private ulong AuxSourceFrequency(int index)
        {
            var source = AuxSource(index);
            // not listed sources are GPIN inputs, not modelled
            return source < (ulong)clocks[index].AuxSources.Length ? SourceFrequency(clocks[index].AuxSources[source]) : 0;
        }

        // The nominal Frequency stays for the COUNT timers; the tree sees 0
        // while the oscillator is disabled.
        private ulong XoscFrequency => xosc.Enabled ? xosc.Frequency : 0;

        private ulong SourceFrequency(ClockSource source)
        {
            switch (source)
            {
                case ClockSource.PllSys: return pll.CalculateOutputFrequency(XoscFrequency);
                case ClockSource.PllUsb: return pllusb.CalculateOutputFrequency(XoscFrequency);
                case ClockSource.Rosc: return RoscEnabled ? RoscFrequency : 0;
                case ClockSource.Xosc: return XoscFrequency;
                case ClockSource.Lposc: return LposcFrequency;
                case ClockSource.Ref: return Frequency(indexByName["Ref"]);
                case ClockSource.Sys: return Frequency(indexByName["Sys"]);
                case ClockSource.Peri: return Frequency(indexByName["Peri"]);
                case ClockSource.Usb: return Frequency(indexByName["Usb"]);
                case ClockSource.Adc: return Frequency(indexByName["Adc"]);
                case ClockSource.Rtc: return Frequency(indexByName["Rtc"]);
                case ClockSource.Hstx: return Frequency(indexByName["Hstx"]);
                case ClockSource.Gpin0: return gpinActive[0] ? gpinFrequency[0] : 0;
                case ClockSource.Gpin1: return gpinActive[1] ? gpinFrequency[1] : 0;
                default: return 0;
            }
        }

        private ulong Divide(int index, ulong frequency)
        {
            var clock = clocks[index];
            if (clock.DivIntBits == 0)
            {
                return frequency;
            }
            var raw = div[index].Value;
            var intPart = (raw >> clock.DivIntLsb) & ((1ul << clock.DivIntBits) - 1);
            var fracPart = clock.DivFracBits == 0 ? 0 : raw & ((1ul << clock.DivFracBits) - 1);
            var divisor = ((intPart == 0 ? clock.DivZeroValue : intPart) << clock.DivFracBits) | fracPart;
            return (frequency << clock.DivFracBits) / divisor;
        }

        private ulong MeasuredFrequency()
        {
            return (int)fc0Source.Value < fc0Sources.Length && fc0Sources[(int)fc0Source.Value] != ClockSource.None
                ? SourceFrequency(fc0Sources[(int)fc0Source.Value])
                : 0;
        }

        private bool Fc0Done => fc0Source.Value != 0;
        private bool Fc0Slow => Fc0Done && Fc0Khz < fc0Min.Value;
        private bool Fc0Fast => Fc0Done && Fc0Khz > fc0Max.Value;

        private ulong Fc0ResultValue()
        {
            return (MeasuredFrequency() << 5) / 1000;
        }

        private ulong Fc0Khz => Fc0ResultValue() >> 5;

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

            public void Update(bool force = false)
            {
                var current = frequency();
                if (!force && current == last)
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

        // One row of a chip's clock table. CTRL and DIV are at Offset and
        // Offset + 4, SELECTED at Offset + 8. Sources holds the SRC values,
        // null when there is no glitchless mux; AuxSources holds the AUXSRC
        // values. DivIntBits == 0 means there is no DIV register.
        public class ClockGenerator
        {
            public ClockGenerator(string name, long offset, ClockSource[] sources, ClockSource[] auxSources,
                uint ctrlMask, int auxBits, int srcBits = 0, uint ctrlReset = 0,
                int divIntLsb = 0, int divIntBits = 0, int divFracBits = 0, ulong divZeroValue = 65536)
            {
                Name = name;
                Offset = offset;
                Sources = sources;
                AuxSources = auxSources;
                CtrlMask = ctrlMask;
                CtrlReset = ctrlReset;
                SrcBits = srcBits;
                AuxBits = auxBits;
                DivIntLsb = divIntLsb;
                DivIntBits = divIntBits;
                DivFracBits = divFracBits;
                DivZeroValue = divZeroValue;
            }

            public string Name { get; }
            public long Offset { get; }
            public ClockSource[] Sources { get; }
            public ClockSource[] AuxSources { get; }
            // Writable bits, the others read 0
            public uint CtrlMask { get; }
            public uint CtrlReset { get; }
            public int SrcBits { get; }
            public int AuxBits { get; }
            public int DivIntLsb { get; }
            public int DivIntBits { get; }
            public int DivFracBits { get; }
            public ulong DivZeroValue { get; }
            public ulong DivMask => (((1ul << DivIntBits) - 1) << DivIntLsb) | ((1ul << DivFracBits) - 1);
        }

        public enum ClockSource
        {
            None,
            PllSys,
            PllUsb,
            Rosc,
            Xosc,
            Lposc,
            Ref,
            Sys,
            Peri,
            Usb,
            Adc,
            Rtc,
            Hstx,
            Gpin0,
            Gpin1,
            Aux,
        }

        // AUXSRC starts at bit 5 in every CTRL of both chips
        private const int AuxSourceLsb = 5;

        private readonly RP2040XOSC xosc;
        private readonly RP2040PLL pll;
        private readonly RP2040PLL pllusb;
        private readonly ClockGenerator[] clocks;
        private readonly long resusOffset;
        private readonly uint en1Mask;
        private readonly uint enabled0ForcedMask;
        private readonly bool hasEnabledStatus;
        private IValueRegisterField wakeEn0;
        private IValueRegisterField wakeEn1;
        private readonly ClockSource[] fc0Sources;
        private readonly Dictionary<string, int> indexByName;
        private readonly IValueRegisterField[] ctrl;
        private readonly IFlagRegisterField[] enable;
        private readonly IValueRegisterField[] ctrlHigh;
        private readonly IValueRegisterField[] div;
        private IValueRegisterField fc0Source;
        private IValueRegisterField fc0Min;
        private IValueRegisterField fc0Max;
        private bool resussed;
        private bool resusEnable;
        private IFlagRegisterField interruptEnable;
        private IFlagRegisterField interruptForce;
        private readonly NVIC[] nvic;
        private readonly List<ClockWatcher> watchers;
        private readonly Dictionary<string, ClockWatcher> watchersByName;
        private bool sysFrequencyKnown;
        private ulong lastSysFrequency;
        private readonly ulong[] gpinFrequency = new ulong[2];
        private readonly bool[] gpinActive = new bool[2];
    }
}
