/**
 * rp2350_adc.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.Analog
{
    // RP2350 has 4 AINSEL bits and 9 RROBIN bits. The common ADC is in RpAdcBase.
    public class RP2350ADC : RpAdcBase
    {
        public RP2350ADC(IMachine machine, IRPClocks clocks, ulong address)
            : base(machine, clocks, address, selectedInputMask: 0xf, roundRobinMask: 0x1ff)
        {
        }
    }
}
