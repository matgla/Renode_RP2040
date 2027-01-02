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
        public RP2040SIO(Machine machine, RP2040GPIO gpio, RP2040QspiGPIO gpioQspi, ulong address) : base(machine, address, gpio, 8, anyWriteClearsFifoErrors: false)
        {
            divider = new Divider[NumberOfCores];
            for (var i = 0; i < NumberOfCores; ++i)
            {
                divider[i] = new Divider();
            }
            this.gpioQspi = gpioQspi;
            gpioQspi.SubscribeOnFunctionChange(OnQspiFunctionChange);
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
            gpioQspi.ClearOutputEnableBitset(gpioQspi.GetFunctionBitmask(RpGpioFunction.SIO), RpGpioFunction.SIO);
            gpioQspi.ClearGpioBitset(gpioQspi.GetFunctionBitmask(RpGpioFunction.SIO), RpGpioFunction.SIO);
            for (var i = 0; i < NumberOfCores; ++i)
            {
                divider[i].Reset();
            }
        }

        // A QSPI pin that gets the SIO function takes the stored HI OE and the
        // stored HI OUT level, like the low bank in RpSioBase.
        private void OnQspiFunctionChange(int pin, RpGpioFunction function)
        {
            if (function != RpGpioFunction.SIO || pin >= 6)
            {
                return;
            }
            lock (sync)
            {
                var bit = 1u << pin;
                if ((gpioOe[1] & bit) != 0)
                {
                    gpioQspi.SetOutputEnableBitset(bit, RpGpioFunction.SIO);
                }
                else
                {
                    gpioQspi.ClearOutputEnableBitset(bit, RpGpioFunction.SIO);
                }
                // Also with OE = 0, OEOVER or OE may turn the output on later
                if ((gpioOut[1] & bit) != 0)
                {
                    gpioQspi.SetGpioBitset(bit, RpGpioFunction.SIO);
                }
                else
                {
                    gpioQspi.ClearGpioBitset(bit, RpGpioFunction.SIO);
                }
            }
        }

        public GPIO Core0IRQ => fifoIrq[0];
        public GPIO Core1IRQ => fifoIrq[1];

        // HI GPIO bank: the 6 QSPI pins, 6 bits wide
        protected override uint ReadGpioHiIn()
        {
            return gpioQspi.GetGpioStateBitmap();
        }

        protected override void DriveGpioHiOut(uint setMask, uint clearMask)
        {
            // Only pins with the SIO function are driven, like the low bank;
            // XIP pins (SS, SD0-3, SCLK) keep their own level.
            var sioPins = (uint)gpioQspi.GetFunctionBitmask(RpGpioFunction.SIO);
            // SetGpioBitset signals OperationDone, so it has to be the last one
            gpioQspi.ClearGpioBitset(clearMask & sioPins, RpGpioFunction.SIO);
            gpioQspi.SetGpioBitset(setMask & sioPins, RpGpioFunction.SIO);
        }

        protected override void DriveGpioHiOe(uint setMask, uint clearMask, uint enabledMask)
        {
            gpioQspi.SetOutputEnableBitset(setMask, RpGpioFunction.SIO);
            gpioQspi.ClearOutputEnableBitset(clearMask, RpGpioFunction.SIO);
            // A pin whose OE goes to 1 takes its stored HI OUT level
            var sioPins = (uint)gpioQspi.GetFunctionBitmask(RpGpioFunction.SIO);
            var enabled = enabledMask & sioPins;
            if (enabled != 0)
            {
                gpioQspi.ClearGpioBitset(~gpioOut[1] & enabled, RpGpioFunction.SIO);
                gpioQspi.SetGpioBitset(gpioOut[1] & enabled, RpGpioFunction.SIO);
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
        private readonly RP2040QspiGPIO gpioQspi;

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
