/**
 * rp2350_i2c.cs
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
    // The implementation is in RpI2cBase. IC_COMP_VERSION is the measured one, the datasheet tells 0x3230312a
    public class RP2350I2C : RpI2cBase
    {
        public RP2350I2C(IMachine machine, RpGpioBase gpio, int id, IRPClocks clocks, ulong address) : base(machine, gpio, id, clocks, address, 0x3230332a)
        {
        }
    }
}
