/**
 * rp2040_pads.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.GPIOPort
{
    // RP2040 has no isolation latch and uses the GPIO port's pin count.
    public class RP2040Pads : RpPadsBase
    {
        public RP2040Pads(IMachine machine, RpGpioBase gpio, ulong address)
            : base(machine, gpio, address, numberOfPads: 0, hasIsolation: false)
        {
        }
    }
}
