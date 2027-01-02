/**
 * rp2350_qspi_pads.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.GPIOPort
{
    // PADS_QSPI of RP2350: SCLK, SD0-SD3 and SS. USB DP and USB DM have no pad.
    // The register order is not the order of the pins in IO_QSPI.
    public class RP2350QspiPads : RpPadsBase
    {
        public RP2350QspiPads(IMachine machine, RP2350QspiGPIO gpio, ulong address)
            : base(machine, gpio, address, PadTable)
        {
        }

        private static readonly PadDefinition[] PadTable =
        {
            new PadDefinition(0x04, 2, 0x156, hasIsolation: true), // SCLK
            new PadDefinition(0x08, 4, 0x156, hasIsolation: true), // SD0
            new PadDefinition(0x0C, 5, 0x156, hasIsolation: true), // SD1
            new PadDefinition(0x10, 6, 0x15A, hasIsolation: true), // SD2
            new PadDefinition(0x14, 7, 0x15A, hasIsolation: true), // SD3
            new PadDefinition(0x18, 3, 0x15A, hasIsolation: true), // SS
        };
    }
}
