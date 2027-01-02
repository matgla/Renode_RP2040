/**
 * rp2350_uart.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.UART
{
    // The UART is the same on both chips; only its name differs.
    public class RP2350Uart : RpUartBase
    {
        public RP2350Uart(IMachine machine, ulong address, RpGpioBase gpio, int id, IRPClocks clocks)
            : base(machine, address, gpio, id, clocks)
        {
        }
    }
}
