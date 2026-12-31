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
using Antmicro.Renode.Logging;
using Antmicro.Renode.Peripherals.Timers;

namespace Antmicro.Renode.Peripherals.Miscellaneous
{
    // Power manager of RP2350 (datasheet 6.4). Only what the bootrom and the
    // reset reasons need is modelled: CHIP_RESET, SCRATCH0-7, BOOT0-3 and
    // WDSEL, with the 0x5afe password of protected writes. All other
    // registers are stored with their reset values and writable bits.
    //
    // The reset source is recorded in CHIP_RESET. The first reset is a
    // power-on reset, "machine Reset" is the RUN pin. A watchdog reboot
    // reports the level selected by POWMAN WDSEL, or a PSM reset when no
    // level is selected: the model resets everything on a watchdog reboot
    // (PLAN_boot 1.3, M7), as the SDK does with PSM WDSEL. SCRATCH and
    // BOOT survive a watchdog reboot, a RUN reset clears them. DOUBLE_TAP
    // survives a RUN reset, RESCUE_FLAG does not.
    public class RP2350Powman : RP2040PeripheralBase
    {
        public RP2350Powman(IMachine machine, ulong address, RP2040Watchdog watchdog) : base(machine, address)
        {
            this.watchdog = watchdog;
            stored = new uint[RegisterCount];
            DefineRegisters();
            Reset();
        }

        public override void Reset()
        {
            var keptWdsel = stored[WdselIndex];
            base.Reset();
            badPasswd = false;
            if (firstReset)
            {
                hadFlags = HadPor;
                rescueFlag = false;
                doubleTap = false;
                ResetStored();
            }
            else if (watchdog.IsRebooting)
            {
                if ((keptWdsel & WdselResetPowmanAsync) != 0)
                {
                    // Hard reset of POWMAN: everything returns to its reset
                    // value, except the AON scratch and BOOT registers
                    hadFlags = HadWatchdogResetPowmanAsync;
                    ResetStoredKeepingAon();
                }
                else if ((keptWdsel & WdselResetPowman) != 0)
                {
                    // Soft reset of POWMAN: WDSEL itself is kept, so the
                    // level can be selected again
                    hadFlags = HadWatchdogResetPowman;
                    ResetStoredKeepingAon();
                    stored[WdselIndex] = keptWdsel;
                }
                else if ((keptWdsel & WdselResetSwcore) != 0)
                {
                    hadFlags = HadWatchdogResetSwcore;
                }
                else if ((keptWdsel & WdselResetPsm) != 0)
                {
                    hadFlags = HadWatchdogResetPsm;
                }
                else
                {
                    hadFlags = HadWatchdogResetPsm;
                }
            }
            else
            {
                // RUN pin: hard reset of POWMAN, AON scratch and BOOT are
                // cleared, DOUBLE_TAP is kept
                hadFlags = HadRunLow;
                rescueFlag = false;
                ResetStored();
            }
            firstReset = false;
        }

        private void ResetStored()
        {
            for (var i = 0; i < RegisterCount; ++i)
            {
                stored[i] = ResetValues[i];
            }
        }

        // A watchdog reset of POWMAN does not reset the AON scratch and
        // BOOT registers (datasheet 7.3.1)
        private void ResetStoredKeepingAon()
        {
            var kept = new uint[Boot3Index - Scratch0Index + 1];
            Array.Copy(stored, Scratch0Index, kept, 0, kept.Length);
            ResetStored();
            Array.Copy(kept, 0, stored, Scratch0Index, kept.Length);
        }

        public override void WriteDoubleWord(long offset, uint value)
        {
            if (offset == ChipResetOffset)
            {
                if (((value >> 16) & 0xffff) != Password)
                {
                    badPasswd = true;
                    return;
                }
                // HAD_* are read-only, only DOUBLE_TAP and RESCUE_FLAG are written
                doubleTap = (value & 1) != 0;
                if ((value & RescueFlagBit) != 0)
                {
                    rescueFlag = false;
                }
                return;
            }
            base.WriteDoubleWord(offset, value);
        }

        // The alias value carries the password in its top bits, which the
        // computed write to the base register does not. Check it here and
        // write only the low bits, with the check bypassed in the callback.
        public override void WriteDoubleWordXor(long offset, uint value)
        {
            if (!CheckAliasPassword(offset, value))
            {
                return;
            }
            if (offset == ChipResetOffset && (value & 1) != 0)
            {
                doubleTap = !doubleTap;
                return;
            }
            bypassPasswordCheck = true;
            base.WriteDoubleWordXor(offset, value & 0xffff);
            bypassPasswordCheck = false;
        }

        public override void WriteDoubleWordSet(long offset, uint value)
        {
            if (!CheckAliasPassword(offset, value))
            {
                return;
            }
            if (offset == ChipResetOffset)
            {
                if ((value & 1) != 0)
                {
                    doubleTap = true;
                }
                if ((value & RescueFlagBit) != 0)
                {
                    rescueFlag = false;
                }
                return;
            }
            bypassPasswordCheck = true;
            base.WriteDoubleWordSet(offset, value & 0xffff);
            bypassPasswordCheck = false;
        }

