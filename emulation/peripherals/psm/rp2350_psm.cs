/**
 * rp2350_psm.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Power-on state machine of RP2350. The registers are only stored: FRCE_OFF does not
    // stop or reset a core yet, and a watchdog reboot resets everything whatever WDSEL is.
    //
    // The bootrom reads WDSEL after a reboot by the watchdog. Without ROSC or an earlier
    // stage in it the clocks may be dirty, so it reboots once more before it enters BOOTSEL.
    // That is why WDSEL has to survive a reboot by the watchdog. A chip-level reset (POWMAN
    // WDSEL) clears it, measured with tests/hardware/reset_questions.
    public class RP2350PSM : RP2040PeripheralBase
    {
        public RP2350PSM(IMachine machine, ulong address, RP2040Watchdog watchdog) : base(machine, address)
        {
            this.watchdog = watchdog;
            DefineRegisters();
            Reset();
        }

        public override void Reset()
        {
            var keptWdsel = watchdog.IsRebooting && !watchdog.IsChipLevelReboot ? wdsel.Value : 0;
            base.Reset();
            wdsel.Value = keptWdsel;
        }

        // Stages reset by the watchdog
        public uint Wdsel => (uint)wdsel.Value;

        private void DefineRegisters()
        {
            Registers.FRCE_ON.Define(this)
                .WithValueField(0, NumberOfStages, name: "FRCE_ON")
                .WithReservedBits(25, 7);

            Registers.FRCE_OFF.Define(this)
                .WithValueField(0, NumberOfStages, out frceOff, name: "FRCE_OFF")
                .WithReservedBits(25, 7);

            Registers.WDSEL.Define(this)
                .WithValueField(0, NumberOfStages, out wdsel, name: "WDSEL")
                .WithReservedBits(25, 7);

            Registers.DONE.Define(this)
                .WithValueField(0, NumberOfStages, FieldMode.Read,
                    valueProviderCallback: _ => ~frceOff.Value & AllStages, name: "DONE")
                .WithReservedBits(25, 7);
        }

        private readonly RP2040Watchdog watchdog;
        private IValueRegisterField frceOff;
        private IValueRegisterField wdsel;

        // PROC_COLD (bit 0) to PROC1 (bit 24)
        private const int NumberOfStages = 25;
        private const ulong AllStages = (1ul << NumberOfStages) - 1;

        private enum Registers
        {
            FRCE_ON = 0x0,
            FRCE_OFF = 0x4,
            WDSEL = 0x8,
            DONE = 0xc
        }
    }
}
