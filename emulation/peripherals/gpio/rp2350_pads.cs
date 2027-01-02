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
    // PADS_BANK0 has 48 pads also on RP2350A. Pads 30-47 and SWD have no GPIO.
    public class RP2350Pads : RpPadsBase
    {
        public RP2350Pads(IMachine machine, RpGpioBase gpio, ulong address)
            : base(machine, gpio, address, PadTable)
        {
        }

        private static readonly PadDefinition[] PadTable = CreatePadTable();

        private static PadDefinition[] CreatePadTable()
        {
            var pads = new PadDefinition[50];
            for (var i = 0; i < 48; ++i)
            {
                pads[i] = new PadDefinition(0x4 + i * 4, i < 30 ? i : -1, 0x116, hasIsolation: true);
            }
            pads[48] = new PadDefinition(0xC4, -1, 0x5A); // SWCLK
            pads[49] = new PadDefinition(0xC8, -1, 0x5A); // SWD
            return pads;
        }
    }
}
