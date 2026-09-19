/**
 * rp2040_pads.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System.Collections.Generic;
using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Core.Structure.Registers;

namespace Antmicro.Renode.Peripherals.GPIOPort
{

    [AllowedTranslations(AllowedTranslation.WordToDoubleWord)]
    public class RP2040Pads : RP2040PeripheralBase, IKnownSize
    {
        // RP2350: numberOfPads is 48 regardless of package, pads have isolation latch (ISO)
        public RP2040Pads(IMachine machine, RpGpioBase gpio, ulong address, int numberOfPads = 0, bool hasIsolation = false) : base(machine, address)
        {
            this.gpio = gpio;
            this.numberOfPads = numberOfPads > 0 ? numberOfPads : gpio.NumberOfPins;
            this.hasIsolation = hasIsolation;
            this.registers = CreateRegisters();
            Reset();
        }

        public void Reset()
        {
            voltageSelect = false;
            PadsVoltage = 3.3;
            // implement
        }

        private DoubleWordRegisterCollection CreateRegisters()
        {
            var registersMap = new Dictionary<long, DoubleWordRegister>();
            registersMap[0] = new DoubleWordRegister(this)
                .WithFlag(0, valueProviderCallback: _ => voltageSelect,
                    writeCallback: (_, value) =>
                    {
                        voltageSelect = value;
                        if (value)
                        {
                            PadsVoltage = 1.8;
                        }
                        else
                        {
                            PadsVoltage = 3.3;
                        }
                    }, name: "VOLTAGE_SELECT")
                .WithReservedBits(1, 31);

            for (int p = 0; p < numberOfPads; ++p)
            {
                int i = p;
                var pad = new DoubleWordRegister(this)
                    .WithTaggedFlag("SLEWFAST", 0)
                    .WithTaggedFlag("SCHMITT", 1);
                if (i < gpio.NumberOfPins)
                {
                    pad.WithFlag(2, valueProviderCallback: _ => gpio.GetPullDown(i),
                            writeCallback: (_, value) => gpio.SetPullDown(i, value),
                            name: "PDE")
                        .WithFlag(3, valueProviderCallback: _ => gpio.GetPullUp(i),
                            writeCallback: (_, value) => gpio.SetPullUp(i, value),
                            name: "PUE");
                }
                else
                {
                    // pad without GPIO in this package
                    pad.WithFlag(2, name: "PDE").WithFlag(3, name: "PUE");
                }
                pad.WithValueField(4, 2, name: "DRIVE")
                    .WithTaggedFlag("IE", 6);
                if (i < gpio.NumberOfPins)
                {
                    pad.WithFlag(7, valueProviderCallback: _ => gpio.IsPinOutputForcedDisabled(i),
                        writeCallback: (_, value) => gpio.ForcePinOutputDisable(i, value),
                        name: "OD");
                }
                else
                {
                    pad.WithFlag(7, name: "OD");
                }
                if (hasIsolation)
                {
                    pad.WithFlag(8, name: "ISO").WithReservedBits(9, 23);
                }
                else
                {
                    pad.WithReservedBits(8, 24);
                }
                registersMap[0x4 + i * 4] = pad;
            }


            // SWD pins can be ignored
            // SWCLK
            registersMap[0x4 + numberOfPads * 4] = new DoubleWordRegister(this)
                .WithTaggedFlag("SLEWFAST", 0)
                .WithTaggedFlag("SCHMITT", 1)
                .WithTaggedFlag("PDE", 2)
                .WithTaggedFlag("PUE", 3)
                .WithValueField(4, 2, name: "DRIVE")
                .WithTaggedFlag("IE", 6)
                .WithTaggedFlag("OD", 7)
                .WithReservedBits(8, 24);
            // SWD
            registersMap[0x8 + numberOfPads * 4] = new DoubleWordRegister(this)
                .WithTaggedFlag("SLEWFAST", 0)
                .WithTaggedFlag("SCHMITT", 1)
                .WithTaggedFlag("PDE", 2)
                .WithTaggedFlag("PUE", 3)
                .WithValueField(4, 2, name: "DRIVE")
                .WithTaggedFlag("IE", 6)
                .WithTaggedFlag("OD", 7)
                .WithReservedBits(8, 24);

            return new DoubleWordRegisterCollection(this, registersMap);
        }


        public override uint ReadDoubleWord(long offset)
        {
            return registers.Read(offset);
        }

        public override void WriteDoubleWord(long offset, uint value)
        {
            registers.Write(offset, value);
        }

        public double PadsVoltage { get; private set; }

        private readonly RpGpioBase gpio;
        private readonly int numberOfPads;
        private readonly bool hasIsolation;
        private readonly DoubleWordRegisterCollection registers;

        private bool voltageSelect;
    }

}
