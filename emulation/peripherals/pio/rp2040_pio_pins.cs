/**
 * rp2040_pio_pins.cs
 *
 * Copyright (c) 2026 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

//
// Connects RP2040ManagedPio to the GPIO and clock models of this repository.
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

        public void Attach(RP2040ManagedPio pio, int id)
        {
            var source = new Source { Function = id == 0 ? RpGpioFunction.PIO0 : RpGpioFunction.PIO1 };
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
                    // The GPIO enables the output on a function change. A pin the PIO doesn't drive keeps its level, it may be driven from outside
                    gpio.SetPinOutput(pin, (source.Enables >> pin & 1) != 0);
                    gpio.WritePin(pin, (source.Levels >> pin & 1) != 0, source.Function);
                }
            });
            gpio.ReevaluatePioActions.Add(steps => pio.RunAhead(steps));
            clocks.OnSystemClockChange(hz => pio.Frequency = hz);
        }

        public void Drive(int id, ulong levels, ulong enables)
        {
            var source = sources[id];
            var changedEnables = enables ^ source.Enables;
            var changed = ((levels ^ source.Levels) | changedEnables) & gpio.GetFunctionBitmask(source.Function);
            source.Levels = levels;
            source.Enables = enables;
            while(changed != 0)
            {
                var pin = System.Numerics.BitOperations.TrailingZeroCount(changed);
                changed &= changed - 1;
                var level = (levels >> pin & 1) != 0;
                if((changedEnables >> pin & 1) != 0)
                {
                    ChangeDirection(source.Function, pin, level, (enables >> pin & 1) != 0);
                }
                else
                {
                    gpio.WritePin(pin, level, source.Function);
                }
            }
            // Tells parallel devices that all pins of this write are up to date. Skipped without a listener, a program can write its pins on every clock
            if(gpio.OperationDone.IsConnected)
            {
                gpio.OperationDone.Toggle();
            }
        }

        public ulong Inputs => gpio.GetGpioStateBitmap();

        // The GPIO applies OUTOVER and OEOVER (inverted for open drain, e.g. pio/i2c), so the effective direction is read back from it
        private void ChangeDirection(RpGpioFunction function, int pin, bool level, bool enable)
        {
            var wasOutput = IsOutput(pin);
            // The new level must not reach a pin that is released, and must be there before a pin becomes an output
            if(wasOutput) gpio.SetPinOutput(pin, enable);
            gpio.WritePin(pin, level, function);
            if(!wasOutput) gpio.SetPinOutput(pin, enable);

            // A pin released by the PIO follows its pull
            if(wasOutput && !IsOutput(pin) && (gpio.GetPullUp(pin) || gpio.GetPullDown(pin)))
            {
                gpio.WritePin(pin, gpio.GetPullUp(pin), function, true);
            }
        }

        private bool IsOutput(int pin) => (gpio.GetOutputEnableBitmap() >> pin & 1) != 0;

        private readonly RP2040GPIO gpio;
        private readonly IRPClocks clocks;
        private readonly Dictionary<int, Source> sources = new Dictionary<int, Source>();

        private class Source
        {
            public RpGpioFunction Function;
            public ulong Levels, Enables;
        }
    }
}
