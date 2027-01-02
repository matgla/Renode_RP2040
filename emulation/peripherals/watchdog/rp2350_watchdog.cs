/**
 * rp2350_watchdog.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.Timers
{
    // RP2350 gets its watchdog tick from the TICKS block. The common watchdog is
    // in RpWatchdogBase.
    public class RP2350Watchdog : RpWatchdogBase
    {
        public RP2350Watchdog(Machine machine, ulong address, IRPClocks clocks, RP2350Ticks ticks)
            : base(machine, address, clocks, ticks, hasTickRegister: false, loadSetClearFault: true)
        {
        }
    }
}
