/**
 * rp2040_vreg_chip_reset.cs
 *
 * Copyright (c) 2027 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Voltage regulator, brown-out detector and the reason of the last reset of RP2040 (datasheet 2.10 and 2.12). The voltages
    // are only stored. Nothing of it was measured, the rig has no RP2040.
    //
    // CHIP_RESET keeps the source of the last reset of the whole chip. Loading and "machine Reset" are a power-on reset, PressRun
    // is the RUN pin and RescueReset the Rescue Debug Port. A reboot by the watchdog goes through the power-on state machine,
    // which does not change CHIP_RESET (2.13.2). It has its own REASON.
    public class RP2040VregAndChipReset : RpSystemBlock
    {
        public RP2040VregAndChipReset(IMachine machine, ulong address, RP2040Watchdog watchdog) : base(machine, address)
        {
            this.machine = machine;
            this.watchdog = watchdog;
            DefineRegisters();
            Reset();
        }

        public override void Reset()
        {
            base.Reset();
            if (watchdog.IsRebooting)
            {
                return;
            }
            source = nextSource;
            restartFlag = nextSource == Source.PsmRestart;
            nextSource = Source.PowerOn;
        }

        // Resets the chip as a low level on the RUN pin does
        public void PressRun()
        {
            ResetChip(Source.Run);
        }

        // Resets the chip as the Rescue Debug Port does. The bootrom stops then, until a debugger clears PSM_RESTART_FLAG
        public void RescueReset()
        {
            ResetChip(Source.PsmRestart);
        }

        protected override uint WriteOneToClearMask(long offset)
        {
            return offset == ChipResetOffset ? RestartFlagBit : 0;
        }

        private void ResetChip(Source reason)
        {
            nextSource = reason;
            machine.Reset();
        }

        private void DefineRegisters()
        {
            RegistersCollection.DefineRegister(0x0, 0xb1)
                .WithFlag(0, out enabled, name: "EN")
                .WithFlag(1, out highImpedance, name: "HIZ")
                .WithReservedBits(2, 2)
                .WithValueField(4, 4, name: "VSEL")
                .WithReservedBits(8, 4)
                .WithFlag(12, FieldMode.Read, valueProviderCallback: _ => enabled.Value && !highImpedance.Value, name: "ROK")
                .WithReservedBits(13, 19);
            RegistersCollection.DefineRegister(0x4, 0x91)
                .WithFlag(0, name: "EN")
                .WithReservedBits(1, 3)
                .WithValueField(4, 4, name: "VSEL")
                .WithReservedBits(8, 24);
            RegistersCollection.DefineRegister(ChipResetOffset)
                .WithReservedBits(0, 8)
                .WithFlag(8, FieldMode.Read, valueProviderCallback: _ => source == Source.PowerOn, name: "HAD_POR")
                .WithReservedBits(9, 7)
                .WithFlag(16, FieldMode.Read, valueProviderCallback: _ => source == Source.Run, name: "HAD_RUN")
                .WithReservedBits(17, 3)
                .WithFlag(20, FieldMode.Read, valueProviderCallback: _ => source == Source.PsmRestart, name: "HAD_PSM_RESTART")
                .WithReservedBits(21, 3)
                .WithFlag(24, valueProviderCallback: _ => restartFlag,
                    writeCallback: (_, value) => restartFlag &= !value, name: "PSM_RESTART_FLAG")
                .WithReservedBits(25, 7);
        }

        private IFlagRegisterField enabled;
        private IFlagRegisterField highImpedance;
        private Source source;
        private Source nextSource;
        private bool restartFlag;
        private readonly IMachine machine;
        private readonly RP2040Watchdog watchdog;

        private const long ChipResetOffset = 0x8;
        private const uint RestartFlagBit = 1u << 24;

        private enum Source
        {
            PowerOn,
            Run,
            PsmRestart
        }
    }
}
