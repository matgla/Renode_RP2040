/**
 * rp2350_spi.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.SPI
{
    // RP2350 releases TX when it is not driven. The common SPI implementation
    // is in RpSpiBase.
    public class RP2350SPI : RpSpiBase
    {
        public RP2350SPI(IMachine machine, RpGpioBase gpio, int id, IRPClocks clocks, ulong address, int chipSelectPin = -1)
            : base(machine, gpio, id, clocks, address, txAlwaysEnabled: false, chipSelectPin: chipSelectPin)
        {
        }
    }
}
