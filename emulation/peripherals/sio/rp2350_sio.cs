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
        public RP2350SIO(Machine machine, RP2350GPIO gpio, ulong address) : base(machine, address, gpio, 4)
        {
            doorbells = new uint[NumberOfCores];
            DoorbellIRQ = new[] { new GPIO(), new GPIO() };
            DefineCommonRegisters();
            DefineGpioRegisterBlock((long)Registers.GPIO_OUT, 8, GpioRegister.OutLo, "OUT", 0xffffffff);
            DefineGpioRegisterBlock((long)Registers.GPIO_HI_OUT, 8, GpioRegister.OutHi, "OUT", 0xffffffff);
            DefineGpioRegisterBlock((long)Registers.GPIO_OE, 8, GpioRegister.OeLo, "OE", 0xffffffff);
            DefineGpioRegisterBlock((long)Registers.GPIO_HI_OE, 8, GpioRegister.OeHi, "OE", 0xffffffff);
            DefineDoorbellRegisters();

            Registers.PERI_NONSEC.Define(this)
                .WithFlag(0, name: "INTERP0")
                .WithFlag(1, name: "INTERP1")
                .WithReservedBits(2, 3)
                .WithFlag(5, name: "TMDS")
                .WithReservedBits(6, 26);
            Reset();
        }

        public override void Reset()
        {
            gpioHiOut = 0;
            gpioHiOe = 0;
            lock (sync)
            {
                for (var i = 0; i < NumberOfCores; ++i)
                {
                    doorbells[i] = 0;
                }
            }
            base.Reset();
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

        public GPIO Core0FifoIRQ => fifoIrq[0];
        public GPIO Core1FifoIRQ => fifoIrq[1];
        public GPIO Core0DoorbellIRQ => DoorbellIRQ[0];
        public GPIO Core1DoorbellIRQ => DoorbellIRQ[1];

        protected override uint ReadGpioHiOut()
        {
            return gpioHiOut;
        }

        protected override uint ReadGpioHiOe()
        {
            return gpioHiOe;
        }

        protected override void WriteGpioHiOut(GpioOperation operation, uint value)
        {
            // GPIO32-47, USB and QSPI pins, values are kept but don't drive any pin
            gpioHiOut = Apply(gpioHiOut, operation, value);
        }

        protected override void WriteGpioHiOe(GpioOperation operation, uint value)
        {
            gpioHiOe = Apply(gpioHiOe, operation, value);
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
        private readonly GPIO[] DoorbellIRQ;
        private uint gpioHiOut;
        private uint gpioHiOe;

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
