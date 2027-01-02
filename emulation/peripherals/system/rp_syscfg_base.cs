/**
 * rp_syscfg_base.cs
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
    // System configuration shared by RP2040 and RP2350, a chip gives the offsets and the widths.
    //
    // The halted flags of PROC_CONFIG tell that a debugger has halted the core. They stay 0 while the PSM holds the core in reset
    // and while it sleeps (Q3 of tests/hardware/sysblocks_questions). "cpu0 IsHalted true" is such a halt.
    //
    // Everything else is only stored: the input synchronisers, DBGFORCE and MEMPOWERDOWN. A memory that is powered down keeps its
    // contents on the chip, too, but reads 0 (Q4). Here it still works.
    public abstract class RpSysCfgBase : RpSystemBlock
    {
        protected RpSysCfgBase(IMachine machine, ulong address, CortexM cpu0, CortexM cpu1, RpPsmBase psm) : base(machine, address)
        {
            cpus = new[] { cpu0, cpu1 };
            this.psm = psm;
        }

        protected DoubleWordRegister DefineProcConfig(long offset, uint resetValue = 0)
        {
            return RegistersCollection.DefineRegister(offset, resetValue)
                .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => IsHalted(0), name: "PROC0_HALTED")
                .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => IsHalted(1), name: "PROC1_HALTED");
        }

        protected void DefineStored(long offset, uint mask, string name, uint resetValue = 0)
        {
            IValueRegisterField field = null;
            RegistersCollection.DefineRegister(offset, resetValue)
                .WithValueField(0, 32, out field, writeCallback: (_, value) => field.Value = value & mask, name: name);
        }

        protected void DefineMemPowerDown(long offset, uint mask)
        {
            IValueRegisterField field = null;
            RegistersCollection.DefineRegister(offset)
                .WithValueField(0, 32, out field, name: "MEMPOWERDOWN",
                    writeCallback: (_, value) =>
                    {
                        field.Value = value & mask;
                        if (field.Value != 0)
                        {
                            this.Log(LogLevel.Warning, "Memories are powered down (0x{0:X}), but they can still be accessed here", field.Value);
                        }
                    });
        }

        private bool IsHalted(int core)
        {
            return cpus[core].IsHalted && !psm.IsCoreOff(core);
        }

        private readonly CortexM[] cpus;
        private readonly RpPsmBase psm;
    }
}
