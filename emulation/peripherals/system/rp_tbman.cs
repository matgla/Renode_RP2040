/**
 * rp_tbman.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Testbench manager. On a real chip it only tells that the platform is an ASIC, also while the block is in reset
    // (Q2 and Q8 of tests/hardware/sysblocks_questions).
    public abstract class RpTbManBase : RpSystemBlock
    {
        protected RpTbManBase(IMachine machine, ulong address) : base(machine, address)
        {
            RegistersCollection.DefineRegister(0x0, Asic)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => Asic, name: "PLATFORM");
        }

        private const uint Asic = 1;
    }

    public class RP2040TbMan : RpTbManBase
    {
        public RP2040TbMan(IMachine machine, ulong address) : base(machine, address)
        {
        }
    }

    public class RP2350TbMan : RpTbManBase
    {
        public RP2350TbMan(IMachine machine, ulong address) : base(machine, address)
        {
        }
    }
}
