/**
 * rp2350_gpio.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.GPIOPort
{
    // Register layout still follows RP2040 apart from GPIOx_STATUS. Not yet adapted:
    // GPIOx_CTRL OUTOVER/OEOVER moved to bits 12/14, IRQSUMMARY registers at 0x200
    // and INTR0/PROC0_INTE0 at 0x230/0x248.
    [AllowedTranslations(AllowedTranslation.WordToDoubleWord)]
    public class RP2350GPIO : RpGpioBase
    {
        public RP2350GPIO(IMachine machine, int numberOfPins, int numberOfCores, ulong address)
            : base(machine, numberOfPins, numberOfCores, address, RpGpioFunctionBuilder.BuildForRp2350())
        {
        }

        protected override DoubleWordRegister CreateStatusRegister(int pinId)
        {
            return new DoubleWordRegister(this)
                .WithReservedBits(0, 9)
                .WithFlag(9, FieldMode.Read,
                    valueProviderCallback: _ => State[pinId],
                    name: "GPIO" + pinId + "_STATUS_OUTTOPAD")
                .WithReservedBits(10, 3)
                .WithFlag(13, FieldMode.Read,
                    valueProviderCallback: _ => IsPinOutput(pinId),
                    name: "GPIO" + pinId + "_STATUS_OETOPAD")
                .WithReservedBits(14, 3)
                .WithFlag(17, FieldMode.Read,
                    valueProviderCallback: _ => State[pinId],
                    name: "GPIO" + pinId + "_STATUS_INFROMPAD")
                .WithReservedBits(18, 8)
                .WithFlag(26, FieldMode.Read,
                    valueProviderCallback: _ => IRQ1.IsSet || IRQ0.IsSet,
                    name: "GPIO" + pinId + "_STATUS_IRQTOPROC")
                .WithReservedBits(27, 5);
        }
    }
}
