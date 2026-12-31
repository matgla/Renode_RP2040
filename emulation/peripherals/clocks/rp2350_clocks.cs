/**
 * rp2350_clocks.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.IRQControllers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Clock generators of RP2350. The registers and frequencies are in
    // RpClocksBase; this class only passes its clock table, the
    // frequencies of the not modelled oscillators and the DFTCLK registers.
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    public class RP2350Clocks : RpClocksBase
    {
        public RP2350Clocks(Machine machine, RP2040XOSC xosc, RP2040PLL pll, RP2040PLL pllusb, ulong address, NVIC nvic0 = null, NVIC nvic1 = null, RpGpioBase gpio = null, RP2350ROSC rosc = null) : base(machine, xosc, pll, pllusb, address, Clocks, resusOffset: 0x84, en1Mask: 0x7fffffff, fc0Sources: Fc0Sources, nvic0: nvic0, nvic1: nvic1, enabled0ForcedMask: 0x41, hasEnabledStatus: true)
        {
            this.rosc = rosc;
            pll.RegisterClient(NotifyClockChanges);
            pllusb.RegisterClient(NotifyClockChanges);
            xosc.RegisterClient(NotifyClockChanges);
            rosc?.RegisterClient(NotifyClockChanges);
            DefineRegisters();
            DefineDftclkRegisters();
            if (gpio != null)
            {
                this.gpio = gpio;
                gpio.SubscribeOnFunctionChange((_, __) => UpdateGpin());
                gpio.SubscribeOnReset(UpdateGpin);
                gpout = new RpClockOutput[numberOfGPOUTs];
                for (int i = 0; i < numberOfGPOUTs; ++i)
                {
                    var id = i;
                    gpout[i] = new RpClockOutput(machine, gpio, id, () => FrequencyOf("Gpout" + id));
                }
            }
            Reset();
        }

        protected override void OnClockChanged()
        {
            if (gpout == null)
            {
                return;
            }
            for (int i = 0; i < numberOfGPOUTs; ++i)
            {
                gpout[i].Update();
            }
        }

        // DFTCLK_*_CTRL at 0x78-0x80: a 2-bit SRC, stored only.
        private void DefineDftclkRegisters()
        {
            foreach (var (offset, name) in new[] { (0x78, "DFTCLK_XOSC_CTRL"), (0x7c, "DFTCLK_ROSC_CTRL"), (0x80, "DFTCLK_LPOSC_CTRL") })
            {
                RegistersCollection.DefineRegister(offset).WithValueField(0, 2, name: name).WithReservedBits(2, 30);
            }
        }

        public ulong HstxClockFrequency => FrequencyOf("Hstx");

        // 11 MHz at the reset values when no ROSC model is passed
        protected override ulong RoscFrequency => rosc?.Frequency ?? 11000000;

        protected override bool RoscEnabled => rosc?.Enabled ?? true;
        protected override ulong LposcFrequency => 32768;

        // Integer part 0 means 1 << divIntBits, so it depends on the width
        // of the field: ref 256, peri and hstx 4, usb and adc 16, sys and
        // gpout 65536. CLK_SYS_CTRL resets to 0x41 (ROSC through the aux
        // mux), the A3 stepping value; A2 resets it to 0.
        private static ClockGenerator Gpout(int id)
        {
            return new ClockGenerator("Gpout" + id, offset: id * 0xc, sources: null,
                auxSources: new[] { ClockSource.PllSys, ClockSource.Gpin0, ClockSource.Gpin1, ClockSource.PllUsb, ClockSource.PllUsb,
                    ClockSource.Rosc, ClockSource.Xosc, ClockSource.Lposc, ClockSource.Sys, ClockSource.Usb, ClockSource.Adc, ClockSource.Ref,
                    ClockSource.Peri, ClockSource.Hstx },
                ctrlMask: 0x131de0, auxBits: 4, divIntLsb: 16, divIntBits: 16, divFracBits: 16, divZeroValue: 1ul << 16);
        }

        private static readonly ClockGenerator[] Clocks =
        {
            Gpout(0),
            Gpout(1),
            Gpout(2),
            Gpout(3),
            new ClockGenerator("Ref", offset: 0x30, sources: new[] { ClockSource.Rosc, ClockSource.Aux, ClockSource.Xosc, ClockSource.Lposc },
                auxSources: new[] { ClockSource.PllUsb, ClockSource.Gpin0, ClockSource.Gpin1, ClockSource.PllUsb },
                ctrlMask: 0x63, auxBits: 2, srcBits: 2, divIntLsb: 16, divIntBits: 8, divZeroValue: 1ul << 8),
            new ClockGenerator("Sys", offset: 0x3c, sources: new[] { ClockSource.Ref, ClockSource.Aux },
                auxSources: new[] { ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0xe1, auxBits: 3, srcBits: 1, ctrlReset: 0x41, divIntLsb: 16, divIntBits: 16, divFracBits: 16, divZeroValue: 1ul << 16),
            new ClockGenerator("Peri", offset: 0x48, sources: null,
                auxSources: new[] { ClockSource.Sys, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0xce0, auxBits: 3, divIntLsb: 16, divIntBits: 2, divZeroValue: 1ul << 2),
            new ClockGenerator("Hstx", offset: 0x54, sources: null,
                auxSources: new[] { ClockSource.Sys, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0x130ce0, auxBits: 3, divIntLsb: 16, divIntBits: 2, divZeroValue: 1ul << 2),
            new ClockGenerator("Usb", offset: 0x60, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0x130ce0, auxBits: 3, divIntLsb: 16, divIntBits: 4, divZeroValue: 1ul << 4),
            new ClockGenerator("Adc", offset: 0x6c, sources: null,
                auxSources: new[] { ClockSource.PllUsb, ClockSource.PllSys, ClockSource.Rosc, ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1 },
                ctrlMask: 0x130ce0, auxBits: 3, divIntLsb: 16, divIntBits: 4, divZeroValue: 1ul << 4),
        };

        private void UpdateGpin()
        {
            SetGpinActive(0, gpio.GetFunctionBitmask(RpGpioFunction.CLOCK_GPIN0) != 0);
            SetGpinActive(1, gpio.GetFunctionBitmask(RpGpioFunction.CLOCK_GPIN1) != 0);
        }

        private const int numberOfGPOUTs = 4;
        private RpClockOutput[] gpout;
        private RpGpioBase gpio;
        private readonly RP2350ROSC rosc;

        private static readonly ClockSource[] Fc0Sources =
        {
            ClockSource.None, ClockSource.PllSys, ClockSource.PllUsb, ClockSource.Rosc, ClockSource.Rosc,
            ClockSource.Xosc, ClockSource.Gpin0, ClockSource.Gpin1, ClockSource.Ref, ClockSource.Sys,
            ClockSource.Peri, ClockSource.Usb, ClockSource.Adc, ClockSource.Hstx, ClockSource.Lposc,
            ClockSource.None, // OTP_CLK2FC is not modelled
            ClockSource.PllUsb,
        };
    }
}
