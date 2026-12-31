/**
 * rp2040_rosc.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public class RP2040ROSC : RpRoscBase
    {
        public RP2040ROSC(Machine machine, ulong address) : base(machine, address, rp2350: false)
        {
        }
    }
}