        public override void WriteDoubleWordClear(long offset, uint value)
        {
            if (!CheckAliasPassword(offset, value))
            {
                return;
            }
            if (offset == ChipResetOffset)
            {
                if ((value & 1) != 0)
                {
                    doubleTap = false;
                }
                if ((value & RescueFlagBit) != 0)
                {
                    rescueFlag = false;
                }
                return;
            }
            bypassPasswordCheck = true;
            base.WriteDoubleWordClear(offset, value & 0xffff);
            bypassPasswordCheck = false;
        }

        private bool CheckAliasPassword(long offset, uint value)
        {
            if (offset > LastProtectedOffset || ((value >> 16) & 0xffff) == Password)
            {
                return true;
            }
            badPasswd = true;
            return false;
        }

        private void DefineRegisters()
        {
            for (var i = 0; i < RegisterCount; ++i)
            {
                var index = i;
                if (index == BadPasswdIndex)
                {
                    RegistersCollection.DefineRegister(0)
                        .WithValueField(0, 32,
                            valueProviderCallback: _ => badPasswd ? 1ul : 0ul,
                            writeCallback: (_, value) =>
                            {
                                if (!bypassPasswordCheck && ((value >> 16) & 0xffff) != Password)
                                {
                                    badPasswd = true;
                                    return;
                                }
                                // WC: writing 1 clears it
                                if ((value & 1) != 0)
                                {
                                    badPasswd = false;
                                }
                            }, name: "BADPASSWD");
                }
                else if (index == ChipResetIndex)
                {
                    // HAD_* are read-only, DOUBLE_TAP and RESCUE_FLAG are
                    // written. Writes are handled in WriteDoubleWord, which
                    // sees the whole value and the password
                    RegistersCollection.DefineRegister(ChipResetOffset)
                        .WithValueField(0, 32,
                            valueProviderCallback: _ => hadFlags | (rescueFlag ? RescueFlagBit : 0u) | (doubleTap ? 1u : 0u),
                            writeCallback: (_, __) => { },
                            name: "CHIP_RESET");
                }
                else
                {
                    RegistersCollection.DefineRegister(index * 4)
                        .WithValueField(0, 32,
                            valueProviderCallback: _ => (ulong)stored[index],
                            writeCallback: (_, value) => WriteStored(index, (uint)value),
                            name: Names[index]);
                }
            }
        }

        private void WriteStored(int index, uint value)
        {
            if (!bypassPasswordCheck && index * 4 <= LastProtectedOffset && ((value >> 16) & 0xffff) != Password)
            {
                // Protected registers ignore a write without the password
                badPasswd = true;
                return;
            }
            // RW bits take the written value, WC bits are cleared by a 1,
            // RO bits keep their reset value
            stored[index] = (stored[index] & ~WritableMasks[index]) | (value & WritableMasks[index]);
            stored[index] &= ~(value & WriteClearMasks[index]);
        }

        private readonly RP2040Watchdog watchdog;
        private uint[] stored;
        private uint hadFlags;
        private bool rescueFlag;
        private bool doubleTap;
        private bool badPasswd;
        private bool bypassPasswordCheck;
        private bool firstReset = true;

        private const uint Password = 0x5afe;
        private const long LastProtectedOffset = 0xac;

        private const int BadPasswdIndex = 0;
        private const int ChipResetIndex = 11;
        private const int WdselIndex = 12;
        private const int Scratch0Index = 44;
        private const int Boot3Index = 55;
        private const long ChipResetOffset = 0x2c;

        private const uint RescueFlagBit = 0x10;

        private const uint HadPor = 1u << 16;
        private const uint HadBor = 1u << 17;
        private const uint HadRunLow = 1u << 18;
        private const uint HadDpResetReq = 1u << 19;
        private const uint HadRescue = 1u << 21;
        private const uint HadWatchdogResetPowmanAsync = 1u << 22;
        private const uint HadWatchdogResetPowman = 1u << 23;
        private const uint HadWatchdogResetSwcore = 1u << 24;
        private const uint HadSwcorePd = 1u << 25;
        private const uint HadGlitchDetect = 1u << 26;
        private const uint HadHzdSysResetReq = 1u << 27;
        private const uint HadWatchdogResetPsm = 1u << 28;

        private const uint WdselResetPowmanAsync = 1u << 0;
        private const uint WdselResetPowman = 1u << 4;
        private const uint WdselResetSwcore = 1u << 8;
        private const uint WdselResetPsm = 1u << 12;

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

        private static readonly uint[] WritableMasks =
        {
            0x00000000, 0x0000b170, 0x00000000, 0x000001f2, 0x000001f6, 0x000001f6,
            0x00001000, 0x000001f1, 0x000001f1, 0x000001f1, 0x000003f3, 0x00000001,
            0x00001111, 0x000011f3, 0x000000f0, 0x000007ff, 0x0000ffff, 0x0000713f,
            0x0000713f, 0x00000013, 0x0000003f, 0x0000ffff, 0x0000ffff, 0x0000ffff,
            0x0000ffff, 0x0000ffff, 0x0000ffff, 0x0000ffff, 0x00000000, 0x00000000,
            0x0000ffff, 0x0000ffff, 0x0000ffff, 0x0000ffff, 0x00002737, 0x000001ff,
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
