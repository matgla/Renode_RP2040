/**
 * PioTurnsTests.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Threading.Tasks;
using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Miscellaneous;
using Antmicro.Renode.Peripherals.Clocks;
using Antmicro.Renode.Time;
using Xunit;

namespace Antmicro.Renode.Tests.Peripherals.Pio
{
    /// <summary>
    /// Two blocks that read pins of each other are simulated in turns by RpPioPins.
    /// </summary>
    [Collection("Renode machine")]
    public class PioTurnsTests : IDisposable
    {
        [Fact]
        public void Block_Ahead_Of_Its_Schedule_Does_Not_Stop_The_Other_One()
        {
            // Cores have different times in a quantum, so each of them schedules the blocks differently. The numbers were
            // seen when both cores reset their PIO: block 0 has done its work, and has an event before the time of block 1
            var first = new FakeBlock { ReadPins = 1 << 2, SimulatedCycle = 475543, ScheduledCycle = 475505 };
            var second = new FakeBlock { ReadPins = 1 << 3, SimulatedCycle = 475545, ScheduledCycle = 475555 };
            var pins = Connect(first, second);

            var run = Task.Run(() => pins.Run(second, TimeInterval.Empty));
            var finished = run.Wait(TimeSpan.FromSeconds(10));
            first.Abandoned = second.Abandoned = true;

            Assert.True(finished, "RunInTurns does not end");
            Assert.Equal(475555ul, second.SimulatedCycle);
            Assert.Equal(475543ul, first.SimulatedCycle);
        }

        [Fact]
        public void Blocks_Do_Not_Pass_Each_Other_By_More_Than_One_Event()
        {
            var first = new FakeBlock { ReadPins = 1 << 2, ScheduledCycle = 100 };
            var second = new FakeBlock { ReadPins = 1 << 3, ScheduledCycle = 100 };
            first.Other = second;
            second.Other = first;
            var pins = Connect(first, second);

            pins.Run(first, TimeInterval.Empty);

            Assert.Equal(100ul, first.SimulatedCycle);
            Assert.Equal(100ul, second.SimulatedCycle);
            Assert.True(first.LargestLead <= 1 && second.LargestLead <= 1);
        }

        public void Dispose()
        {
            machine.Dispose();
        }

        // Block 0 drives GPIO3 and block 1 drives GPIO2
        private RpPioPins Connect(IPioBlock first, IPioBlock second)
        {
            var gpio = new RP2040GPIO(machine, 30, 2, 0x40014000);
            var pins = new RpPioPins(gpio, new MockClocks());
            pins.Attach(first, 0);
            pins.Attach(second, 1);
            gpio.WriteDoubleWord(3 * 8 + 4, 6);
            gpio.WriteDoubleWord(2 * 8 + 4, 7);
            return pins;
        }

        private readonly Machine machine = new Machine();

        // Has an event in every cycle
        private class FakeBlock : IPioBlock
        {
            public ulong ReadPins { get; set; }
            public ulong SimulatedCycle { get; set; }
            public ulong ScheduledCycle { get; set; }
            public FakeBlock Other { get; set; }
            public ulong LargestLead { get; private set; }
            // Ends the thread of a test that failed
            public bool Abandoned { get; set; }
            public ulong NextEvent => Abandoned ? throw new InvalidOperationException("The test has ended") : SimulatedCycle;
            public bool Executing => false;
            public long Frequency { get; set; }

            public void RunTurn(ulong limit)
            {
                Run(limit);
                if (Other != null && SimulatedCycle > Other.SimulatedCycle)
                {
                    LargestLead = Math.Max(LargestLead, SimulatedCycle - Other.SimulatedCycle);
                }
            }

            public void Run(ulong limit) => SimulatedCycle = Math.Max(SimulatedCycle, Math.Min(limit, ScheduledCycle));
            public bool BeginTurns() => true;
            public void EndTurns() { }
            public void Schedule(TimeInterval now) { }
            public void RunAhead(uint steps) { }
            public void OnPinsChanging() { }
            public ulong TimeOf(ulong cycle) => 0;
            public void OnPinsChanged(ulong levels, ulong mask, ulong? cycle) { }
        }
    }
}
