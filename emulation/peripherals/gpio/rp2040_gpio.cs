/**
 * rp2040_gpio.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.GPIOPort
{
    [AllowedTranslations(AllowedTranslation.WordToDoubleWord)]
    public class RP2040GPIO : RpGpioBase
    {
        public RP2040GPIO(IMachine machine, int numberOfPins, int numberOfCores, ulong address)
            : base(machine, numberOfPins, numberOfCores, address,
                  numberOfPins == 6 ? RpGpioFunctionBuilder.BuildForRp2040Qspi() : RpGpioFunctionBuilder.BuildForRp2040())
        {
        }
    }
}
