/**
 * rp2350_busctrl.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.CPU;
using Antmicro.Renode.Peripherals.DMA;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // BUSCTRL of RP2350 (datasheet 12.15.4). PERFCTR_EN starts all counters. PERFSEL is 4 * port and 0 for upstream stalls,
    // 1 for downstream stalls, 2 for contested accesses, 3 for all.
    public class RP2350BusCtrl : RpBusCtrlBase
    {
        public RP2350BusCtrl(IMachine machine, ulong address, CortexM cpu0, CortexM cpu1, RpDma dma) : base(machine, address, cpu0, cpu1, dma)
        {
            this.address = address;
            RegistersCollection.DefineRegister(EnableOffset)
                .WithFlag(0, out enable, name: "PERFCTR_EN", writeCallback: (previous, value) => OnEnable(previous, value))
                .WithReservedBits(1, 31);
            DefineRegisters(0xc, 7);
            Reset();
        }

        protected override bool Enabled => enable.Value;

        protected override int ApbPort => (int)Port.APB;

        // Of a write that starts the counters and one that stops them only the second is counted (Q6)
        protected override bool IsIgnored(uint address)
        {
            return (address & ~0x3003u) == this.address + EnableOffset;
        }

        protected override BusEvent GetEvent(uint select)
        {
            var port = select / 4;
            var kind = select % 4 == 3 ? EventKind.Access : select % 4 == 2 ? EventKind.None : EventKind.Stall;
            return new BusEvent { Port = (int)port, Kind = port <= (uint)Port.ROM ? kind : EventKind.None };
        }

        protected override int GetPort(uint address, int core)
        {
            switch (address >> 28)
            {
                case 0x0:
                    return (int)Port.ROM;
                case 0x1:
                    // Two banks of the cache, a line has 8 bytes
                    return (int)((address & 8) == 0 ? Port.XIP_MAIN0 : Port.XIP_MAIN1);
                case 0x2:
                    return (int)GetMemoryPort(address);
                case 0x4:
                    return (int)Port.APB;
                case 0x5:
                    return (int)Port.FASTPERI;
                case 0xd:
                    return core == 0 ? (int)Port.SIO_PROC0 : core == 1 ? (int)Port.SIO_PROC1 : -1;
                default:
                    return -1;
            }
        }

        private static Port GetMemoryPort(uint address)
        {
            if (address >= 0x20080000)
            {
                return address >= 0x20081000 ? Port.SRAM9 : Port.SRAM8;
            }
            return (address >= 0x20040000 ? Port.SRAM4 : Port.SRAM0) - (int)(address >> 2 & 3);
        }

        private void OnEnable(bool previous, bool value)
        {
            if (previous)
            {
                // Before the change, the transfers that are due are still counted
                UpdateDma();
                if (!value && sysbus.TryGetCurrentCPU(out _))
                {
                    Count((int)Port.APB, true, 1);
                }
            }
            UpdateCounting();
        }

        private readonly ulong address;
        private readonly IFlagRegisterField enable;

        private const long EnableOffset = 0x8;

        // The order of PERFSEL
        private enum Port
        {
            SIO_PROC1,
            SIO_PROC0,
            APB,
            FASTPERI,
            SRAM9,
            SRAM8,
            SRAM7,
            SRAM6,
            SRAM5,
            SRAM4,
            SRAM3,
            SRAM2,
            SRAM1,
            SRAM0,
            XIP_MAIN1,
            XIP_MAIN0,
            ROM
        }
    }
}
