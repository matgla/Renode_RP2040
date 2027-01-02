/**
 * rp2350_eppb.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.IRQControllers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Registers of Raspberry Pi in the private peripheral bus of a Cortex-M33: the NMI masks and SLEEPCTRL (datasheet 3.7.5.1).
    // Every core has its own, they are reset together with the core. Measured with tests/hardware/irq_questions (Q5-Q7).
    //
    // WICENACK follows WICENREQ after one read. SLEEPCTRL does not change how the core sleeps.
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    public class RP2350Eppb : IDoubleWordPeripheral, IKnownSize
    {
        public RP2350Eppb(IMachine machine, RP2350NVIC nvic)
        {
            this.nvic = nvic;
            registers = new DoubleWordRegisterCollection(this);
            registers.DefineRegister(0x0)
                .WithValueField(0, 32, name: "NMI_MASK0",
                    valueProviderCallback: _ => (uint)nvic.NmiMask,
                    writeCallback: (_, value) => nvic.NmiMask = nvic.NmiMask & ~0xfffffffful | value);
            registers.DefineRegister(0x4)
                .WithValueField(0, 20, name: "NMI_MASK1",
                    valueProviderCallback: _ => nvic.NmiMask >> 32,
                    writeCallback: (_, value) => nvic.NmiMask = nvic.NmiMask & 0xffffffff | value << 32)
                .WithReservedBits(20, 12);
            registers.DefineRegister(0x8, 0x2)
                .WithFlag(0, name: "LIGHT_SLEEP")
                .WithFlag(1, out wicRequest, name: "WICENREQ")
                .WithFlag(2, FieldMode.Read, name: "WICENACK", valueProviderCallback: _ =>
                {
                    var value = wicAcknowledge;
                    wicAcknowledge = wicRequest.Value;
                    return value;
                })
                .WithReservedBits(3, 29);
            nvic.CoreReset += Reset;
        }

        public uint ReadDoubleWord(long offset)
        {
            return registers.Read(offset);
        }

        public void WriteDoubleWord(long offset, uint value)
        {
            registers.Write(offset, value);
        }

        public void Reset()
        {
            registers.Reset();
            wicAcknowledge = true;
            nvic.NmiMask = 0;
        }

        public long Size => 0x1000;

        private bool wicAcknowledge = true;
        private readonly IFlagRegisterField wicRequest;
        private readonly DoubleWordRegisterCollection registers;
        private readonly RP2350NVIC nvic;
    }
}
