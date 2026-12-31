/**
 * rp2040_pwm.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // PWM of RP2040 (datasheet 4.5): 8 slices, the global registers at
    // 0xa0-0xb0, one IRQ line (IRQ 4). The registers, counter and IRQ
    // line are in RpPwmBase.
    public class RP2040PWM : RpPwmBase, INumberedGPIOOutput
    {
        public RP2040PWM(Machine machine, ulong address, RpGpioBase gpio, IRPClocks clocks)
            : base(machine, address, sliceCount: 8, gpio: gpio, clocks: clocks, enOffset: 0xa0, intrOffset: 0xa4, interruptGroups: 1, hasDreq: true)
        {
            DefineInterruptGroup(0, inteOffset: 0xa8, intfOffset: 0xac, intsOffset: 0xb0);
            Connections = new ReadOnlyDictionary<int, IGPIO>(Enumerable.Range(0, 8).ToDictionary(i => i, i => (IGPIO)dreq[i]));
            Reset();
        }

        public GPIO IRQ => irqLines[0];

        // DREQ_PWM_WRAP0-7, one pulse per wrap
        public IReadOnlyDictionary<int, IGPIO> Connections { get; }
    }
}
