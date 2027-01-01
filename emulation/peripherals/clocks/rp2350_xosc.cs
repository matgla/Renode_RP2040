/**
 * rp2350_xosc.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // RP2350 has a 16-bit COUNT register at 0x10 and the extended FREQ_RANGE values.
    public class RP2350XOSC : RpXoscBase
    {
        public RP2350XOSC(Machine machine, ulong frequency, ulong address)
            : base(machine, frequency, address, countOffset: 0x10, countWidth: 16, hasExtendedRanges: true)
        {
        }
    }
}
