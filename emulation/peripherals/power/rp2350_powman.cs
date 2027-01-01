/**
 * rp2350_powman.cs
 *
 * Copyright (c) 2026 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Power manager of RP2350 (datasheet 6.4). Only what the bootrom and the
    // reset reasons need is modelled: CHIP_RESET, SCRATCH0-7, BOOT0-3,
    // BOOTDIS and WDSEL, with the 0x5afe password of protected writes. All
    // other registers are stored with their reset values and writable bits.
    //
    // The reset source is recorded in CHIP_RESET. The first reset is a
    // power-on reset, "machine Reset" is the RUN pin. DOUBLE_TAP survives a
    // RUN reset, RESCUE_FLAG does not. Nothing sets RESCUE_FLAG yet.
    //
    // A reboot by the watchdog, measured with tests/hardware/reset_questions:
    // - without a level in WDSEL nothing changes here, CHIP_RESET included
    // - a level is of chip level and replaces HAD_*, DOUBLE_TAP is kept. It
    //   resets the watchdog and PSM WDSEL, too
    // - RESET_POWMAN and RESET_POWMAN_ASYNC restore all other registers, also
    //   WDSEL, SCRATCH and BOOT (the datasheet says that the last two are kept)
    // - RESET_SWCORE and RESET_PSM keep everything, only BOOTDIS changes
    public class RP2350Powman : RP2040PeripheralBase, IWatchdogResetLevel
    {
        public RP2350Powman(IMachine machine, ulong address, RP2350Watchdog watchdog, RP2350PSM psm) : base(machine, address)
        {
            this.watchdog = watchdog;
            this.psm = psm;
            stored = new uint[RegisterCount];
            DefineRegisters();
            Reset();
            watchdog.ResetLevel = this;
        }

        // A reboot by the watchdog resets the whole chip, not only the stages selected in PSM
        public bool IsChipLevel => SelectedLevels != 0;

        // The raw POWMAN selection matters even when PSM does not select CLOCKS:
        // the watchdog still reboots, but without a chip-level POWMAN effect.
        public bool HasResetLevel => stored[WdselIndex] != 0;

        public override void Reset()
        {
            base.Reset();
            var doubleTap = stored[ChipResetIndex] & DoubleTapBit;
            if (firstReset)
            {
                Restore(0, RegisterCount);
                stored[ChipResetIndex] = HadPor;
            }
            else if (watchdog.IsRebooting)
            {
                ResetByWatchdog();
            }
            else
            {
                Restore(0, RegisterCount);
                stored[ChipResetIndex] = HadRunLow | doubleTap;
            }
            firstReset = false;
        }

        private void ResetByWatchdog()
        {
            if (!watchdog.IsChipLevelReboot)
            {
                return;
            }

            // Not SelectedLevels, PSM can be reset already
            var levels = stored[WdselIndex];
            var flags = stored[ChipResetIndex] & (RescueFlagBit | DoubleTapBit);
            var bootdis = stored[BootdisIndex];
            var had = HadWatchdogResetPsm;

            if ((levels & (WdselResetPowmanAsync | WdselResetPowman)) != 0)
            {
                had = (levels & WdselResetPowmanAsync) != 0 ? HadWatchdogResetPowmanAsync : HadWatchdogResetPowman;
                Restore(0, RegisterCount);
            }
            else if ((levels & WdselResetSwcore) != 0)
            {
                had = HadWatchdogResetSwcore;
            }

            // The next boot ignores BOOT0-3 when NEXT was set
            stored[BootdisIndex] = (bootdis & BootdisNow) | ((bootdis & BootdisNext) != 0 ? BootdisNow : 0);
            stored[ChipResetIndex] = had | flags;
        }

        // POWMAN ignores the watchdog when PSM does not reset CLOCKS or an earlier stage
        private uint SelectedLevels => (psm.Wdsel & PsmStagesUpToClocks) != 0 ? stored[WdselIndex] : 0;

        private void Restore(int first, int end)
        {
            Array.Copy(ResetValues, first, stored, first, end - first);
        }

        public override void WriteDoubleWordXor(long offset, uint value)
        {
            WriteAlias(offset, value, (current, bits) => current ^ bits, true);
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            WriteAlias(offset, value, (current, bits) => current | bits, false);
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            WriteAlias(offset, value, (current, bits) => current & ~bits, true);
        }

        // The password is in the value written to the alias. As in the other peripherals the XOR
        // and CLEAR aliases clear a write-one-to-clear bit, SET does not.
        private void WriteAlias(long offset, uint value, Func<uint, uint, uint> operation, bool clears)
        {
            var index = (int)(offset / 4);
            if (index >= RegisterCount || !RemovePassword(index, ref value))
            {
                return;
            }
            var mask = WriteClearMasks[index];
            Store(index, (operation(stored[index], value) & ~mask) | (clears ? value & mask : 0));
        }

        private void DefineRegisters()
        {
            for (var i = 0; i < RegisterCount; ++i)
            {
                var index = i;
                RegistersCollection.DefineRegister(index * 4)
                    .WithValueField(0, 32,
                        valueProviderCallback: _ => stored[index],
                        writeCallback: (_, value) =>
                        {
                            var bits = (uint)value;
                            if (RemovePassword(index, ref bits))
                            {
                                Store(index, bits);
                            }
                        },
                        name: Names[index]);
            }
        }

        // Protected registers ignore a write without the password. The unprotected ones have 32 bits
        private bool RemovePassword(int index, ref uint value)
        {
            if (index > LastProtectedIndex)
            {
                return true;
            }
            if (value >> 16 != Password)
            {
                stored[BadPasswdIndex] = 1;
                return false;
            }
            value &= 0xffff;
            return true;
        }

        // RW bits take the written value, WC bits are cleared by a 1, RO bits do not change
        private void Store(int index, uint value)
        {
            if (index == BootdisIndex)
            {
                // NEXT can be set, but not cleared by software
                value |= stored[index] & BootdisNext;
            }
            stored[index] = (stored[index] & ~WritableMasks[index]) | (value & WritableMasks[index]);
            stored[index] &= ~(value & WriteClearMasks[index]);
        }

        private readonly RP2350Watchdog watchdog;
        private readonly RP2350PSM psm;
        private readonly uint[] stored;
        private bool firstReset = true;

        private const uint Password = 0x5afe;
        private const int LastProtectedIndex = 0xac / 4;

        private const int BadPasswdIndex = 0;
        private const int ChipResetIndex = 11;
        private const int WdselIndex = 12;
        private const int BootdisIndex = 42;

        private const uint DoubleTapBit = 0x1;
        private const uint RescueFlagBit = 0x10;
        private const uint BootdisNow = 0x1;
        private const uint BootdisNext = 0x2;

        // PROC_COLD, OTP, ROSC, XOSC, RESETS, CLOCKS
        private const uint PsmStagesUpToClocks = 0x3f;

        private const uint HadPor = 1u << 16;
        private const uint HadRunLow = 1u << 18;
        private const uint HadWatchdogResetPowmanAsync = 1u << 22;
        private const uint HadWatchdogResetPowman = 1u << 23;
        private const uint HadWatchdogResetSwcore = 1u << 24;
        private const uint HadWatchdogResetPsm = 1u << 28;

        private const uint WdselResetPowmanAsync = 1u << 0;
        private const uint WdselResetPowman = 1u << 4;
        private const uint WdselResetSwcore = 1u << 8;

        private const int RegisterCount = 60;

        private static readonly uint[] ResetValues =
        {
            0x00000000, 0x00008050, 0x00000000, 0x000000b0, 0x000000b4, 0x000000b0,
            0x00000000, 0x000000b1, 0x000000b0, 0x000000b1, 0x00000203, 0x00000000,
            0x00000000, 0x001011f0, 0x0000000f, 0x00000040, 0x00002011, 0x0000003f,
            0x0000003f, 0x00000000, 0x00000020, 0x0000c49c, 0x00002ee0, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x0000003f,
            0x0000003f, 0x0000003f, 0x0000003f, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000,
        };

        // Self-clearing bits (TIMER) are left out, they read 0
        private static readonly uint[] WritableMasks =
        {
            0x00000000, 0x0000b170, 0x00000000, 0x000001f2, 0x000001f6, 0x000001f6,
            0x00001000, 0x000001f1, 0x000001f1, 0x000001f1, 0x000003f3, 0x00000001,
            0x00001111, 0x000011f3, 0x000000f0, 0x000007ff, 0x0000ffff, 0x0000713f,
            0x0000713f, 0x00000013, 0x0000003f, 0x0000ffff, 0x0000ffff, 0x0000ffff,
            0x0000ffff, 0x0000ffff, 0x0000ffff, 0x0000ffff, 0x00000000, 0x00000000,
            0x0000ffff, 0x0000ffff, 0x0000ffff, 0x0000ffff, 0x00002033, 0x000001ff,
            0x000001ff, 0x000001ff, 0x000001ff, 0x00000000, 0x00000000, 0x00000001,
            0x00000002, 0x0000000f, 0xffffffff, 0xffffffff, 0xffffffff, 0xffffffff,
            0xffffffff, 0xffffffff, 0xffffffff, 0xffffffff, 0xffffffff, 0xffffffff,
            0xffffffff, 0xffffffff, 0x00000000, 0x0000000f, 0x0000000f, 0x00000000,
        };

        private static readonly uint[] WriteClearMasks =
        {
            0x00000001, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000010,
            0x00000000, 0x00000000, 0x00000300, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000040, 0x00000200,
            0x00000200, 0x00000200, 0x00000200, 0x00000000, 0x00000000, 0x00000000,
            0x00000001, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000, 0x00000000,
            0x00000000, 0x00000000, 0x00000001, 0x00000000, 0x00000000, 0x00000000,
        };

        private static readonly string[] Names =
        {
            "POWMAN_BADPASSWD", "POWMAN_VREG_CTRL", "POWMAN_VREG_STS", "POWMAN_VREG", "POWMAN_VREG_LP_ENTRY", "POWMAN_VREG_LP_EXIT",
            "POWMAN_BOD_CTRL", "POWMAN_BOD", "POWMAN_BOD_LP_ENTRY", "POWMAN_BOD_LP_EXIT", "POWMAN_LPOSC", "POWMAN_CHIP_RESET",
            "POWMAN_WDSEL", "POWMAN_SEQ_CFG", "POWMAN_STATE", "POWMAN_POW_FASTDIV", "POWMAN_POW_DELAY", "POWMAN_EXT_CTRL0",
            "POWMAN_EXT_CTRL1", "POWMAN_EXT_TIME_REF", "POWMAN_LPOSC_FREQ_KHZ_INT", "POWMAN_LPOSC_FREQ_KHZ_FRAC", "POWMAN_XOSC_FREQ_KHZ_INT", "POWMAN_XOSC_FREQ_KHZ_FRAC",
            "POWMAN_SET_TIME_63TO48", "POWMAN_SET_TIME_47TO32", "POWMAN_SET_TIME_31TO16", "POWMAN_SET_TIME_15TO0", "POWMAN_READ_TIME_UPPER", "POWMAN_READ_TIME_LOWER",
            "POWMAN_ALARM_TIME_63TO48", "POWMAN_ALARM_TIME_47TO32", "POWMAN_ALARM_TIME_31TO16", "POWMAN_ALARM_TIME_15TO0", "POWMAN_TIMER", "POWMAN_PWRUP0",
            "POWMAN_PWRUP1", "POWMAN_PWRUP2", "POWMAN_PWRUP3", "POWMAN_CURRENT_PWRUP_REQ", "POWMAN_LAST_SWCORE_PWRUP", "POWMAN_DBG_PWRCFG",
            "POWMAN_BOOTDIS", "POWMAN_DBGCONFIG", "POWMAN_SCRATCH0", "POWMAN_SCRATCH1", "POWMAN_SCRATCH2", "POWMAN_SCRATCH3",
            "POWMAN_SCRATCH4", "POWMAN_SCRATCH5", "POWMAN_SCRATCH6", "POWMAN_SCRATCH7", "POWMAN_BOOT0", "POWMAN_BOOT1",
            "POWMAN_BOOT2", "POWMAN_BOOT3", "POWMAN_INTR", "POWMAN_INTE", "POWMAN_INTF", "POWMAN_INTS",
        };
    }
}
