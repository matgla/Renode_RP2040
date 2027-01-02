/**
 * rp2040_syscfg.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.CPU;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // The NMI masks are only stored, no interrupt is routed to the NMI yet
    public class RP2040SysCfg : RpSysCfgBase
    {
        public RP2040SysCfg(IMachine machine, ulong address, CortexM cpu0, CortexM cpu1, RpPsmBase psm)
            : base(machine, address, cpu0, cpu1, psm)
        {
            DefineNmiMask(0x0, "PROC0_NMI_MASK");
            DefineNmiMask(0x4, "PROC1_NMI_MASK");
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

        private void DefineNmiMask(long offset, string name)
        {
            RegistersCollection.DefineRegister(offset)
                .WithValueField(0, 32, name: name, writeCallback: (_, value) =>
                {
                    if (value != 0)
                    {
                        this.Log(LogLevel.Warning, "{0} has no effect, the NMI is not modelled", name);
                    }
                });
        }
    }
}
