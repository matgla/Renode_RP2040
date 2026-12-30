/**
 * rp2040_pll.cs
 *
 * Copyright (c) 2024 Mateusz Stadnik <matgla@live.com>
 *
 * Distributed under the terms of the MIT License.
 */

using System;
using System.Collections.Generic;

using Antmicro.Renode.Core;
using Antmicro.Renode.Core.Structure.Registers;
using Antmicro.Renode.Peripherals.Bus;


namespace Antmicro.Renode.Peripherals.Miscellaneous
{

    public class RP2040PLL : RP2040PeripheralBase, IKnownSize
    {
        private enum Registers
        {
            CS = 0x00,
            PWR = 0x04,
            FBDIV_INT = 0x08,
            PRIM = 0x0c,
            INTR = 0x10,
            INTE = 0x14,
            INTF = 0x18,
            INTS = 0x1c,
        }

        // RP2350 adds LOCK_N in CS and the interrupt registers; RP2040 has neither.
        public RP2040PLL(Machine machine, ulong address, bool hasLockInterrupt = false) : base(machine, address)
        {
            this.hasLockInterrupt = hasLockInterrupt;
            IRQ = new GPIO();
            ResetState();
            DefineRegisters();
        }

        public override void Reset()
        {
            base.Reset();
            ResetState();
            UpdateInterrupt();
            UpdateUsers();
        }

        [ConnectionRegion("XOR")]
        public override void WriteDoubleWordXor(long offset, uint value)
        {
            WriteAlias(offset, value, current => current ^ value);
        }

        [ConnectionRegion("SET")]
        public override void WriteDoubleWordSet(long offset, uint value)
        {
            WriteAlias(offset, value, current => current | value);
        }

        [ConnectionRegion("CLEAR")]
        public override void WriteDoubleWordClear(long offset, uint value)
        {
            WriteAlias(offset, value, current => current & ~value);
        }

        public GPIO IRQ { get; }

        public void RegisterClient(Action callback)
        {
            users.Add(callback);
        }

        // 0 when powered down or a divider is 0. In bypass the reference clock
        // passes through, around REFDIV and the post dividers, and VCOPD /
        // POSTDIVPD do not stop it; only PD does.
        public ulong CalculateOutputFrequency(ulong frequency)
        {
            if (pd)
            {
                return 0;
            }
            if (bypass)
            {
                return frequency;
            }
            if (vcopd || postdivpd || refdiv == 0 || fbdiv_int == 0 || postdiv1 == 0 || postdiv2 == 0)
            {
                return 0;
            }
            return (ulong)Math.Round((double)frequency * fbdiv_int / ((double)refdiv * postdiv1 * postdiv2));
        }

        // The aliases are a read and a write, and LOCK_N is write-one-to-clear:
        // without this a pending LOCK_N would be written back and cleared. It is
        // cleared only when the write names its bit.
        private void WriteAlias(long offset, uint value, Func<uint, uint> modify)
        {
            var writeToClear = 0u;
            if (hasLockInterrupt && offset == (long)Registers.CS)
            {
                writeToClear = 1u << 30;
            }
            else if (hasLockInterrupt && offset == (long)Registers.INTR)
            {
                writeToClear = 1u;
            }
            var current = RegistersCollection.Read(offset);
            RegistersCollection.Write(offset, (modify(current) & ~writeToClear) | (value & writeToClear));
        }

        private bool IsLocked => !pd && !vcopd;

        private void ResetState()
        {
            bypass = false;
            refdiv = 1;
            vcopd = true;
            postdivpd = true;
            dsmpd = true;
            pd = true;
            fbdiv_int = 0;
            postdiv1 = 0x7;
            postdiv2 = 0x7;
            lockNSticky = false;
            previousLock = false;
        }

        // LOCK_N_STICKY is set when LOCK falls and stays set until a write of 1
        // clears it (CS bit 30 or INTR), even if the PLL locks again.
        private void CheckLockFall()
        {
            if (previousLock && !IsLocked)
            {
                lockNSticky = true;
            }
            previousLock = IsLocked;
            UpdateInterrupt();
        }

        private void UpdateInterrupt()
        {
            if (hasLockInterrupt && interruptEnable != null && interruptForce != null)
            {
                IRQ.Set((lockNSticky && interruptEnable.Value) || interruptForce.Value);
            }
        }

        // Called once per register write, when all its fields are stored: a
        // state between two fields must not reach the latches of LOCK_N and resus.
        private void OnConfigurationWrite()
        {
            CheckLockFall();
            UpdateUsers();
        }

        private void UpdateUsers()
        {
            foreach (var a in users)
            {
                a();
            }
        }

