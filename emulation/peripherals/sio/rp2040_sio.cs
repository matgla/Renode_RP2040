/**
 * rp2040_sio.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.GPIOPort;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // RP2040 single-cycle IO: dividers and the QSPI GPIO bank, the rest is in RpSioBase.
    public class RP2040SIO : RpSioBase
    {
        public RP2040SIO(Machine machine, RP2040GPIO gpio, RP2040GPIO gpioQspi, ulong address) : base(machine, address, gpio, 8)
        {
            divider = new Divider[NumberOfCores];
            for (var i = 0; i < NumberOfCores; ++i)
            {
                divider[i] = new Divider();
            }
            this.gpioQspi = gpioQspi;
            DefineCommonRegisters();
            DefineGpioRegisterBlock((long)Registers.GPIO_OUT, 4, GpioRegister.OutLo, "OUT", 0x3fffffff);
            DefineGpioRegisterBlock((long)Registers.GPIO_OE, 4, GpioRegister.OeLo, "OE", 0x3fffffff);
            DefineGpioRegisterBlock((long)Registers.GPIO_HI_OUT, 4, GpioRegister.OutHi, "OUT", 0x3f);
            DefineGpioRegisterBlock((long)Registers.GPIO_HI_OE, 4, GpioRegister.OeHi, "OE", 0x3f);
            DefineDividerRegisters();
            Reset();
        }

        public override void Reset()
        {
            base.Reset();
            for (var i = 0; i < NumberOfCores; ++i)
            {
                divider[i].Reset();
            }
        }

        public GPIO Core0IRQ => fifoIrq[0];
        public GPIO Core1IRQ => fifoIrq[1];

        // HI GPIO bank: the 6 QSPI pins, 6 bits wide
        protected override uint ReadGpioHiOut()
        {
            return gpioQspi.GetGpioStateBitmap();
        }

        protected override uint ReadGpioHiIn()
        {
            return gpioQspi.GetGpioStateBitmap();
        }

        protected override uint ReadGpioHiOe()
        {
            return gpioQspi.GetOutputEnableBitmap();
        }

        protected override void WriteGpioHiOut(GpioOperation operation, uint value)
        {
            switch (operation)
            {
                case GpioOperation.Put: gpioQspi.SetGpioBitmap(value, RpGpioFunction.SIO); break;
                case GpioOperation.Xor: gpioQspi.XorGpioBitset(value, RpGpioFunction.SIO); break;
                case GpioOperation.Set: gpioQspi.SetGpioBitset(value, RpGpioFunction.SIO); break;
                case GpioOperation.Clear: gpioQspi.ClearGpioBitset(value, RpGpioFunction.SIO); break;
            }
        }

        protected override void WriteGpioHiOe(GpioOperation operation, uint value)
        {
            switch (operation)
            {
                case GpioOperation.Put: gpioQspi.SetOutputEnableBitmap(value, RpGpioFunction.SIO); break;
                case GpioOperation.Xor: gpioQspi.XorOutputEnableBitset(value, RpGpioFunction.SIO); break;
                case GpioOperation.Set: gpioQspi.SetOutputEnableBitset(value, RpGpioFunction.SIO); break;
                case GpioOperation.Clear: gpioQspi.ClearOutputEnableBitset(value, RpGpioFunction.SIO); break;
            }
        }

        private void DefineDividerRegisters()
        {
            // Dividend and Divisor are one 32-bit register each: the signed or unsigned
            // interpretation follows the last write, so Calculate() takes it as a parameter.
            Registers.DIV_UDIVIDEND.Define(this)
                .WithValueField(0, 32, FieldMode.Write | FieldMode.Read,
                    writeCallback: (_, value) =>
                    {
                        divider[CurrentCore()].Dividend = (uint)value;
                        divider[CurrentCore()].Calculate(false);
                    },
                    valueProviderCallback: _ => divider[CurrentCore()].Dividend,
                    name: "DIV_UDIVIDEND");

            Registers.DIV_UDIVISOR.Define(this)
                .WithValueField(0, 32, FieldMode.Write | FieldMode.Read,
                    writeCallback: (_, value) =>
                    {
                        divider[CurrentCore()].Divisor = (uint)value;
                        divider[CurrentCore()].Calculate(false);
                    },
                    valueProviderCallback: _ => divider[CurrentCore()].Divisor,
                    name: "DIV_UDIVISOR");

            Registers.DIV_SDIVIDEND.Define(this)
                .WithValueField(0, 32, FieldMode.Write | FieldMode.Read,
                    writeCallback: (_, value) =>
                    {
                        divider[CurrentCore()].Dividend = (uint)value;
                        divider[CurrentCore()].Calculate(true);
                    },
                    valueProviderCallback: _ => divider[CurrentCore()].Dividend,
                    name: "DIV_SDIVIDEND");

            Registers.DIV_SDIVISOR.Define(this)
                .WithValueField(0, 32, FieldMode.Write | FieldMode.Read,
                    writeCallback: (_, value) =>
                    {
                        divider[CurrentCore()].Divisor = (uint)value;
                        divider[CurrentCore()].Calculate(true);
                    },
                    valueProviderCallback: _ => divider[CurrentCore()].Divisor,
                    name: "DIV_SDIVISOR");

            Registers.DIV_QUOTIENT.Define(this)
                .WithValueField(0, 32, FieldMode.Write | FieldMode.Read,
                    writeCallback: (_, value) =>
                    {
                        divider[CurrentCore()].Quotient = (uint)value;
                        divider[CurrentCore()].Ready = true;
                        divider[CurrentCore()].Dirty = true;
                    },
                    valueProviderCallback: _ =>
                    {
                        divider[CurrentCore()].Dirty = false;
                        return divider[CurrentCore()].Quotient;
                    }, name: "DIV_QUOTIENT");

            Registers.DIV_REMAINDER.Define(this)
                .WithValueField(0, 32, FieldMode.Write | FieldMode.Read,
                    writeCallback: (_, value) =>
                    {
                        divider[CurrentCore()].Remainder = (uint)value;
                        divider[CurrentCore()].Ready = true;
                        divider[CurrentCore()].Dirty = true;
                    },
                    valueProviderCallback: _ => divider[CurrentCore()].Remainder,
                    name: "DIV_REMAINDER");

            Registers.DIV_CSR.Define(this)
                .WithFlag(0, FieldMode.Read,
                    valueProviderCallback: _ => divider[CurrentCore()].Ready,
                    name: "DIV_CSR_READY")
                .WithFlag(1, FieldMode.Read,
                    valueProviderCallback: _ => divider[CurrentCore()].Dirty,
                    name: "DIV_CSR_DIRTY")
                .WithReservedBits(2, 30);
        }

        private readonly Divider[] divider;
        private readonly RP2040GPIO gpioQspi;

        private enum Registers
        {
            GPIO_OUT = 0x10,
            GPIO_OE = 0x20,
            GPIO_HI_OUT = 0x30,
            GPIO_HI_OE = 0x40,
            DIV_UDIVIDEND = 0x60,
            DIV_UDIVISOR = 0x64,
            DIV_SDIVIDEND = 0x68,
            DIV_SDIVISOR = 0x6c,
            DIV_QUOTIENT = 0x70,
            DIV_REMAINDER = 0x74,
            DIV_CSR = 0x78,
        }
    }
}
