/**
 * rp2040_timer.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.Timers
{
    // RP2040 has one timer, clocked by the watchdog TICK generator. The common
    // counter, alarms and interrupt registers are in RpTimerBase.
    public class RP2040Timer : RpTimerBase
    {
        public RP2040Timer(Machine machine, ulong address, RP2040Watchdog watchdog)
            : base(machine, address, interruptRegistersOffset: 0x34,
                tickSource: () => watchdog == null ? 1000000UL : watchdog.TickFrequency,
                subscribeToTickChanges: action =>
                {
                    if (watchdog != null)
                    {
                        watchdog.OnTickChange(action);
                    }
                })
        {
        }
    }
}
