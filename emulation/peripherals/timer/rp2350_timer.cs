/**
 * rp2350_timer.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;

namespace Antmicro.Renode.Peripherals.Timers
{
    // RP2350 has two timers. Each one uses its own generator from TICKS;
    // timer0 uses generator 2 and timer1 generator 3. The interrupt block starts
    // at 0x3c because RP2350 has LOCKED and SOURCE before it.
    public class RP2350Timer : RpTimerBase
    {
        public RP2350Timer(Machine machine, ulong address, RP2350Ticks ticks, int tickGenerator)
            : base(machine, address, interruptRegistersOffset: 0x3c,
                tickSource: () => ticks == null
                    ? 1000000UL
                    : ticks.TickFrequency((RP2350Ticks.Generator)tickGenerator),
                subscribeToTickChanges: action =>
                {
                    if (ticks != null)
                    {
                        ticks.OnTickChange((RP2350Ticks.Generator)tickGenerator, action);
                    }
                })
        {
        }
    }
}
