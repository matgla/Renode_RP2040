/**
 * rp2350_psm.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Power state machine of RP2350: PROC0 is bit 23, PROC1 bit 24, 25 stages.
    // WDSEL survives a reboot by the watchdog, because the bootrom reads it
    // after such a reboot. Without ROSC or an earlier stage in it the clocks
    // may be dirty, so it reboots once more before it enters BOOTSEL. A
    // chip-level reset (POWMAN WDSEL) clears it, measured with
    // tests/hardware/reset_questions.
    public class RP2350PSM : RpPsmBase
    {
        public RP2350PSM(IMachine machine, ulong address, CortexM cpu0, CortexM cpu1, RP2350Watchdog watchdog)
            : base(machine, address, 23, 24, 25, cpu0, cpu1)
        {
            this.watchdog = watchdog;
            watchdog.ResetSelection = this;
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

        private readonly RP2350Watchdog watchdog;
    }
}
