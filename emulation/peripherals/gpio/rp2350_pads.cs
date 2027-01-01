/**
 * rp2350_pads.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.GPIOPort
{
    // RP2350 has 48 pad registers, including pads without a GPIO in this package,
    // and an isolation latch. The common implementation is in RpPadsBase.
    public class RP2350Pads : RpPadsBase
    {
        public RP2350Pads(IMachine machine, RpGpioBase gpio, ulong address)
            : base(machine, gpio, address, numberOfPads: 48, hasIsolation: true)
        {
        }
    }
}
