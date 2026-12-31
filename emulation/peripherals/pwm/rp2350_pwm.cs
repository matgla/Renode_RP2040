/**
 * rp2350_pwm.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // PWM of RP2350 (datasheet 12.5): 12 slices, the global registers at
    // 0xf0-0x10c, two IRQ lines (IRQ 8 and 9). Slices 8-11 have no pins
    // on this board (GPIO32-47 are not modelled), only registers and
    // interrupts. The registers, counter and IRQ lines are in RpPwmBase.
    public class RP2350PWM : RpPwmBase
    {
        public RP2350PWM(Machine machine, ulong address, RpGpioBase gpio, IRPClocks clocks)
            : base(machine, address, sliceCount: 12, gpio: gpio, clocks: clocks, enOffset: 0xf0, intrOffset: 0xf4, interruptGroups: 2, hasDreq: false)
        {
            DefineInterruptGroup(0, inteOffset: 0xf8, intfOffset: 0xfc, intsOffset: 0x100);
            DefineInterruptGroup(1, inteOffset: 0x104, intfOffset: 0x108, intsOffset: 0x10c);
            Reset();
        }

        public GPIO IRQ0 => irqLines[0];

        public GPIO IRQ1 => irqLines[1];
    }
}
