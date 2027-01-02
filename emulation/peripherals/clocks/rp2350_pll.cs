/**
 * rp2350_pll.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // RP2350 adds LOCK_N and its interrupt registers. The common PLL is in RpPllBase.
    public class RP2350PLL : RpPllBase
    {
        public RP2350PLL(Machine machine, ulong address)
            : base(machine, address, hasLockInterrupt: true)
        {
        }
    }
}
