/**
 * rp_sysinfo.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Identification of the chip, read only. The values come from the .repl file. A reset of the block changes nothing, it can
    // be read also while it is in reset (Q8 of tests/hardware/sysblocks_questions).
    public abstract class RpSysInfoBase : RpSystemBlock
    {
        protected RpSysInfoBase(IMachine machine, ulong address) : base(machine, address)
        {
        }

        protected void DefineConstant(long offset, uint value, string name)
        {
            RegistersCollection.DefineRegister(offset, value)
                .WithValueField(0, 32, FieldMode.Read, valueProviderCallback: _ => value, name: name);
        }
    }

    // PLATFORM: bit 1 ASIC, bit 0 FPGA. The register table of the datasheet has 0, rp2040js read 2 and the value of GITREF from a
    // chip (src/peripherals/sysinfo.ts)
    public class RP2040SysInfo : RpSysInfoBase
    {
        public RP2040SysInfo(IMachine machine, ulong address, uint chipId, uint platform, uint gitRef) : base(machine, address)
        {
            DefineConstant(0x0, chipId, "CHIP_ID");
            DefineConstant(0x4, platform, "PLATFORM");
            DefineConstant(0x40, gitRef, "GITREF_RP2040");
        }
    }

    // packageSel: 0 is QFN-80 (RP2350B), 1 is QFN-60 (RP2350A). PLATFORM reads 0 on the chip, although the datasheet says that it is
    // always ASIC (Q1)
    public class RP2350SysInfo : RpSysInfoBase
    {
        public RP2350SysInfo(IMachine machine, ulong address, uint chipId, uint packageSel, uint gitRef) : base(machine, address)
        {
            DefineConstant(0x0, chipId, "CHIP_ID");
            DefineConstant(0x4, packageSel & 1, "PACKAGE_SEL");
            DefineConstant(0x8, 0, "PLATFORM");
            DefineConstant(0x14, gitRef, "GITREF_RP2350");
        }
    }
}
