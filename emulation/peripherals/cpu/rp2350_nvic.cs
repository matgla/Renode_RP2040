/**
 * rp2350_nvic.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.Bus;

namespace Antmicro.Renode.Peripherals.IRQControllers
{
    // NVIC of Renode with the MPU and SAU registers as narrow as in the Cortex-M33 of RP2350.
    //
    // Since stepping A3 the bootrom writes ones to the reserved bits of MPU_RNR, MPU_RLAR
    // and SAU_RBAR and checks that they read back as zeros. Renode keeps them. The check of
    // the MPU never ends then.
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    public class RP2350NVIC : NVIC, IDoubleWordPeripheral
    {
        public RP2350NVIC(IMachine machine, ulong systickFrequency = 50 * 0x800000, byte priorityMask = 0xFF, bool haltSystickOnDeepSleep = true)
            : base(machine, systickFrequency, priorityMask, haltSystickOnDeepSleep)
        {
        }

        // The method of the base class is not virtual, the bus gets here through the interface
        public new void WriteDoubleWord(long offset, uint value)
        {
            switch(offset)
            {
            case MpuRegionNumber:
                value &= MpuRegionNumberMask;
                break;
            case MpuRegionLimitAddress:
            case MpuRegionLimitAddressAlias1:
            case MpuRegionLimitAddressAlias2:
            case MpuRegionLimitAddressAlias3:
                value &= ~PrivilegedExecuteNever;
                break;
            case SauRegionBaseAddress:
                value &= SauRegionBaseAddressMask;
                break;
            }
            base.WriteDoubleWord(offset, value);
        }

        private const long MpuRegionNumber = 0xD98;
        private const long MpuRegionLimitAddress = 0xDA0;
        private const long MpuRegionLimitAddressAlias1 = 0xDA8;
        private const long MpuRegionLimitAddressAlias2 = 0xDB0;
        private const long MpuRegionLimitAddressAlias3 = 0xDB8;
        private const long SauRegionBaseAddress = 0xDDC;
        // 8 regions
        private const uint MpuRegionNumberMask = 0x7;
        // PXN, only in Armv8.1-M
        private const uint PrivilegedExecuteNever = 1u << 4;
        private const uint SauRegionBaseAddressMask = ~0x1fu;
    }
}
