/**
 * rp2040_resets.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Without a model: JTAG (7), USBCTRL (24). A reset of SYSINFO (19) and TBMAN (20) changes nothing
    public class RP2040Resets : RpResetsBase
    {
        public RP2040Resets(IMachine machine, ulong address, RP2040Clocks clocks, RP2040Watchdog watchdog = null,
            IPeripheral adc = null, IPeripheral busctrl = null, IPeripheral dma = null, IPeripheral i2c0 = null, IPeripheral i2c1 = null,
            IPeripheral ioBank0 = null, IPeripheral ioQspi = null, IPeripheral padsBank0 = null, IPeripheral padsQspi = null,
            IPeripheral pio0 = null, IPeripheral pio1 = null, IPeripheral pllSys = null, IPeripheral pllUsb = null,
            IPeripheral pwm = null, IPeripheral rtc = null, IPeripheral spi0 = null, IPeripheral spi1 = null, IPeripheral syscfg = null, IPeripheral timer = null,
            IPeripheral uart0 = null, IPeripheral uart1 = null)
            : base(machine, address, 25, 20, watchdog)
        {
            AddBlock(2, dma);
            AddBlock(0, adc, () => clocks.AdcClockFrequency);
            AddBlock(1, busctrl);
            AddBlock(18, syscfg);
            AddBlock(3, i2c0);
            AddBlock(4, i2c1);
            AddBlock(10, pio0);
            AddBlock(11, pio1);
            AddBlock(12, pllSys);
            AddBlock(13, pllUsb);
            AddBlock(14, pwm);
            AddBlock(15, rtc, () => clocks.RtcClockFrequency);
            AddBlock(16, spi0, () => clocks.PeripheralClockFrequency);
            AddBlock(17, spi1, () => clocks.PeripheralClockFrequency);
            AddBlock(21, timer);
            AddBlock(22, uart0, () => clocks.PeripheralClockFrequency);
            AddBlock(23, uart1, () => clocks.PeripheralClockFrequency);
            AddBlock(5, ioBank0);
            AddBlock(6, ioQspi);
            AddBlock(8, padsBank0);
            AddBlock(9, padsQspi);
            clocks.OnPeripheralChange(_ => OnClockChange());
            clocks.OnAdcChange(_ => OnClockChange());
            clocks.OnRtcChange(_ => OnClockChange());
            Reset();
        }
    }
}
