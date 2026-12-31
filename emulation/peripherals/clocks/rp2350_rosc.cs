/**
 * rp2350_rosc.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public class RP2350ROSC : RpRoscBase
    {
        public RP2350ROSC(Machine machine, ulong address) : base(machine, address, rp2350: true)
        {
        }
    }
}
