/**
 * rp2350_sio.cs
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
    // RP2350 single-cycle IO: doorbells and PERI_NONSEC, the rest is in RpSioBase.
    // Not modelled: interpolators, TMDS encoder, RISC-V MTIME/soft IRQ, GPIO32-47 (RP2350B).
    public class RP2350SIO : RpSioBase
    {
        public RP2350SIO(Machine machine, RP2350GPIO gpio, RP2350QspiGPIO gpioQspi, ulong address) : base(machine, address, gpio, 4, anyWriteClearsFifoErrors: true)
        {
            doorbells = new uint[NumberOfCores];
            periNonsec = new uint[NumberOfCores];
            DoorbellIRQ = new[] { new GPIO(), new GPIO() };
            this.gpioQspi = gpioQspi;
            gpioQspi.SubscribeOnFunctionChange(OnQspiFunctionChange);
            DefineCommonRegisters();
            DefineGpioRegisterBlock((long)Registers.GPIO_OUT, 8, GpioRegister.OutLo, "OUT", 0xffffffff);
            DefineGpioRegisterBlock((long)Registers.GPIO_HI_OUT, 8, GpioRegister.OutHi, "OUT", 0xff00ffff);
            DefineGpioRegisterBlock((long)Registers.GPIO_OE, 8, GpioRegister.OeLo, "OE", 0xffffffff);
            DefineGpioRegisterBlock((long)Registers.GPIO_HI_OE, 8, GpioRegister.OeHi, "OE", 0xff00ffff);
            DefineDoorbellRegisters();

            // PERI_NONSEC has no effect on the modelled peripherals: it only selects
            // secure/non-secure access for interpolators and TMDS, which are not modelled.
            // Kept per core, masked to the implemented bits INTERP0, INTERP1 and TMDS.
            Registers.PERI_NONSEC.Define(this)
                .WithValueField(0, 32,
                    writeCallback: (_, value) => periNonsec[CurrentCore()] = (uint)value & 0x23,
                    valueProviderCallback: _ => periNonsec[CurrentCore()],
                    name: "PERI_NONSEC");
            Reset();
        }

        public override void Reset()
        {
            lock (sync)
            {
                for (var i = 0; i < NumberOfCores; ++i)
                {
                    doorbells[i] = 0;
                    periNonsec[i] = 0;
                }
            }
            base.Reset();
            gpioQspi.ClearOutputEnableBitset(gpioQspi.GetFunctionBitmask(RpGpioFunction.SIO), RpGpioFunction.SIO);
            gpioQspi.ClearGpioBitset(gpioQspi.GetFunctionBitmask(RpGpioFunction.SIO), RpGpioFunction.SIO);
        }

        // A QSPI pin that gets the SIO function takes the stored HI OE and the
        // stored HI OUT level, like the low bank in RpSioBase. HI bits 24-31
        // are the QSPI pins 0-7.
        private void OnQspiFunctionChange(int pin, RpGpioFunction function)
        {
            if (function != RpGpioFunction.SIO || pin >= 8)
            {
                return;
            }
            lock (sync)
            {
                var bit = 1u << (24 + pin);
                if ((gpioOe[1] & bit) != 0)
                {
                    gpioQspi.SetOutputEnableBitset(1u << pin, RpGpioFunction.SIO);
                }
                else
                {
                    gpioQspi.ClearOutputEnableBitset(1u << pin, RpGpioFunction.SIO);
                }
                // Also with OE = 0, OEOVER or OE may turn the output on later
                if ((gpioOut[1] & bit) != 0)
                {
                    gpioQspi.SetGpioBitset(1u << pin, RpGpioFunction.SIO);
                }
                else
                {
                    gpioQspi.ClearGpioBitset(1u << pin, RpGpioFunction.SIO);
                }
            }
        }

        public override void WriteDoubleWord(long offset, uint value)
        {
            // Erratum E2: a write to 0x180-0x1fc releases the spinlock 0x80 below,
            // even where there is no register (the doorbell and PERI_NONSEC range).
            if (offset >= 0x180 && offset < 0x200)
            {
                ReleaseSpinlock((int)(offset - 0x180) / 4);
            }
            base.WriteDoubleWord(offset, value);
        }

        // The BOOTSEL button of the board pulls QSPI CSn (SS, pin 3 of gpio_qspi) low through a resistor: the pad, INTR and
        // GPIO_HI_IN see it, an enabled output is stronger. Hold it during a reset to enter the USB boot of the bootrom.
        // A reset does not release it.
        public bool BootselPressed
        {
            get => bootselPressed;
            set
            {
                bootselPressed = value;
                gpioQspi.SetBoardPull(QspiSsPin, value, false);
            }
        }

        public GPIO Core0FifoIRQ => fifoIrq[0];
        public GPIO Core1FifoIRQ => fifoIrq[1];
        public GPIO Core0DoorbellIRQ => DoorbellIRQ[0];
        public GPIO Core1DoorbellIRQ => DoorbellIRQ[1];

        protected override uint ReadGpioHiIn()
        {
            // HI bits 24-31 are the QSPI pins 0-7, after IE and INOVER; the GPIO32-47 part stays 0
            return gpioQspi.GetGpioStateBitmap() << 24;
        }

        protected override void DriveGpioHiOut(uint setMask, uint clearMask)
        {
            // Only pins with the SIO function are driven, like the low bank;
            // XIP pins keep their own level.
            var sioPins = (uint)gpioQspi.GetFunctionBitmask(RpGpioFunction.SIO);
            // SetGpioBitset signals OperationDone, so it has to be the last one
            gpioQspi.ClearGpioBitset((clearMask >> 24) & sioPins, RpGpioFunction.SIO);
            gpioQspi.SetGpioBitset((setMask >> 24) & sioPins, RpGpioFunction.SIO);
        }

        protected override void DriveGpioHiOe(uint setMask, uint clearMask, uint enabledMask)
        {
            gpioQspi.SetOutputEnableBitset(setMask >> 24, RpGpioFunction.SIO);
            gpioQspi.ClearOutputEnableBitset(clearMask >> 24, RpGpioFunction.SIO);
            // A pin whose OE goes to 1 takes its stored HI OUT level
            var sioPins = (uint)gpioQspi.GetFunctionBitmask(RpGpioFunction.SIO);
            var enabled = (enabledMask >> 24) & sioPins;
            if (enabled != 0)
            {
                gpioQspi.ClearGpioBitset(~(gpioOut[1] >> 24) & enabled, RpGpioFunction.SIO);
                gpioQspi.SetGpioBitset((gpioOut[1] >> 24) & enabled, RpGpioFunction.SIO);
            }
        }

        private void DefineDoorbellRegisters()
        {
            // write to OUT rings doorbells of the other core, IN holds doorbells of current core
            Registers.DOORBELL_OUT_SET.Define(this)
                .WithValueField(0, 8, writeCallback: (_, value) => ModifyDoorbells(1 - CurrentCore(), set: (uint)value),
                    valueProviderCallback: _ => doorbells[1 - CurrentCore()], name: "DOORBELL_OUT_SET")
                .WithReservedBits(8, 24);
            Registers.DOORBELL_OUT_CLR.Define(this)
                .WithValueField(0, 8, writeCallback: (_, value) => ModifyDoorbells(1 - CurrentCore(), clear: (uint)value),
                    valueProviderCallback: _ => doorbells[1 - CurrentCore()], name: "DOORBELL_OUT_CLR")
                .WithReservedBits(8, 24);
            Registers.DOORBELL_IN_SET.Define(this)
                .WithValueField(0, 8, writeCallback: (_, value) => ModifyDoorbells(CurrentCore(), set: (uint)value),
                    valueProviderCallback: _ => doorbells[CurrentCore()], name: "DOORBELL_IN_SET")
                .WithReservedBits(8, 24);
            Registers.DOORBELL_IN_CLR.Define(this)
                .WithValueField(0, 8, writeCallback: (_, value) => ModifyDoorbells(CurrentCore(), clear: (uint)value),
                    valueProviderCallback: _ => doorbells[CurrentCore()], name: "DOORBELL_IN_CLR")
                .WithReservedBits(8, 24);
        }

        private void ModifyDoorbells(int core, uint set = 0, uint clear = 0)
        {
            lock (sync)
            {
                doorbells[core] = (doorbells[core] | set) & ~clear;
                UpdateInterrupts(core);
            }
        }

        protected override void UpdateInterrupts(int core)
        {
            base.UpdateInterrupts(core);
            DoorbellIRQ[core].Set(doorbells[core] != 0);
        }

        private readonly uint[] doorbells;
        private readonly uint[] periNonsec;
        private readonly GPIO[] DoorbellIRQ;
        private readonly RP2350QspiGPIO gpioQspi;
        private bool bootselPressed;
        private const int QspiSsPin = 3;

        private enum Registers
        {
            GPIO_OUT = 0x10,
            GPIO_HI_OUT = 0x14,
            GPIO_OE = 0x30,
            GPIO_HI_OE = 0x34,
            DOORBELL_OUT_SET = 0x180,
            DOORBELL_OUT_CLR = 0x184,
            DOORBELL_IN_SET = 0x188,
            DOORBELL_IN_CLR = 0x18c,
            PERI_NONSEC = 0x190,
        }
    }
}
