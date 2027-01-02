/**
 * rp2040_adc.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.Analog
{
    // RP2040 has 3 AINSEL bits and 5 RROBIN bits. The common ADC is in RpAdcBase.
    public class RP2040ADC : RpAdcBase
    {
        public RP2040ADC(IMachine machine, IRPClocks clocks, ulong address)
            : base(machine, clocks, address, selectedInputMask: 0x7, roundRobinMask: 0x1f)
        {
        }
    }
}
