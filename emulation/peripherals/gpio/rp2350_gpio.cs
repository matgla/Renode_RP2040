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
    // IO_BANK0 of RP2350. Register map is laid out for 48 pins (RP2350B) also on RP2350A.
    // The non-secure IRQSUMMARY halves read 0: ACCESSCTRL is not modelled.
    [AllowedTranslations(AllowedTranslation.WordToDoubleWord)]
    public class RP2350GPIO : RpGpioBase
    {
        public RP2350GPIO(IMachine machine, int numberOfPins, int numberOfCores, ulong address)
            : base(machine, numberOfPins, numberOfCores, address, RpGpioFunctionBuilder.BuildForRp2350())
        {
        }

        protected override int OutputOverrideBit => 12;
        protected override int OutputEnableOverrideBit => 14;
        protected override int InterruptRegistersOffset => 0x230;
        protected override int NumberOfInterruptRegisters => 6;
        protected override bool HasInterruptSummary => true;

        protected override DoubleWordRegister CreateStatusRegister(int pinId)
        {
            return new DoubleWordRegister(this)
                .WithReservedBits(0, 9)
                .WithFlag(9, FieldMode.Read,
                    valueProviderCallback: _ => GetOutputToPad(pinId),
                    name: "GPIO" + pinId + "_STATUS_OUTTOPAD")
                .WithReservedBits(10, 3)
                .WithFlag(13, FieldMode.Read,
                    valueProviderCallback: _ => IsPinOutputBeforePadDisable(pinId),
                    name: "GPIO" + pinId + "_STATUS_OETOPAD")
                .WithReservedBits(14, 3)
                .WithFlag(17, FieldMode.Read,
                    valueProviderCallback: _ => GetInputFromPad(pinId),
                    name: "GPIO" + pinId + "_STATUS_INFROMPAD")
                .WithReservedBits(18, 8)
                .WithFlag(26, FieldMode.Read,
                    valueProviderCallback: _ => IsPinInterruptAsserted(pinId),
                    name: "GPIO" + pinId + "_STATUS_IRQTOPROC")
                .WithReservedBits(27, 5);
        }
    }
}
