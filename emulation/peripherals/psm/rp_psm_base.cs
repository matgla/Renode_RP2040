/**
 * rp_psm_base.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.IRQControllers;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Power state machine shared by RP2040 and RP2350. The registers are at the
    // same offsets on both chips, a chip gives only the positions of its bits:
    // PROC0 and PROC1, and how many stages there are.
    //
    // FRCE_OFF of a processor: 0 -> 1 halts the core, 1 -> 0 resets it and it
    // starts from the bootrom (vector table 0), with its NVIC reset, too. The
    // SIO FIFOs stay. DONE is the valid bits with FRCE_OFF cleared. Other bits
    // are only stored, and a core that switches itself off stays off.
    public abstract class RpPsmBase : RP2040PeripheralBase, IWatchdogResetSelection
    {
        protected RpPsmBase(IMachine machine, ulong address, int proc0Bit, int proc1Bit, int numberOfStages, CortexM cpu0, CortexM cpu1)
            : base(machine, address)
        {
            procBits = new[] { proc0Bit, proc1Bit };
            cpus = new[] { cpu0, cpu1 };
            this.numberOfStages = numberOfStages;
            allStages = (1ul << numberOfStages) - 1;
            DefineRegisters();
            // Subclasses call Reset(): the one of RP2350 needs its watchdog, which is not set yet
        }

        private void DefineRegisters()
        {
            Registers.FRCE_ON.Define(this)
                .WithValueField(0, numberOfStages, name: "FRCE_ON")
                .WithReservedBits(numberOfStages, 32 - numberOfStages);

            Registers.FRCE_OFF.Define(this)
                .WithValueField(0, numberOfStages, out frceOff,
                    writeCallback: (previous, value) => OnFrceOffChanged(previous, value), name: "FRCE_OFF")
                .WithReservedBits(numberOfStages, 32 - numberOfStages);

            Registers.WDSEL.Define(this)
                .WithValueField(0, numberOfStages, out wdsel, name: "WDSEL")
                .WithReservedBits(numberOfStages, 32 - numberOfStages);

            Registers.DONE.Define(this)
                .WithValueField(0, numberOfStages, FieldMode.Read,
                    valueProviderCallback: _ => allStages & ~frceOff.Value, name: "DONE")
                .WithReservedBits(numberOfStages, 32 - numberOfStages);
        }

        // Held in reset by FRCE_OFF, or released and not started yet
        public bool IsCoreOff(int core)
        {
            return coreOff[core];
        }

        public override void Reset()
        {
            base.Reset();
            System.Array.Clear(coreOff, 0, coreOff.Length);
        }

        private void OnFrceOffChanged(ulong previous, ulong current)
        {
            for (var i = 0; i < cpus.Length; ++i)
            {
                var bit = 1ul << procBits[i];
                if ((previous & bit) == 0 && (current & bit) != 0)
                {
                    coreOff[i] = true;
                    cpus[i].IsHalted = true;
                }
                else if ((previous & bit) != 0 && (current & bit) == 0)
                {
                    ResetCore(i, bit);
                }
            }
        }

        // Reset() waits until the thread of the core has stopped, so it can not be called from an
        // access of a core to the bus. All cores wait in the nearest synced state.
        private void ResetCore(int core, ulong bit)
        {
            var cpu = cpus[core];
            machine.LocalTimeSource.ExecuteInNearestSyncedState(_ =>
            {
                this.Log(LogLevel.Debug, "Resetting {0}", cpu.GetName());
                cpu.VectorTableOffset = 0;
                if (cpu.NVIC is RpNvicBase nvic)
                {
                    nvic.ResetWithCore();
                }
                else
                {
                    cpu.NVIC.Reset();
                }
                cpu.Reset();
                // It can be forced off again before this point
                coreOff[core] = (frceOff.Value & bit) != 0;
                cpu.IsHalted = coreOff[core];
                // Reset() pauses the core, only a reset of the machine starts it again. Without
                // it the time of the whole machine stops.
                cpu.Resume();
            });
        }

        protected IValueRegisterField frceOff;
        protected IValueRegisterField wdsel;

        public bool HasResetSelection => wdsel.Value != 0;

        private readonly CortexM[] cpus;
        private readonly bool[] coreOff = new bool[2];
        private readonly int[] procBits;
        private readonly int numberOfStages;
        private readonly ulong allStages;

        private enum Registers
        {
            FRCE_ON = 0x0,
            FRCE_OFF = 0x4,
            WDSEL = 0x8,
            DONE = 0xc
        }
    }
}
