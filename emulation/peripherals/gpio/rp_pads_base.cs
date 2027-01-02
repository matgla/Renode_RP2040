/**
 * rp_pads_base.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System.Collections.Generic;
using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Core.Structure.Registers;

namespace Antmicro.Renode.Peripherals.GPIOPort
{

    [AllowedTranslations(AllowedTranslation.WordToDoubleWord)]
    public abstract class RpPadsBase : RP2040PeripheralBase, IBlockResettable, IAccessibleInReset, IKnownSize
    {
        // RP2350: numberOfPads is 48 regardless of package, pads have isolation latch (ISO)
        protected RpPadsBase(IMachine machine, RpGpioBase gpio, ulong address, int numberOfPads, bool hasIsolation) : base(machine, address)
        {
            this.gpio = gpio;
            this.numberOfPads = numberOfPads > 0 ? numberOfPads : gpio.NumberOfPins;
            this.hasIsolation = hasIsolation;
            isolation = new IFlagRegisterField[this.numberOfPads];
            DefineRegisters();
            Reset();
        }

        public override void Reset()
        {
            base.Reset();
            voltageSelect = false;
            PadsVoltage = 3.3;
            // implement
        }

        // ISO is not reset by RESETS, measured on RP2350. The level of a pin that is not driven follows the pull-down.
        public void ResetBlock()
        {
            var isolated = new bool[numberOfPads];
            for (int i = 0; i < numberOfPads; ++i)
            {
                isolated[i] = hasIsolation && isolation[i].Value;
            }
            Reset();
            for (int i = 0; i < numberOfPads; ++i)
            {
                if (hasIsolation)
                {
                    isolation[i].Value = isolated[i];
                }
                if (i < gpio.NumberOfPins)
                {
                    gpio.ForcePinOutputDisable(i, false);
                    gpio.SetPullUp(i, false);
                    // A pull acts when it is turned on
                    gpio.SetPullDown(i, false);
                    gpio.SetPullDown(i, true);
                }
            }
        }

        // RESETS holds the pads in reset: the registers read their reset values and only ISO can be written. Measured on
        // RP2350, its bootrom isolates all pads this way.
        public bool InReset { get; set; }

        public override void WriteDoubleWord(long offset, uint value)
        {
            if (InReset)
            {
                WriteInReset(offset, value);
                return;
            }
            base.WriteDoubleWord(offset, value);
        }

        public override void WriteDoubleWordXor(long offset, uint value)
        {
            if (InReset)
            {
                WriteInReset(offset, RegistersCollection.Read(offset) ^ value);
                return;
            }
            base.WriteDoubleWordXor(offset, value);
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            if (InReset)
            {
                WriteInReset(offset, RegistersCollection.Read(offset) | value);
                return;
            }
            base.WriteDoubleWordSet(offset, value);
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            if (InReset)
            {
                WriteInReset(offset, RegistersCollection.Read(offset) & ~value);
                return;
            }
            base.WriteDoubleWordClear(offset, value);
        }

        public override void WriteByte(long offset, byte value)
        {
            if (InReset)
            {
                WriteInReset(offset & ~3L, value * 0x01010101u);
                return;
            }
            base.WriteByte(offset, value);
        }

        public override void WriteWord(long offset, ushort value)
        {
            if (InReset)
            {
                WriteInReset(offset & ~3L, value * 0x00010001u);
                return;
            }
            base.WriteWord(offset, value);
        }

        private void WriteInReset(long offset, uint value)
        {
            var writable = 0u;
            var pad = offset / 4 - 1;
            if (hasIsolation && pad >= 0 && pad < numberOfPads)
            {
                writable = IsolationBit;
                isolation[pad].Value = (value & IsolationBit) != 0;
            }
            if (((RegistersCollection.Read(offset) ^ value) & ~writable) != 0)
            {
                this.Log(LogLevel.Warning, "Write of 0x{0:X} to offset 0x{1:X} is lost, the pads are in reset", value, offset);
            }
        }

        private void DefineRegisters()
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
                    pad.WithFlag(8, out isolation[i], name: "ISO").WithReservedBits(9, 23);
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

            // base RegistersCollection, so XOR/SET/CLEAR aliases reach these registers too
            foreach (var register in registersMap)
            {
                RegistersCollection.AddRegister(register.Key, register.Value);
            }
        }


        public double PadsVoltage { get; private set; }

        private readonly RpGpioBase gpio;
        private readonly int numberOfPads;
        private readonly bool hasIsolation;
        private readonly IFlagRegisterField[] isolation;
        private const uint IsolationBit = 1u << 8;

        private bool voltageSelect;
    }

}
