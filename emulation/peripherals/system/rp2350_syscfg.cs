/**
 * rp2350_syscfg.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.CPU;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // RP2350 has the NMI masks in the EPPB of each core, not here. AUXCTRL is only stored
    public class RP2350SysCfg : RpSysCfgBase
    {
        public RP2350SysCfg(IMachine machine, ulong address, CortexM cpu0, CortexM cpu1, RpPsmBase psm)
            : base(machine, address, cpu0, cpu1, psm)
        {
            DefineProcConfig(0x0).WithReservedBits(2, 30);
            DefineStored(0x4, 0xffffffff, "PROC_IN_SYNC_BYPASS");
            DefineStored(0x8, 0xff00ffff, "PROC_IN_SYNC_BYPASS_HI");
            // SWDO (bit 0) is read only and read 0 with a debugger attached (Q7)
            DefineStored(0xc, 0xe, "DBGFORCE", 0x6);
            DefineMemPowerDown(0x10, 0x1fff);
            DefineStored(0x14, 0xff, "AUXCTRL");
        }
    }
}
