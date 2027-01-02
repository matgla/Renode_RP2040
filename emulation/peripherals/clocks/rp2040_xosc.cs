/**
 * rp2040_xosc.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // RP2040 has an 8-bit COUNT register at 0x1c and only FREQ_RANGE 0xaa0.
    public class RP2040XOSC : RpXoscBase
    {
        public RP2040XOSC(Machine machine, ulong frequency, ulong address)
            : base(machine, frequency, address, countOffset: 0x1c, countWidth: 8, hasExtendedRanges: false)
        {
        }
    }
}
