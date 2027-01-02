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
    // PADS_BANK0: 30 GPIO pads and its two SWD pads. RP2040 has no isolation latch.
    public class RP2040Pads : RpPadsBase
    {
        public RP2040Pads(IMachine machine, RpGpioBase gpio, ulong address)
            : base(machine, gpio, address, PadTable)
        {
        }

        private static readonly PadDefinition[] PadTable = CreatePadTable();

        private static PadDefinition[] CreatePadTable()
        {
            var pads = new PadDefinition[32];
            for (var i = 0; i < 30; ++i)
            {
                pads[i] = new PadDefinition(0x4 + i * 4, i, 0x56);
            }
            pads[30] = new PadDefinition(0x7C, -1, 0xDA); // SWCLK
            pads[31] = new PadDefinition(0x80, -1, 0x5A); // SWD
            return pads;
        }
    }
}
