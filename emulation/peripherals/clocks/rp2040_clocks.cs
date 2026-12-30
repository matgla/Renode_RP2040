/**
 * rp2040_clocks.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using Antmicro.Renode.Core;
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.IRQControllers;
using Antmicro.Renode.Peripherals.GPIOPort;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Clock generators of RP2040. The registers and frequencies are in
    // RpClocksBase; this class passes its clock table, the ROSC frequency
    // and the GPOUT threads.
    public class RP2040Clocks : RpClocksBase
    {
        public RP2040Clocks(Machine machine, RP2040XOSC xosc, RP2040ROSC rosc, RP2040PLL pll, RP2040PLL pllusb, NVIC nvic0, NVIC nvic1, ulong address, RP2040GPIO gpio)
            : base(machine, xosc, pll, pllusb, address, Clocks, resusOffset: 0x78, en1Mask: 0x7fff, fc0Sources: Fc0Sources, nvic0: nvic0, nvic1: nvic1, enabled0ForcedMask: 0x11)
        {
            this.rosc = rosc;
            this.gpio = gpio;
            gpio.SubscribeOnFunctionChange(UpdateGpioMapping);
            pll.RegisterClient(NotifyClockChanges);
            pllusb.RegisterClient(NotifyClockChanges);
            xosc.RegisterClient(NotifyClockChanges);
            rosc.RegisterClient(NotifyClockChanges);
            DefineRegisters();
            gpout = new GPOUTControl[numberOfGPOUTs];
            gpoutPins = new int[numberOfGPOUTs];
            for (int i = 0; i < numberOfGPOUTs; ++i)
            {
                gpoutPins[i] = -1;
            }
            Reset();
        }

        public ulong RtcClockFrequency => FrequencyOf("Rtc");

        public void OnRtcChange(Action<long> action)
        {
            SubscribeToClock("Rtc", action);
        }

        protected override ulong RoscFrequency => rosc.Frequency;

        protected override bool RoscEnabled => rosc.Enabled;

        // No LPOSC source in the RP2040 clock table or FC0 sources.
        protected override ulong LposcFrequency => 0;

        protected override void OnClockChanged()
        {
            for (int i = 0; i < numberOfGPOUTs; ++i)
            {
                ReconfigureGpout(i);
            }
        }

        private void UpdateGpioMapping(int id, RpGpioFunction function)
        {
            this.Log(LogLevel.Info, "Update of GPIO mapping for pin: {0} function: {1}", id, function);
            switch (function)
            {
                case RpGpioFunction.CLOCK_GPOUT0: gpoutPins[0] = id; break;
                case RpGpioFunction.CLOCK_GPOUT1: gpoutPins[1] = id; break;
                case RpGpioFunction.CLOCK_GPOUT2: gpoutPins[2] = id; break;
                case RpGpioFunction.CLOCK_GPOUT3: gpoutPins[3] = id; break;
            }
        }

        private void ReconfigureGpout(int id)
        {
            var thread = gpout[id].thread;
            thread?.Stop();
            // 0 when ENABLE is 0, KILL is 1, or the source is stopped or not modelled (GPIN)
            ulong frequency = FrequencyOf("Gpout" + id);
            if (frequency == 0)
            {
                return;
            }
            if (thread == null)
            {
                thread = machine.ObtainManagedThread(() => GpoutStep(id), 1, name: "GPOUT" + id);
                gpout[id].thread = thread;
            }
            this.Log(LogLevel.Debug, "Setting GPOUT{0} frequency: {1}", id, frequency);
            thread.Frequency = (uint)frequency << 1;
            thread.Start();
        }

        private void GpoutStep(int id)
        {
            if (gpoutPins[id] != -1)
            {
                this.gpio.TogglePin(gpoutPins[id]);
            }
        }

        private static ClockGenerator Gpout(int id)
        {
            return new ClockGenerator("Gpout" + id, offset: id * 0xc, sources: null,
                auxSources: new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc,
                    ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Rtc, ClockSource.Ref },
                ctrlMask: 0x131de0, auxBits: 4, divIntLsb: 8, divIntBits: 24, divFracBits: 8);
        }

        private static readonly ClockGenerator[] Clocks =
        {
            Gpout(0),
            Gpout(1),
            Gpout(2),
            Gpout(3),
            new ClockGenerator("Ref", offset: 0x30,
                sources: new[] { ClockSource.Rosc, ClockSource.Aux, ClockSource.Xosc },
                auxSources: new[] { ClockSource.PllUsb },
                ctrlMask: 0x63, auxBits: 2, srcBits: 2, divIntLsb: 8, divIntBits: 2),
            new ClockGenerator("Sys", offset: 0x3c,
                sources: new[] { ClockSource.Ref, ClockSource.Aux },
                auxSources: new[] { ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc },
                ctrlMask: 0xe1, auxBits: 3, srcBits: 1, divIntLsb: 8, divIntBits: 24, divFracBits: 8),
            // no DIV register
            new ClockGenerator("Peri", offset: 0x48, sources: null,
                auxSources: new[] { ClockSource.Sys, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc },
                ctrlMask: 0xce0, auxBits: 3),
            new ClockGenerator("Usb", offset: 0x54, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc },
                ctrlMask: 0x130ce0, auxBits: 3, divIntLsb: 8, divIntBits: 2),
            new ClockGenerator("Adc", offset: 0x60, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc },
                ctrlMask: 0x130ce0, auxBits: 3, divIntLsb: 8, divIntBits: 2),
            new ClockGenerator("Rtc", offset: 0x6c, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc },
                ctrlMask: 0x130ce0, auxBits: 3, divIntLsb: 8, divIntBits: 24, divFracBits: 8),
        };

        private static readonly ClockSource[] Fc0Sources =
        {
            ClockSource.None, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Rosc,
            ClockSource.Xosc, ClockSource.None, ClockSource.None, ClockSource.Ref, ClockSource.Sys,
            ClockSource.Peri, ClockSource.Usb, ClockSource.Adc, ClockSource.Rtc,
        };

        private const int numberOfGPOUTs = 4;
        private struct GPOUTControl
        {
            public IManagedThread thread;
        }
        private GPOUTControl[] gpout;
        private int[] gpoutPins;
        private RP2040ROSC rosc;
        private RP2040GPIO gpio;
    }
}
