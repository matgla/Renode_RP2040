/**
 * rp2040_i2c.cs
 *
 * Copyright (c) 2027 OyasanBa2 (GitHub: oyasan2-ba2)
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.GPIOPort;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.I2C
{
    // The implementation is in RpI2cBase
    public class RP2040I2C : RpI2cBase
    {
        public RP2040I2C(IMachine machine, RpGpioBase gpio, int id, IRPClocks clocks, ulong address) : base(machine, gpio, id, clocks, address, 0x3230312a)
        {
        }
    }
}
