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
using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    public class RP2040PioPins : IPioPins
    {
        public RP2040PioPins(RP2040GPIO gpio, IRPClocks clocks)
        {
            this.gpio = gpio;
            this.clocks = clocks;
        }

        public void Reset()
        {
        }

        public void Attach(IPioBlock pio, int id)
        {
            var source = new Source { Function = id == 0 ? RpGpioFunction.PIO0 : RpGpioFunction.PIO1, Select = 6 + id };
            sources[id] = source;
            for(var i = 0; i < gpio.NumberOfPins; i++)
            {
                var pin = i;
                ((IGPIOWithHooks)gpio.GetGpio(pin)).AddStateChangedHook(level => pio.OnPinChanged(pin, level));
            }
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

        public void Drive(int id, ulong cycle, ulong levels, ulong enables)
        {
            var source = sources[id];
            var changedEnables = enables ^ source.Enables;
            var changed = (levels ^ source.Levels) | changedEnables;
            source.Levels = levels;
            source.Enables = enables;
            while(changed != 0)
            {
                var pin = System.Numerics.BitOperations.TrailingZeroCount(changed);
                changed &= changed - 1;
                if(pin < gpio.NumberOfPins && gpio.functionSelect[pin] == source.Select)
                {
                    DrivePin(source, pin, (changedEnables >> pin & 1) != 0);
                }
            }
            // All pins of this write are set, a parallel receiver can take the value
            if(gpio.OperationDone.IsConnected)
            {
                gpio.OperationDone.Toggle();
            }
            Driven?.Invoke(id, cycle, levels, enables);
        }

        public bool NeedsAllWrites => gpio.OperationDone.IsConnected;

        public event PioDriveHandler Driven;

        public ulong Inputs => gpio.GetGpioStateBitmap();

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
        private readonly Dictionary<int, Source> sources = new Dictionary<int, Source>();

        private class Source
        {
            public RpGpioFunction Function;
            public int Select;
            public ulong Levels, Enables, InvertedEnables, Driven;
        }
    }
}
