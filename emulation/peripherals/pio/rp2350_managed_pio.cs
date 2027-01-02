/**
 * rp2350_managed_pio.cs
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public class RP2350ManagedPio : RpManagedPioBase
    {
        public RP2350ManagedPio(IMachine machine, ulong address, int id, IPioPins pins, long frequency = 150000000)
            : base(machine, address, id, pins, 1, frequency)
        {
        }
    }
}
