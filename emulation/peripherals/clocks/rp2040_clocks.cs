/**
 * rp2040_clocks.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.IRQControllers;
using Antmicro.Renode.Peripherals.GPIOPort;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Clock generators of RP2040. The registers and frequencies are in
    // RpClocksBase; this class passes its clock table, the ROSC frequency
    // and the GPOUT threads.
    public class RP2040Clocks : RpClocksBase
    {
        public RP2040Clocks(Machine machine, RP2040XOSC xosc, RP2040ROSC rosc, RP2040PLL pll, RP2040PLL pllusb, NVIC nvic0, NVIC nvic1, ulong address, RP2040GPIO gpio)
            : base(machine, xosc, pll, pllusb, address, Clocks, resusOffset: 0x78, en1Mask: 0x7fff, fc0Sources: Fc0Sources, nvic0: nvic0, nvic1: nvic1, enabled0ForcedMask: 0x11)
        {
            this.rosc = rosc;
            this.gpio = gpio;
            gpio.SubscribeOnFunctionChange((_, __) => UpdateGpin());
            gpio.SubscribeOnReset(UpdateGpin);
            pll.RegisterClient(NotifyClockChanges);
            pllusb.RegisterClient(NotifyClockChanges);
            xosc.RegisterClient(NotifyClockChanges);
            rosc.RegisterClient(NotifyClockChanges);
            DefineRegisters();
            gpout = new RpClockOutput[numberOfGPOUTs];
            for (int i = 0; i < numberOfGPOUTs; ++i)
            {
                var id = i;
                gpout[i] = new RpClockOutput(machine, gpio, id, () => FrequencyOf("Gpout" + id));
            }
            Reset();
        }

        public ulong RtcClockFrequency => FrequencyOf("Rtc");

        public void OnRtcChange(Action<long> action)
        {
            SubscribeToClock("Rtc", action);
        }

        protected override ulong RoscFrequency => rosc.Frequency;

        protected override bool RoscEnabled => rosc.Enabled;

        // No LPOSC source in the RP2040 clock table or FC0 sources.
        protected override ulong LposcFrequency => 0;

        protected override void OnClockChanged()
        {
            for (int i = 0; i < numberOfGPOUTs; ++i)
            {
                gpout[i].Update();
            }
        }

        private static ClockGenerator Gpout(int id)
        {
            return new ClockGenerator("Gpout" + id, offset: id * 0xc, sources: null,
                auxSources: new[] { ClockSource.PllSys, ClockSource.Gpin0, ClockSource.Gpin1, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc,
                    ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Rtc, ClockSource.Ref },
                ctrlMask: 0x131de0, auxBits: 4, divIntLsb: 8, divIntBits: 24, divFracBits: 8);
        }

        private static readonly ClockGenerator[] Clocks =
        {
            Gpout(0),
            Gpout(1),
            Gpout(2),
            Gpout(3),
            new ClockGenerator("Ref", offset: 0x30,
                sources: new[] { ClockSource.Rosc, ClockSource.Aux, ClockSource.Xosc },
                auxSources: new[] { ClockSource.PllUsb, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0x63, auxBits: 2, srcBits: 2, divIntLsb: 8, divIntBits: 2),
            new ClockGenerator("Sys", offset: 0x3c,
                sources: new[] { ClockSource.Ref, ClockSource.Aux },
                auxSources: new[] { ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0xe1, auxBits: 3, srcBits: 1, divIntLsb: 8, divIntBits: 24, divFracBits: 8),
            // no DIV register
            new ClockGenerator("Peri", offset: 0x48, sources: null,
                auxSources: new[] { ClockSource.Sys, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0xce0, auxBits: 3),
            new ClockGenerator("Usb", offset: 0x54, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0x130ce0, auxBits: 3, divIntLsb: 8, divIntBits: 2),
            new ClockGenerator("Adc", offset: 0x60, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0x130ce0, auxBits: 3, divIntLsb: 8, divIntBits: 2),
            new ClockGenerator("Rtc", offset: 0x6c, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0x130ce0, auxBits: 3, divIntLsb: 8, divIntBits: 24, divFracBits: 8),
        };

        private static readonly ClockSource[] Fc0Sources =
        {
            ClockSource.None, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Rosc,
            ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1, ClockSource.Ref, ClockSource.Sys,
            ClockSource.Peri, ClockSource.Usb, ClockSource.Adc, ClockSource.Rtc,
        };

        private void UpdateGpin()
        {
            SetGpinActive(0, gpio.GetFunctionBitmask(RpGpioFunction.CLOCK_GPIN0) != 0);
            SetGpinActive(1, gpio.GetFunctionBitmask(RpGpioFunction.CLOCK_GPIN1) != 0);
        }

        private const int numberOfGPOUTs = 4;
        private RpClockOutput[] gpout;
        private RP2040ROSC rosc;
        private RP2040GPIO gpio;
    }
}
