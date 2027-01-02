/**
 * rp2350_qspi_gpio.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System.Collections.Generic;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.GPIOPort
{
    // IO_QSPI of RP2350: USB DP, USB DM, SCLK, SS and SD0-SD3. The flash stays
    // connected to the QMI; the levels of SCLK and SD are not simulated.
    [AllowedTranslations(AllowedTranslation.WordToDoubleWord)]
    public class RP2350QspiGPIO : RpGpioBase
    {
        public RP2350QspiGPIO(IMachine machine, int numberOfCores, ulong address)
            : base(machine, 8, numberOfCores, address, RpGpioFunctionBuilder.BuildForRp2350Qspi())
        {
        }

        protected override int OutputOverrideBit => 12;
        protected override int OutputEnableOverrideBit => 14;
        protected override int InterruptRegistersOffset => 0x218;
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

        // IO_QSPI IRQSUMMARY: one secure and one non-secure register per
        // destination, all 8 pins in one word. The non-secure halves read 0.
        protected override void CreateSummaryRegisters(Dictionary<long, DoubleWordRegister> registersMap)
        {
            for (int dest = 0; dest <= numberOfCores; ++dest)
            {
                int c = dest;
                for (int half = 0; half < 2; ++half)
                {
                    bool secure = half == 0;
                    int offset = SummaryRegistersOffset + c * 8 + half * 4;
                    registersMap[offset] = new DoubleWordRegister(this)
                        .WithValueField(0, 32, FieldMode.Read,
                            valueProviderCallback: _ => secure ? BuildSummary(c, 0) : 0,
                            name: "IRQSUMMARY_" + c + "_" + half);
                }
            }
        }
    }
}
