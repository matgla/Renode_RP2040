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
    // Cortex-M33: 52 lines, 46-51 are not connected, and 4 priority bits. The MPU and SAU
    // registers are as narrow as in the chip.
    //
    // Since stepping A3 the bootrom writes ones to the reserved bits of MPU_RNR, MPU_RLAR
    // and SAU_RBAR and checks that they read back as zeros. Renode keeps them. The check of
    // the MPU never ends then.
    //
    // The aliases MPU_RBAR_An and MPU_RLAR_An select region (MPU_RNR & ~3) + n. Renode uses
    // them correctly only when MPU_RNR is 0, otherwise the write changes no region of the
    // chip. The bootrom makes flash writable for the MPU through an alias when MPU_RNR is 3,
    // so its cache maintenance ended with a MemManage fault.
    //
    // Secure code reaches the registers of the Non-secure state from 0xe002e000. Two of them
    // differ from Renode:
    // - CP5 of CPACR_NS is always 0
    // - the MPU of the Non-secure state is not enabled. Renode also checks it for calls to the
    //   Secure gateways, where the chip runs the USB code of the bootrom without a fault
    [AllowedTranslations(AllowedTranslation.ByteToDoubleWord | AllowedTranslation.WordToDoubleWord)]
    public class RP2350NVIC : RpNvicBase, IDoubleWordPeripheral
    {
        public RP2350NVIC(IMachine machine, ulong systickFrequency = 50 * 0x800000, byte priorityMask = 0xF0, bool haltSystickOnDeepSleep = true)
            : base(machine, systickFrequency, priorityMask, haltSystickOnDeepSleep, 52)
        {
        }

        // The method of the base class is not virtual, the bus gets here through the interface
        public new void WriteDoubleWord(long offset, uint value)
        {
            if(TryGetAliasedRegion(offset, out var region, out var register))
            {
                var selected = base.ReadDoubleWord(MpuRegionNumber);
                base.WriteDoubleWord(MpuRegionNumber, region);
                WriteDoubleWord(register, value);
                base.WriteDoubleWord(MpuRegionNumber, selected);
                return;
            }

            switch(offset)
            {
            case MpuRegionNumber:
                value &= MpuRegionNumberMask;
                break;
            case MpuRegionLimitAddress:
                value &= ~PrivilegedExecuteNever;
                break;
            case SauRegionBaseAddress:
                value &= SauRegionBaseAddressMask;
                break;
            }
            base.WriteDoubleWord(offset, value);
        }

        public new uint ReadDoubleWord(long offset)
        {
            if(TryGetAliasedRegion(offset, out var region, out var register))
            {
                var selected = base.ReadDoubleWord(MpuRegionNumber);
                base.WriteDoubleWord(MpuRegionNumber, region);
                var value = base.ReadDoubleWord(register);
                base.WriteDoubleWord(MpuRegionNumber, selected);
                return value;
            }
            return base.ReadDoubleWord(offset);
        }

        // The methods of the base class for the region "NonSecure" cannot be replaced, so this one
        // has its own name
        [ConnectionRegion("NonSecureAlias")]
        public void WriteDoubleWordToAlias(long offset, uint value)
        {
            switch(offset)
            {
            case CoprocessorAccessControl:
                value &= ~NonSecureDcpAccess;
                break;
            case MpuControl:
                value &= ~MpuEnable;
                break;
            }
            base.WriteDoubleWordNonSecureAlias(offset, WithoutMissingBits(offset, value));
        }

        [ConnectionRegion("NonSecureAlias")]
        public uint ReadDoubleWordFromAlias(long offset)
        {
            return base.ReadDoubleWordNonSecureAlias(offset);
        }

        private bool TryGetAliasedRegion(long offset, out uint region, out long register)
        {
            region = 0;
            register = 0;
            if(offset < MpuFirstAlias || offset > MpuLastAlias || offset % 4 != 0)
            {
                return false;
            }
            var alias = (uint)(offset - MpuRegionBaseAddress) / 8;
            region = (base.ReadDoubleWord(MpuRegionNumber) & ~3u) + alias;
            register = offset - 8 * alias;
            return true;
        }

        private const long CoprocessorAccessControl = 0xD88;
        private const long MpuControl = 0xD94;
        private const long MpuRegionNumber = 0xD98;
        private const long MpuRegionBaseAddress = 0xD9C;
        private const long MpuRegionLimitAddress = 0xDA0;
        // MPU_RBAR_A1 to MPU_RLAR_A3
        private const long MpuFirstAlias = 0xDA4;
        private const long MpuLastAlias = 0xDB8;
        private const long SauRegionBaseAddress = 0xDDC;
        // CP5 of CPACR
        private const uint NonSecureDcpAccess = 3u << 10;
        private const uint MpuEnable = 1;
        // 8 regions
        private const uint MpuRegionNumberMask = 0x7;
        // PXN, only in Armv8.1-M
        private const uint PrivilegedExecuteNever = 1u << 4;
        private const uint SauRegionBaseAddressMask = ~0x1fu;
    }
}
