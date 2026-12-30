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
        public RP2350Clocks(Machine machine, RP2040XOSC xosc, RP2040PLL pll, RP2040PLL pllusb, ulong address) : base(machine, xosc, pll, pllusb, address, Clocks, resusOffset: 0x84, en1Mask: 0x7fffffff, fc0Sources: Fc0Sources, enabled0ForcedMask: 0x41)
        {
            DefineRegisters();
            pll.RegisterClient(NotifyClockChanges);
            pllusb.RegisterClient(NotifyClockChanges);
        }

        public ulong HstxClockFrequency => FrequencyOf("Hstx");

        protected override ulong RoscFrequency => 11000000;

        protected override bool RoscEnabled => true;
        protected override ulong LposcFrequency => 32768;

        // DIV is treated as 16.16 fixed point with integer part 0 meaning
        // 2^16 for every clock, and CTRL resets to 0: as before, C18-C20
        // are fixed in step 6
        private static readonly ClockGenerator[] Clocks =
        {
            new ClockGenerator("Gpout0", 0x00, null, new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Lposc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Ref, ClockSource.Peri, ClockSource.Hstx }, 0x1fffffff, 0, 0, 5, 3, 16, 16, 16, 65536),
            new ClockGenerator("Gpout1", 0x0c, null, new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Lposc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Ref, ClockSource.Peri, ClockSource.Hstx }, 0x1fffffff, 0, 0, 5, 3, 16, 16, 16, 65536),
            new ClockGenerator("Gpout2", 0x18, null, new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Lposc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Ref, ClockSource.Peri, ClockSource.Hstx }, 0x1fffffff, 0, 0, 5, 3, 16, 16, 16, 65536),
            new ClockGenerator("Gpout3", 0x24, null, new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Lposc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Ref, ClockSource.Peri, ClockSource.Hstx }, 0x1fffffff, 0, 0, 5, 3, 16, 16, 16, 65536),
            new ClockGenerator("Ref", 0x30, new[] { ClockSource.Rosc, ClockSource.Aux, ClockSource.Xosc, ClockSource.Lposc }, new[] { ClockSource.PllUsb, ClockSource.None, ClockSource.None, ClockSource.PllUsb }, 0x1fffffff, 0, 2, 5, 2, 16, 16, 16, 65536),
            new ClockGenerator("Sys", 0x3c, new[] { ClockSource.Ref, ClockSource.Aux }, new[] { ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc }, 0x1fffffff, 0, 1, 5, 3, 16, 16, 16, 65536),
            new ClockGenerator("Peri", 0x48, null, new[] { ClockSource.Sys, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc }, 0x1fffffff, 0, 0, 5, 3, 16, 16, 16, 65536),
            new ClockGenerator("Hstx", 0x54, null, new[] { ClockSource.Sys, ClockSource.PllSys, ClockSource.PllUsb }, 0x1fffffff, 0, 0, 5, 3, 16, 16, 16, 65536),
            new ClockGenerator("Usb", 0x60, null, new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc }, 0x1fffffff, 0, 0, 5, 3, 16, 16, 16, 65536),
            new ClockGenerator("Adc", 0x6c, null, new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc }, 0x1fffffff, 0, 0, 5, 3, 16, 16, 16, 65536),
        };

        private static readonly ClockSource[] Fc0Sources =
        {
            ClockSource.None, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Rosc,
            ClockSource.Xosc, ClockSource.None, ClockSource.None, ClockSource.Ref, ClockSource.Sys,
            ClockSource.Peri, ClockSource.Usb, ClockSource.Adc, ClockSource.Hstx, ClockSource.Lposc,
        };
    }
}
