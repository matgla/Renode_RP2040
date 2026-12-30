/**
 * rp2040_pio_pins.cs
 *
 * Copyright (c) 2026 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

//
// Connects a PIO model to the GPIO and clock models of this repository.
//
using System;
using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Time;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public class RP2040PioPins : IPioPins
    {
        public RP2040PioPins(RP2040GPIO gpio, IRPClocks clocks)
        {
            this.gpio = gpio;
            this.clocks = clocks;
            gpio.LevelChanged += OnLevelChanged;
        }

        public void Reset()
        {
        }

        public void Attach(IPioBlock pio, int id)
        {
            var source = new Source { Owner = this, Block = pio, Function = id == 0 ? RpGpioFunction.PIO0 : RpGpioFunction.PIO1, Select = 6 + id };
            if(id >= sources.Length)
            {
                Array.Resize(ref sources, id + 1);
            }
            sources[id] = source;
            blocks.Add(pio);
            gpio.SubscribeOnFunctionChange((pin, function) =>
            {
                if(function == source.Function)
                {
                    DrivePin(source, pin, true);
                }
            });
            gpio.ReevaluatePioActions.Add(steps => pio.RunAhead(steps));
            clocks.OnSystemClockChange(hz => pio.Frequency = hz);
        }

        public void GetSkippedPins(int id, out ulong unwatched, out ulong unconnected)
        {
            unwatched = 0;
            unconnected = 0;
            var source = sources[id];
            if(Driven == null && !operationDoneConnected)
            {
                var readByOthers = 0ul;
                foreach(var block in blocks)
                {
                    readByOthers |= block != source.Block ? block.ReadPins : 0;
                }
                for(var pin = 0; pin < gpio.NumberOfPins; pin++)
                {
                    if(gpio.functionSelect[pin] != source.Select)
                    {
                        unconnected |= 1ul << pin;
                    }
                    else if((readByOthers >> pin & 1) == 0 && !gpio.IsPinWatched(pin))
                    {
                        unwatched |= 1ul << pin;
                    }
                }
            }
            source.Unwatched = unwatched;
        }

        public void Drive(int id, ulong cycle, ulong levels, ulong enables, ulong rose, ulong fell)
        {
            var source = sources[id];
            if((rose | fell) != 0)
            {
                gpio.LatchEdges(rose, fell);
            }
            var changedEnables = enables ^ source.Enables;
            var changed = (levels ^ source.Levels) | changedEnables;
            source.Levels = levels;
            source.Enables = enables;
            // The PIO blocks get all changes made by this write, also those made by devices that respond to it, in one call
            var outerWrite = currentWrite;
            currentWrite = source;
            try
            {
                // Unwatched pins may have changed earlier, a device that reacts to a watched one has to see their new levels
                DrivePins(source, changed & source.Unwatched, changedEnables);
                DrivePins(source, changed & ~source.Unwatched, changedEnables);
                // All pins of this write are set, a parallel receiver can take the value
                if(operationDoneConnected)
                {
                    gpio.OperationDone.Toggle();
                }
            }
            finally
            {
                currentWrite = outerWrite;
                if(outerWrite != source && source.ChangedMask != 0)
                {
                    var changedPins = source.ChangedMask;
                    source.ChangedMask = 0;
                    NotifyBlocks(source.ChangedLevels, changedPins, cycle);
                }
            }
            Driven?.Invoke(id, cycle, levels, enables);
        }

        // Blocks that read pins of each other can be simulated in turns or, less accurately, one after another
        public bool ConnectBlocks { get; set; } = true;

        public void Run(IPioBlock block, TimeInterval now)
        {
            block.Schedule(now);
            if(!ConnectBlocks || !IsDependent(block))
            {
                // Blocks that read the pins of this one follow it, see NotifyBlocks
                block.Run(ulong.MaxValue);
                return;
            }

            var remaining = new List<IPioBlock> { block };
            for(var i = 0; i < remaining.Count; i++)
            {
                foreach(var other in blocks)
                {
                    if(!remaining.Contains(other) && DependsOn(remaining[i], other))
                    {
                        other.Schedule(now);
                        remaining.Add(other);
                    }
                }
            }
            while(remaining.Count > 0)
            {
                var next = remaining.Find(b => !remaining.Exists(other => DependsOn(b, other)));
                if(next == null)
                {
                    RunInTurns(remaining);
                    return;
                }
                remaining.Remove(next);
                var limit = ulong.MaxValue;
                foreach(var other in blocks)
                {
                    // The caller is a device that reacts to the other block, which is not further than that
                    if(other.Executing && DependsOn(next, other))
                    {
                        limit = Math.Min(limit, other.SimulatedCycle + 1);
                    }
                }
                next.Run(limit);
            }
        }

        private bool IsDependent(IPioBlock block)
        {
            foreach(var other in blocks)
            {
                if(DependsOn(block, other))
                {
                    return true;
                }
            }
            return false;
        }

        private bool DependsOn(IPioBlock reader, IPioBlock writer)
        {
            if(reader == writer || reader.ReadPins == 0)
            {
                return false;
            }
            foreach(var source in sources)
            {
                if(source?.Block == writer)
                {
                    for(var pins = reader.ReadPins; pins != 0; pins &= pins - 1)
                    {
                        var pin = System.Numerics.BitOperations.TrailingZeroCount(pins);
                        if(pin < gpio.NumberOfPins && gpio.functionSelect[pin] == source.Select)
                        {
                            return true;
                        }
                    }
                }
            }
            return false;
        }

        // A change made in a cycle is visible for other blocks at the earliest in the next one, so a block can be simulated up to
        // the first cycle in which any other may do something
        private void RunInTurns(List<IPioBlock> connected)
        {
            var started = 0;
            try
            {
                for(; started < connected.Count; started++)
                {
                    if(!connected[started].BeginTurns())
                    {
                        return;
                    }
                }
                while(true)
                {
                    IPioBlock first = null;
                    ulong firstEvent = 0, limit = 0;
                    foreach(var block in connected)
                    {
                        var next = block.NextEvent;
                        if(block.SimulatedCycle < block.ScheduledCycle && (first == null || next < firstEvent))
                        {
                            first = block;
                            firstEvent = next;
                        }
                    }
                    if(first == null)
                    {
                        return;
                    }
                    limit = ulong.MaxValue;
                    foreach(var block in connected)
                    {
                        if(block != first)
                        {
                            var next = block.NextEvent;
                            limit = next == ulong.MaxValue ? limit : Math.Min(limit, next + 1);
                        }
                    }
                    first.RunTurn(limit);
                }
            }
            finally
            {
                while(--started >= 0)
                {
                    connected[started].EndTurns();
                }
            }
        }

        public bool Start()
        {
            // IsConnected takes a lock, too slow for every write
            operationDoneConnected = gpio.OperationDone.IsConnected;
            return operationDoneConnected;
        }

        public event PioDriveHandler Driven;

        public ulong Inputs => gpio.GetGpioStateBitmap();

        private void OnLevelChanged(int pin, bool level)
        {
            var bit = 1ul << pin;
            var write = currentWrite;
            if(write != null && write.Owner == this)
            {
                write.ChangedMask |= bit;
                write.ChangedLevels = level ? write.ChangedLevels | bit : write.ChangedLevels & ~bit;
                return;
            }
            NotifyBlocks(level ? bit : 0, bit, null);
        }

        private void NotifyBlocks(ulong levels, ulong mask, ulong? cycle)
        {
            foreach(var block in blocks)
            {
                block.OnPinsChanged(levels, mask, cycle);
            }
        }

        private void DrivePins(Source source, ulong changed, ulong changedEnables)
        {
            while(changed != 0)
            {
                var pin = System.Numerics.BitOperations.TrailingZeroCount(changed);
                changed &= changed - 1;
                if(pin < gpio.NumberOfPins && gpio.functionSelect[pin] == source.Select)
                {
                    DrivePin(source, pin, (changedEnables >> pin & 1) != 0);
                }
            }
        }

        private void DrivePin(Source source, int pin, bool directionChanged)
        {
            if(directionChanged)
            {
                // OEOVER = 1 inverts the output enable of the PIO (used for open drain, e.g. pio/i2c)
                var enableOverride = gpio.ReadDoubleWord(pin * 8 + 4) >> 12 & 3;
                if(enableOverride == 1)
                {
                    source.InvertedEnables |= 1ul << pin;
                }
                else
                {
                    source.InvertedEnables &= ~(1ul << pin);
                }
            }
            if(((source.Enables ^ source.InvertedEnables) >> pin & 1) != 0)
            {
                source.Driven |= 1ul << pin;
                gpio.WritePin(pin, (source.Levels >> pin & 1) != 0, source.Function, true);
            }
            else if((source.Driven >> pin & 1) != 0)
            {
                // A pin released by the PIO follows its pull. A pin the PIO never drove is left alone, it may be driven from outside
                source.Driven &= ~(1ul << pin);
                if(gpio.GetPullUp(pin) || gpio.GetPullDown(pin))
                {
                    gpio.WritePin(pin, gpio.GetPullUp(pin), source.Function, true);
                }
            }
        }

        private readonly RP2040GPIO gpio;
        private readonly IRPClocks clocks;
        private readonly List<IPioBlock> blocks = new List<IPioBlock>();
        private Source[] sources = new Source[2];
        private bool operationDoneConnected;

        // Write in progress on this thread, every PIO block runs on its own
        [ThreadStatic]
        private static Source currentWrite;

        private class Source
        {
            public RP2040PioPins Owner;
            public IPioBlock Block;
            public RpGpioFunction Function;
            public int Select;
            public ulong Levels, Enables, InvertedEnables, Driven, ChangedLevels, ChangedMask, Unwatched;
        }
    }
}
