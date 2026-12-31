/**
 * rp_clock_output.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // One GPOUT generator: a thread that toggles the pins assigned to it at
    // twice the output frequency, so the pin level changes once per half period.
    // The frequency comes from RpClocksBase (CTRL/DIV, fractional divider
    // included); DC50, PHASE and NUDGE are stored in CTRL and only affect the
    // duty cycle, which the average frequency does not model.
    // Pins are a bit mask, set for CLOCK_GPOUTn and cleared for any other
    // function, so a pin that moved to another function is never driven.
    public class RpClockOutput
    {
        public RpClockOutput(IMachine machine, RpGpioBase gpio, int id, Func<ulong> frequency)
        {
            this.machine = machine;
            this.gpio = gpio;
            this.id = id;
            this.function = (RpGpioFunction)((int)RpGpioFunction.CLOCK_GPOUT0 + id);
            this.frequency = frequency;
            gpio.SubscribeOnFunctionChange(OnFunctionChange);
            gpio.SubscribeOnReset(() => pins = 0);
        }

        // Called after every clock change; the thread is restarted only when
        // the frequency actually changes, and stopped at frequency 0.
        public void Update()
        {
            var current = frequency();
            if (current == lastFrequency)
            {
                return;
            }
            lastFrequency = current;
            thread?.Stop();
            if (current == 0)
            {
                return;
            }
            thread ??= machine.ObtainManagedThread(Step, 1, name: "GPOUT" + id);
            thread.Frequency = (uint)current << 1;
            thread.Start();
        }

        private void OnFunctionChange(int pin, RpGpioFunction function)
        {
            if (function == this.function)
            {
                pins |= 1UL << pin;
                level[pin] = false;
            }
            else
            {
                pins &= ~(1UL << pin);
            }
        }

        private void Step()
        {
            for (var pin = 0; pin < 64; ++pin)
            {
                if ((pins & (1UL << pin)) == 0)
                {
                    continue;
                }
                level[pin] = !level[pin];
                gpio.WritePin(pin, level[pin], function);
            }
        }

        private readonly IMachine machine;
        private readonly RpGpioBase gpio;
        private readonly int id;
        private readonly RpGpioFunction function;
        private readonly Func<ulong> frequency;
        private IManagedThread thread;
        private ulong lastFrequency;
        private ulong pins;
        private readonly bool[] level = new bool[64];
    }
}