        private void DefineRegisters()
        {
            var cs = Registers.CS.Define(this)
                .WithValueField(0, 6, valueProviderCallback: _ => refdiv,
                    writeCallback: (_, value) => refdiv = (byte)value,
                    name: "PLL_CS_REFDIV")
                .WithReservedBits(6, 2)
                .WithFlag(8, valueProviderCallback: _ => bypass,
                    writeCallback: (_, value) => bypass = value,
                    name: "PLL_CS_BYPASS")
                .WithReservedBits(9, hasLockInterrupt ? 21 : 22);
            if (hasLockInterrupt)
            {
                cs.WithFlag(30, FieldMode.Read | FieldMode.Write, valueProviderCallback: _ => lockNSticky,
                    writeCallback: (_, value) =>
                    {
                        if (value)
                        {
                            lockNSticky = false;
                        }
                        UpdateInterrupt();
                    },
                    name: "PLL_CS_LOCK_N");
            }
            cs.WithFlag(31, FieldMode.Read, valueProviderCallback: _ => IsLocked,
                name: "PLL_CS_LOCK")
                .WithWriteCallback((_, __) => OnConfigurationWrite());

            Registers.PWR.Define(this)
                .WithFlag(0, valueProviderCallback: _ => pd,
                    writeCallback: (_, value) => pd = value,
                    name: "PLL_PWR_PD")
                .WithReservedBits(1, 1)
                .WithFlag(2, valueProviderCallback: _ => dsmpd,
                    writeCallback: (_, value) => dsmpd = value,
                    name: "PLL_PWR_DSMPD")
                .WithFlag(3, valueProviderCallback: _ => postdivpd,
                    writeCallback: (_, value) => postdivpd = value,
                    name: "PLL_PWR_POSTDIVPD")
                .WithReservedBits(4, 1)
                .WithFlag(5, valueProviderCallback: _ => vcopd,
                    writeCallback: (_, value) => vcopd = value,
                    name: "PLL_PWR_VCOPD")
                .WithReservedBits(6, 26)
                .WithWriteCallback((_, __) => OnConfigurationWrite());

            Registers.FBDIV_INT.Define(this)
                .WithValueField(0, 12, valueProviderCallback: _ => fbdiv_int,
                    writeCallback: (_, value) => fbdiv_int = (ushort)value,
                    name: "PLL_FBDIV_INT")
                .WithReservedBits(12, 20)
                .WithWriteCallback((_, __) => OnConfigurationWrite());

            Registers.PRIM.Define(this)
                .WithReservedBits(0, 12)
                .WithValueField(12, 3, valueProviderCallback: _ => postdiv2,
                    writeCallback: (_, value) => postdiv2 = (byte)value,
                    name: "PLL_PRIM_POSTDIV2")
                .WithReservedBits(15, 1)
                .WithValueField(16, 3, valueProviderCallback: _ => postdiv1,
                    writeCallback: (_, value) => postdiv1 = (byte)value,
                    name: "PLL_PRIM_POSTDIV1")
                .WithReservedBits(19, 13)
                .WithWriteCallback((_, __) => OnConfigurationWrite());

            if (hasLockInterrupt)
            {
                Registers.INTR.Define(this)
                    .WithFlag(0, FieldMode.Read | FieldMode.Write, valueProviderCallback: _ => lockNSticky,
                        writeCallback: (_, value) =>
                        {
                            if (value)
                            {
                                lockNSticky = false;
                            }
                            UpdateInterrupt();
                        },
                        name: "PLL_INTR_LOCK_N_STICKY")
                    .WithReservedBits(1, 31);

                Registers.INTE.Define(this)
                    .WithFlag(0, out interruptEnable, name: "PLL_INTE_LOCK_N_STICKY")
                    .WithReservedBits(1, 31)
                    .WithWriteCallback((_, __) => UpdateInterrupt());

                Registers.INTF.Define(this)
                    .WithFlag(0, out interruptForce, name: "PLL_INTF_LOCK_N_STICKY")
                    .WithReservedBits(1, 31)
                    .WithWriteCallback((_, __) => UpdateInterrupt());

                Registers.INTS.Define(this)
                    .WithFlag(0, FieldMode.Read, valueProviderCallback: _ => (lockNSticky && interruptEnable.Value) || interruptForce.Value,
                        name: "PLL_INTS_LOCK_N_STICKY")
                    .WithReservedBits(1, 31);
            }
        }

        public long Size { get { return 0x1000; } }

        private readonly bool hasLockInterrupt;
        private bool bypass;
        private byte refdiv;
        private bool vcopd;
        private bool postdivpd;
        private bool dsmpd;
        private bool pd;
        private ushort fbdiv_int;
        private byte postdiv1;
        private byte postdiv2;
        private bool lockNSticky;
        private bool previousLock;
        private IFlagRegisterField interruptEnable;
        private IFlagRegisterField interruptForce;

        private List<Action> users = new List<Action>();
    }
}
