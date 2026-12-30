/**
 * rp2350_ticks.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Timers
{
    // RP2350 tick generators. On RP2040 the single tick generator lives in the watchdog,
    // RP2350 moved it to a separate block with one generator per tick consumer.
    // Each generator divides clk_ref by CYCLES, tick frequency is clk_ref / CYCLES when
    // enabled and 0 otherwise. COUNT counts down the clk_ref cycles remaining
    // before the next tick.
    public class RP2350Ticks : RP2040PeripheralBase
    {
        public RP2350Ticks(IMachine machine, ulong address, IRPClocks clocks) : base(machine, address)
        {
            this.clocks = clocks;
            enable = new IFlagRegisterField[NumberOfGenerators];
            cycles = new IValueRegisterField[NumberOfGenerators];
            subscribers = new List<Action<ulong>>[NumberOfGenerators];
            counters = new LimitTimer[NumberOfGenerators];
            for (var i = 0; i < NumberOfGenerators; ++i)
            {
                var id = i;
                subscribers[i] = new List<Action<ulong>>();
                counters[i] = new LimitTimer(machine.ClockSource, 1, this, ((Generator)i).ToString().ToUpper() + "_COUNT", direction: Direction.Descending, enabled: false, workMode: WorkMode.Periodic, eventEnabled: true, autoUpdate: true);
                counters[i].LimitReached += () => counters[id].Value = counters[id].Limit;
            }
            DefineRegisters();
            clocks.OnRefClockChange(_ => NotifyAll());
        }

        public override void Reset()
        {
            base.Reset();
            foreach (var counter in counters)
            {
                counter.Enabled = false;
                counter.Value = 0;
                counter.Limit = 0;
            }
            NotifyAll();
        }

        public ulong TickFrequency(Generator generator)
        {
            var id = (int)generator;
            if (!enable[id].Value || cycles[id].Value == 0)
            {
                return 0;
            }
            return clocks.ReferenceClockFrequency / cycles[id].Value;
        }

        public void OnTickChange(Generator generator, Action<ulong> action)
        {
            subscribers[(int)generator].Add(action);
        }

        private void DefineRegisters()
        {
            for (var i = 0; i < NumberOfGenerators; ++i)
            {
                var id = i;
                var name = ((Generator)i).ToString().ToUpper();
                RegistersCollection.DefineRegister(i * 0xc)
                    .WithFlag(0, out enable[i], name: name + "_CTRL_ENABLE")
                    .WithFlag(1, FieldMode.Read, valueProviderCallback: _ => enable[id].Value, name: name + "_CTRL_RUNNING")
                    .WithReservedBits(2, 30)
                    .WithWriteCallback((_, __) => Notify(id));
                RegistersCollection.DefineRegister(i * 0xc + 0x4)
                    .WithValueField(0, 9, out cycles[i], name: name + "_CYCLES")
                    .WithReservedBits(9, 23)
                    .WithWriteCallback((_, __) => Notify(id));
                RegistersCollection.DefineRegister(i * 0xc + 0x8)
                    .WithValueField(0, 9, FieldMode.Read, valueProviderCallback: _ => counters[id].Value, name: name + "_COUNT")
                    .WithReservedBits(9, 23);
            }
        }

        private void NotifyAll()
        {
            for (var i = 0; i < NumberOfGenerators; ++i)
            {
                Notify(i);
            }
        }

        private void Notify(int id)
        {
            UpdateCounter(id);
            var frequency = TickFrequency((Generator)id);
            foreach (var subscriber in subscribers[id])
            {
                subscriber(frequency);
            }
        }

        private void UpdateCounter(int id)
        {
            var counter = counters[id];
            var running = enable[id].Value && cycles[id].Value != 0 && clocks.ReferenceClockFrequency != 0;
            if (!running)
            {
                counter.Enabled = false;
                counter.Value = 0;
                return;
            }
            counter.Frequency = clocks.ReferenceClockFrequency;
            counter.Limit = cycles[id].Value;
            if (counter.Value == 0 || counter.Value > counter.Limit)
            {
                counter.Value = counter.Limit;
            }
            counter.Enabled = true;
        }

        private readonly IRPClocks clocks;
        private readonly IFlagRegisterField[] enable;
        private readonly IValueRegisterField[] cycles;
        private readonly LimitTimer[] counters;
        private readonly List<Action<ulong>>[] subscribers;

        private const int NumberOfGenerators = 6;

        public enum Generator
        {
            Proc0,
            Proc1,
            Timer0,
            Timer1,
            Watchdog,
            Riscv,
        }
    }
}
