/**
 * rp2040_busctrl.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.DMA;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // BUSCTRL of RP2040 (datasheet 2.1.5). The counters have no common enable, an event counts as soon as it is selected.
    // PERFSEL is 2 * port for contested accesses and 2 * port + 1 for all. SIO is not behind the crossbar.
    public class RP2040BusCtrl : RpBusCtrlBase
    {
        public RP2040BusCtrl(IMachine machine, ulong address, CortexM cpu0, CortexM cpu1, RpDma dma) : base(machine, address, cpu0, cpu1, dma)
        {
            DefineRegisters(0x8, 5);
            Reset();
        }

        protected override bool Enabled => true;

        protected override int ApbPort => (int)Port.APB;

        protected override BusEvent GetEvent(uint select)
        {
            var valid = select / 2 <= (uint)Port.ROM && select % 2 == 1;
            return new BusEvent { Port = (int)(select / 2), Kind = valid ? EventKind.Access : EventKind.None };
        }

        protected override int GetPort(uint address, int core)
        {
            switch (address >> 28)
            {
                case 0x0:
                    return (int)Port.ROM;
                case 0x1:
                    return (int)Port.XIP_MAIN;
                case 0x2:
                    return (int)GetMemoryPort(address);
                case 0x4:
                    return (int)Port.APB;
                case 0x5:
                    return (int)Port.FASTPERI;
                default:
                    return -1;
            }
        }

        private static Port GetMemoryPort(uint address)
        {
            if (address >= 0x21000000)
            {
                return Port.SRAM0 - (int)(address >> 16 & 3); // Without striping
            }
            if (address >= 0x20040000)
            {
                return address >= 0x20041000 ? Port.SRAM5 : Port.SRAM4;
            }
            return Port.SRAM0 - (int)(address >> 2 & 3);
        }

        // The order of PERFSEL
        private enum Port
        {
            APB,
            FASTPERI,
            SRAM5,
            SRAM4,
            SRAM3,
            SRAM2,
            SRAM1,
            SRAM0,
            XIP_MAIN,
            ROM
        }
    }
}
