/**
 * rp2350_timer.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.Timers
{
    // RP2350 has two timers. Each one uses its own generator from TICKS;
    // timer0 uses generator 2 and timer1 generator 3. The interrupt block starts
    // at 0x3c because RP2350 has LOCKED and SOURCE before it.
    //
    // Measured with tests/hardware/id_questions: LOCKED protects only the time (Q8),
    // the datasheet says that it disables write access to the timer. SOURCE selects
    // clk_sys instead of the tick (Q9).
    public class RP2350Timer : RpTimerBase
    {
        public RP2350Timer(Machine machine, ulong address, RP2350Ticks ticks, int tickGenerator, IRPClocks clocks)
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
            this.clocks = clocks;
            RegistersCollection.DefineRegister(LockedOffset)
                // Only a reset clears it
                .WithFlag(0, valueProviderCallback: _ => locked,
                    writeCallback: (_, value) => locked |= value, name: "LOCKED")
                .WithReservedBits(1, 31);
            RegistersCollection.DefineRegister(SourceOffset)
                .WithFlag(0, valueProviderCallback: _ => countSystemClock,
                    writeCallback: (_, value) =>
                    {
                        countSystemClock = value;
                        UpdateCounters();
                    }, name: "CLK_SYS")
                .WithReservedBits(1, 31);
            clocks.OnSystemClockChange(_ =>
            {
                if (countSystemClock)
                {
                    UpdateCounters();
                }
            });
        }

        public override void Reset()
        {
            locked = false;
            countSystemClock = false;
            base.Reset();
        }

        protected override bool TimeIsLocked => locked;

        protected override ulong SelectFrequency(ulong tick)
        {
            return countSystemClock ? clocks.SystemClockFrequency : tick;
        }

        private bool locked;
        private bool countSystemClock;
        private readonly IRPClocks clocks;

        private const long LockedOffset = 0x34;
        private const long SourceOffset = 0x38;
    }
}
