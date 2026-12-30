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
    // and the GPOUT threads, and keeps the resus check of the old model
    // until step 4b moves it to the base.
    public class RP2040Clocks : RpClocksBase
    {
        public RP2040Clocks(Machine machine, RP2040XOSC xosc, RP2040ROSC rosc, RP2040PLL pll, RP2040PLL pllusb, NVIC nvic0, NVIC nvic1, ulong address, RP2040GPIO gpio)
            : base(machine, xosc, pll, pllusb, address, Clocks, resusOffset: 0x78, en1Mask: 0x7fff, fc0Sources: Fc0Sources, nvic0: nvic0, nvic1: nvic1)
        {
            this.rosc = rosc;
            this.gpio = gpio;
            gpio.SubscribeOnFunctionChange(UpdateGpioMapping);
            pll.RegisterClient(NotifyClockChanges);
            pllusb.RegisterClient(NotifyClockChanges);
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

        protected override ulong RoscFrequency => rosc.Frequency;

        // No LPOSC source in the RP2040 clock table or FC0 sources.
        protected override ulong LposcFrequency => 0;

        protected override void OnClockChanged()
        {
            for (int i = 0; i < numberOfGPOUTs; ++i)
            {
                ReconfigureGpout(i);
            }
        }

        protected override void OnResusCtrlWrite(ulong value)
        {
            // As before: any FRCE write sets or clears resussed, CLEAR clears.
            // Step 4b replaces this with the latch behaviour of 2.3.
            if (((value >> 12) & 1) != 0)
            {
                resused = true;
                IRQ.Set(true);
            }
            else
            {
                resused = false;
                if (InterruptEnabled)
                {
                    IRQ.Set(false);
                }
            }
            if (((value >> 16) & 1) != 0)
            {
                resused = false;
            }
            UpdateClockChanges(force: false);
        }

        protected override void CheckResus()
        {
            // As before: only when resus is enabled, clk_sys is on the aux
            // mux and the aux source is stopped, force clk_sys to clk_ref.
            if (resused || !ResusEnabled || ClockSourceValue("Sys") != 1)
            {
                return;
            }
            bool stopped;
            switch (ClockAuxSource("Sys"))
            {
                case 0: stopped = !PllSysEnabled; break;
                case 1: stopped = !PllUsbEnabled; break;
                case 2: stopped = !rosc.Enabled; break;
                case 3: stopped = !XoscEnabled; break;
                default: return; // GPIN inputs are not modelled
            }
            if (!stopped)
            {
                return;
            }
            SetClockSource("Sys", 0);
            resused = true;
            if (InterruptEnabled)
            {
                IRQ.Set(true);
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
            var name = "Gpout" + id;
            if (!IsClockKilled(name))
            {
                if (gpout[id].thread != null && !IsClockEnabled(name))
                {
                    return;
                }
            }
            if (!IsClockEnabled(name))
            {
                return;
            }
            this.Log(LogLevel.Info, "Configuring GPOUT{0} for source {1}", id, ClockAuxSource(name));
            if (gpout[id].thread == null)
            {
                gpout[id].thread = machine.ObtainManagedThread(() => GpoutStep(id), 1, name: "GPOUT" + id);
            }
            gpout[id].thread.Stop();
            if (ClockAuxSource(name) == 1 || ClockAuxSource(name) == 2)
            {
                this.Log(LogLevel.Info, "Setting GPOUT{0} to input pin propagation", id);
                return;
            }
            ulong frequency = FrequencyOf(name);
            this.Log(LogLevel.Info, "Setting GPOUT{0} frequency: {1}", id, frequency);
            gpout[id].thread.Frequency = (uint)frequency << 1;
            gpout[id].thread.Start();
        }

        private void GpoutStep(int id)
        {
            if (gpoutPins[id] != -1)
            {
                this.gpio.TogglePin(gpoutPins[id]);
            }
        }

        private static readonly ClockGenerator[] Clocks =
        {
            new ClockGenerator("Gpout0", 0x00, null, new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Rtc, ClockSource.Ref }, 0x131de0, 0, 0, 5, 4, 8, 24, 8, 65536),
            new ClockGenerator("Gpout1", 0x0c, null, new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Rtc, ClockSource.Ref }, 0x131de0, 0, 0, 5, 4, 8, 24, 8, 65536),
            new ClockGenerator("Gpout2", 0x18, null, new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Rtc, ClockSource.Ref }, 0x131de0, 0, 0, 5, 4, 8, 24, 8, 65536),
            new ClockGenerator("Gpout3", 0x24, null, new[] { ClockSource.PllSys, ClockSource.None, ClockSource.None, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Rtc, ClockSource.Ref }, 0x131de0, 0, 0, 5, 4, 8, 24, 8, 65536),
            new ClockGenerator("Ref", 0x30, new[] { ClockSource.Rosc, ClockSource.Aux, ClockSource.Xosc }, new[] { ClockSource.PllUsb, ClockSource.None, ClockSource.None }, 0x63, 0, 2, 5, 2, 8, 2, 0, 65536),
            new ClockGenerator("Sys", 0x3c, new[] { ClockSource.Ref, ClockSource.Aux }, new[] { ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.None, ClockSource.None }, 0xe1, 0, 1, 5, 3, 8, 24, 8, 65536),
            new ClockGenerator("Peri", 0x48, null, new[] { ClockSource.Sys, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.None, ClockSource.None }, 0xce0, 0, 0, 5, 3, 0, 0, 0, 65536),
            new ClockGenerator("Usb", 0x54, null, new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc, ClockSource.None, ClockSource.None }, 0x130ce0, 0, 0, 5, 3, 8, 2, 0, 65536),
            new ClockGenerator("Adc", 0x60, null, new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc, ClockSource.None, ClockSource.None }, 0x130ce0, 0, 0, 5, 3, 8, 2, 0, 65536),
            new ClockGenerator("Rtc", 0x6c, null, new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc, ClockSource.None, ClockSource.None }, 0x130ce0, 0, 0, 5, 3, 8, 24, 8, 65536),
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
