/**
 * rp2040_psm.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.CPU;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Power state machine of RP2040: PROC0 is bit 15, PROC1 bit 16, 17 stages
    public class PSM : RpPsmBase
    {
        public PSM(IMachine machine, ulong address, CortexM cpu0, CortexM cpu1)
            : base(machine, address, 15, 16, 17, cpu0, cpu1)
        {
            Reset();
        }
    }
}
