/**
 * rp2350_cortex_m.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Peripherals.IRQControllers;
using Antmicro.Renode.Peripherals.Miscellaneous;

namespace Antmicro.Renode.Peripherals.CPU
{
    // Cortex-M33 with the hardwired IDAU of RP2350 (datasheet 10.2.2, Table 943).
    //
    // The bootrom needs it: since stepping A3 every core checks early in the boot, with the TT
    // instruction, that 0x7e00 is Secure in IDAU region 2, and it never gets further otherwise.
    //
    // Renode clears the IDAU together with the rest of the core, so it is configured after
    // every reset.
    public class RP2350CortexM : CortexM
    {
        public RP2350CortexM(string cpuType, IMachine machine, NVIC nvic, [NameAlias("id")] uint cpuId = 0,
            uint? numberOfMPURegions = null, uint? numberOfSAURegions = null)
            : base(cpuType, machine, nvic, cpuId, numberOfMPURegions: numberOfMPURegions, enableTrustZone: true,
                numberOfSAURegions: numberOfSAURegions, numberOfIDAURegions: IdauRegions)
        {
            ConfigureIdau();
        }

        public override void Reset()
        {
            base.Reset();
            SecureDcp.Reset();
            NonSecureDcp.Reset();
            ConfigureIdau();
        }

        // Double coprocessor: one instance for each security state, reset together with the core
        public RP2350DoubleCoprocessor SecureDcp { get; } = new RP2350DoubleCoprocessor();

        public RP2350DoubleCoprocessor NonSecureDcp { get; } = new RP2350DoubleCoprocessor();

        private void ConfigureIdau()
        {
            // Exempt: Arm boot part of the bootrom, APB and AHB peripherals, SIO
            TryAddImplementationDefinedExemptionRegion(0x00000000, 0x000042ff);
            TryAddImplementationDefinedExemptionRegion(0x40000000, 0x5fffffff);
            TryAddImplementationDefinedExemptionRegion(0xd0000000, 0xdfffffff);

            // USB and RISC-V boot. Hardware makes it Non-secure for instruction fetch and Exempt
            // for load and store, Renode has no separate attributes. Both cores can still read
            // it in any state, only TT reports the region, which it does not on hardware.
            SetIDAURegion(1, 0x00004300, 0x00007dff, true, false);
            // Secure gateways of the bootrom, Non-secure callable. The bootrom checks the number.
            SetIDAURegion(2, 0x00007e00, 0x00007fff, true, true);
            // XIP and SRAM, divided by the SAU
            SetIDAURegion(3, 0x10000000, 0x20081fff, true, false);
            IDAUEnabled = true;
        }

        private const uint IdauRegions = 8;
    }
}
