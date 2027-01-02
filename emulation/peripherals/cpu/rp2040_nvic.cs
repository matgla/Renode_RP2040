/**
 * rp2040_nvic.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.IRQControllers
{
    // Cortex-M0+: 32 lines, 26-31 are not connected, and 2 priority bits
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    public class RP2040NVIC : RpNvicBase
    {
        public RP2040NVIC(IMachine machine, ulong systickFrequency = 50 * 0x800000, byte priorityMask = 0xC0, bool haltSystickOnDeepSleep = true)
            : base(machine, systickFrequency, priorityMask, haltSystickOnDeepSleep, 32)
        {
        }
    }
}
