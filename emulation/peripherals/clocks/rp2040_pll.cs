/**
 * rp2040_pll.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // RP2040 has no LOCK_N interrupt. The common PLL is in RpPllBase.
    public class RP2040PLL : RpPllBase
    {
        public RP2040PLL(Machine machine, ulong address)
            : base(machine, address, hasLockInterrupt: false)
        {
        }
    }
}
