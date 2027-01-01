/**
 * rp2040_qspi_pads.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.GPIOPort
{
    // PADS_QSPI of RP2040: SCLK, SD0-SD3 and SS. The register order is not
    // the order of the pins in IO_QSPI.
    public class RP2040QspiPads : RpPadsBase
    {
        public RP2040QspiPads(IMachine machine, RP2040QspiGPIO gpio, ulong address)
            : base(machine, gpio, address, PadTable)
        {
        }

        private static readonly PadDefinition[] PadTable =
        {
            new PadDefinition(0x04, 0, 0x56), // SCLK
            new PadDefinition(0x08, 2, 0x52), // SD0
            new PadDefinition(0x0C, 3, 0x52), // SD1
            new PadDefinition(0x10, 4, 0x52), // SD2
            new PadDefinition(0x14, 5, 0x52), // SD3
            new PadDefinition(0x18, 1, 0x5A), // SS
        };
    }
}
