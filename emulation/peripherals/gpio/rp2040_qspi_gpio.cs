/**
 * rp2040_qspi_gpio.cs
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
    public class RP2040QspiGPIO : RpGpioBase
    {
        public RP2040QspiGPIO(IMachine machine, int numberOfCores, ulong address)
            : base(machine, 6, numberOfCores, address, RpGpioFunctionBuilder.BuildForRp2040Qspi())
        {
        }
    }
}
