/**
 * rp2040_syscfg.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.IRQControllers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // The NMI masks follow the datasheet (2.3.2): one register for each core, which a reset of the core keeps. Only a reset of this
    // block clears them
    public class RP2040SysCfg : RpSysCfgBase
    {
        public RP2040SysCfg(IMachine machine, ulong address, CortexM cpu0, CortexM cpu1, RpPsmBase psm)
            : base(machine, address, cpu0, cpu1, psm)
        {
            nvics = new[] { (RpNvicBase)cpu0.NVIC, (RpNvicBase)cpu1.NVIC };
            DefineNmiMask(0x0, 0, "PROC0_NMI_MASK");
            DefineNmiMask(0x4, 1, "PROC1_NMI_MASK");
            DefineProcConfig(0x8, 0x10000000)
                .WithReservedBits(2, 22)
                .WithValueField(24, 4, name: "PROC0_DAP_INSTID")
                .WithValueField(28, 4, name: "PROC1_DAP_INSTID");
            DefineStored(0xc, 0x3fffffff, "PROC_IN_SYNC_BYPASS");
            DefineStored(0x10, 0x3f, "PROC_IN_SYNC_BYPASS_HI");
            // SWDO of both cores (bits 0 and 4) is read only and reads 0, as on RP2350
            DefineStored(0x14, 0xee, "DBGFORCE", 0x66);
            DefineMemPowerDown(0x18, 0xff);
        }

        public override void Reset()
        {
            base.Reset();
            foreach (var nvic in nvics)
            {
                nvic.NmiMask = 0;
            }
        }

        private void DefineNmiMask(long offset, int core, string name)
        {
            RegistersCollection.DefineRegister(offset)
                .WithValueField(0, 32, name: name,
                    valueProviderCallback: _ => nvics[core].NmiMask,
                    writeCallback: (_, value) => nvics[core].NmiMask = value);
        }

        private readonly RpNvicBase[] nvics;
    }
}
