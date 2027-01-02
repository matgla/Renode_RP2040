/**
 * rp2350_resets.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Without a model: HSTX (3), JTAG (8), SHA256 (17), TRNG (25), USBCTRL (28). A reset of SYSINFO (21) and TBMAN (22)
    // changes nothing (Q8 of tests/hardware/sysblocks_questions)
    public class RP2350Resets : RpResetsBase
    {
        public RP2350Resets(IMachine machine, ulong address, IRPClocks clocks, RP2350Watchdog watchdog = null,
            IPeripheral adc = null, IPeripheral busctrl = null, IPeripheral dma = null, IPeripheral i2c0 = null, IPeripheral i2c1 = null, IPeripheral ioBank0 = null, IPeripheral ioQspi = null, IPeripheral padsBank0 = null, IPeripheral padsQspi = null,
            IPeripheral pio0 = null, IPeripheral pio1 = null, IPeripheral pio2 = null, IPeripheral pllSys = null,
            IPeripheral pllUsb = null, IPeripheral pwm = null, IPeripheral spi0 = null, IPeripheral spi1 = null,
            IPeripheral syscfg = null, IPeripheral timer0 = null, IPeripheral timer1 = null, IPeripheral uart0 = null, IPeripheral uart1 = null)
            : base(machine, address, 29, 22, watchdog)
        {
            AddBlock(2, dma);
            AddBlock(0, adc, () => clocks.AdcClockFrequency);
            AddBlock(1, busctrl);
            AddBlock(20, syscfg);
            AddBlock(4, i2c0);
            AddBlock(5, i2c1);
            AddBlock(11, pio0);
            AddBlock(12, pio1);
            AddBlock(13, pio2);
            AddBlock(14, pllSys);
            AddBlock(15, pllUsb);
            AddBlock(16, pwm);
            AddBlock(18, spi0, () => clocks.PeripheralClockFrequency);
            AddBlock(19, spi1, () => clocks.PeripheralClockFrequency);
            AddBlock(23, timer0);
            AddBlock(24, timer1);
            AddBlock(26, uart0, () => clocks.PeripheralClockFrequency);
            AddBlock(27, uart1, () => clocks.PeripheralClockFrequency);
            AddBlock(6, ioBank0);
            AddBlock(7, ioQspi);
            AddBlock(9, padsBank0);
            AddBlock(10, padsQspi);
            clocks.OnPeripheralChange(_ => OnClockChange());
            clocks.OnAdcChange(_ => OnClockChange());
            Reset();
        }
    }
}
