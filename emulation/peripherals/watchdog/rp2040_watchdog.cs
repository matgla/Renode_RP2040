/**
 * rp2040_watchdog.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.Timers
{
    // RP2040 has its own TICK generator. The common watchdog is in RpWatchdogBase.
    public class RP2040Watchdog : RpWatchdogBase
    {
        public RP2040Watchdog(Machine machine, ulong address, IRPClocks clocks)
            : base(machine, address, clocks, ticks: null, hasTickRegister: true, loadSetClearFault: false)
        {
        }
    }
}
