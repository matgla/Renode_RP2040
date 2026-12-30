/**
 * rp2350_clocks.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Clock generators of RP2350. The registers and frequencies are in
    // RpClocksBase; this class only passes its clock table and the
    // frequencies of the not modelled oscillators.
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    public class RP2350Clocks : RpClocksBase
    {
        public RP2350Clocks(Machine machine, RP2040XOSC xosc, RP2040PLL pll, RP2040PLL pllusb, ulong address) : base(machine, xosc, pll, pllusb, address, Clocks, resusOffset: 0x84, en1Mask: 0x7fffffff, fc0Sources: Fc0Sources, enabled0ForcedMask: 0x41, hasEnabledStatus: true)
        {
            DefineRegisters();
            pll.RegisterClient(NotifyClockChanges);
            pllusb.RegisterClient(NotifyClockChanges);
            xosc.RegisterClient(NotifyClockChanges);
        }

        public ulong HstxClockFrequency => FrequencyOf("Hstx");

        protected override ulong RoscFrequency => 11000000;

        protected override bool RoscEnabled => true;
        protected override ulong LposcFrequency => 32768;

        // DIV is treated as 16.16 fixed point with integer part 0 meaning
        // 2^16 for every clock, and CTRL resets to 0: as before, C18-C20
        // are fixed in step 6
        private static ClockGenerator Gpout(int id)
        {
            return new ClockGenerator("Gpout" + id, offset: id * 0xc, sources: null,
                auxSources: new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.PllUsb,
                    ClockSource.Rosc, ClockSource.Xosc, ClockSource.Lposc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Ref,
                    ClockSource.Peri, ClockSource.Hstx },
                ctrlMask: 0x1fffffff, auxBits: 4, divIntLsb: 16, divIntBits: 16, divFracBits: 16);
        }

        private static readonly ClockGenerator[] Clocks =
        {
            Gpout(0),
            Gpout(1),
            Gpout(2),
            Gpout(3),
            new ClockGenerator("Ref", offset: 0x30, sources: new[] { ClockSource.Rosc, ClockSource.Aux, ClockSource.Xosc, ClockSource.Lposc },
                auxSources: new[] { ClockSource.PllUsb, ClockSource.None, ClockSource.None, ClockSource.PllUsb },
                ctrlMask: 0x1fffffff, auxBits: 2, srcBits: 2, divIntLsb: 16, divIntBits: 16, divFracBits: 16),
            new ClockGenerator("Sys", offset: 0x3c, sources: new[] { ClockSource.Ref, ClockSource.Aux },
                auxSources: new[] { ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc },
                ctrlMask: 0x1fffffff, auxBits: 3, srcBits: 1, divIntLsb: 16, divIntBits: 16, divFracBits: 16),
            new ClockGenerator("Peri", offset: 0x48, sources: null,
                auxSources: new[] { ClockSource.Sys, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc },
                ctrlMask: 0x1fffffff, auxBits: 3, divIntLsb: 16, divIntBits: 16, divFracBits: 16),
            new ClockGenerator("Hstx", offset: 0x54, sources: null,
                auxSources: new[] { ClockSource.Sys, ClockSource.PllSys, ClockSource.PllUsb },
                ctrlMask: 0x1fffffff, auxBits: 3, divIntLsb: 16, divIntBits: 16, divFracBits: 16),
            new ClockGenerator("Usb", offset: 0x60, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc },
                ctrlMask: 0x1fffffff, auxBits: 3, divIntLsb: 16, divIntBits: 16, divFracBits: 16),
            new ClockGenerator("Adc", offset: 0x6c, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc },
                ctrlMask: 0x1fffffff, auxBits: 3, divIntLsb: 16, divIntBits: 16, divFracBits: 16),
        };

        private static readonly ClockSource[] Fc0Sources =
        {
            ClockSource.None, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Rosc,
            ClockSource.Xosc, ClockSource.None, ClockSource.None, ClockSource.Ref, ClockSource.Sys,
            ClockSource.Peri, ClockSource.Usb, ClockSource.Adc, ClockSource.Hstx, ClockSource.Lposc,
        };
    }
}
